using System.Security.Claims;
using Bonsai.Areas.Admin.Logic.MediaHandlers;
using Bonsai.Areas.Admin.Logic.Tree;
using Bonsai.Areas.Mcp.Logic.Auth;
using Bonsai.Areas.Mcp.Logic.Services;
using Bonsai.Code.Config;
using Bonsai.Code.Services;
using Bonsai.Code.Services.Config;
using Bonsai.Code.Services.Jobs;
using Bonsai.Code.Services.Search;
using Bonsai.Data;
using Bonsai.Data.Models;
using MapsterMapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;

namespace Bonsai.Tests.Common;

/// <summary>
/// A real Bonsai service graph (AddBonsaiAppServices) on top of a private <see cref="TestDatabase"/>,
/// with only the infrastructure replaced:
/// <list type="bullet">
/// <item>AppDbContext on the test database connection; ASP.NET Identity configured like Startup.</item>
/// <item><see cref="StaticConfig"/> with test defaults (overridable via the configureConfig callback).</item>
/// <item>Serilog ILogger = Logger.None; IMapper = Startup.CreateMapper() (compiled once per process).</item>
/// <item>ISearchEngine = an in-memory LuceneNetService (empty until <see cref="IndexPagesAsync"/> is called).</item>
/// <item>IUrlHelper = NSubstitute fake with predictable URLs (see <see cref="UrlHelper"/>).</item>
/// <item>IWebHostEnvironment: content root = src/Bonsai, web root = a private temp dir with a "media" subfolder.</item>
/// <item>IBackgroundJobService, IHtmlHelper = NSubstitute fakes; ViewRenderService built on fakes (cannot render).</item>
/// <item>IHttpContextAccessor holds a DefaultHttpContext; see <see cref="WithCurrentUser"/>.</item>
/// </list>
/// Each test should create its own instance; instances share nothing except process-wide statics
/// (BonsaiConfigService dynamic config cache, LocaleProvider).
/// </summary>
/// <example>
/// <code>
/// await using var ts = await TestServices.CreateAsync();
/// var user = await ts.CreateUserAsync(UserRole.Editor);
/// var pages = ts.Get&lt;PagesManagerService&gt;();
/// </code>
/// </example>
public sealed class TestServices : IAsyncDisposable
{
    private static readonly Lazy<IMapper> _mapper = new(Startup.CreateMapper);

    private readonly bool _ownsDatabase;
    private readonly TempDirectory _webRoot;
    private readonly ServiceProvider _provider;
    private readonly TestHttpContextAccessor _httpAccessor;

    private TestServices(TestDatabase database, bool ownsDatabase, Action<IServiceCollection> configureServices, Action<StaticConfig> configureConfig, bool copySeedMedia)
    {
        Database = database;
        _ownsDatabase = ownsDatabase;

        _webRoot = new TempDirectory("webroot");
        MediaPath = _webRoot.Combine("media");
        Directory.CreateDirectory(MediaPath);

        if (copySeedMedia)
        {
            if (database.Template != DbTemplate.Seeded)
                throw new InvalidOperationException("copySeedMedia requires a database created from DbTemplate.Seeded.");

            TempDirectory.CopyRecursive(TestDatabase.SeedMediaPath, MediaPath);
        }

        Config = CreateDefaultConfig();
        configureConfig?.Invoke(Config);

        Environment = new TestWebHostEnvironment(TestPaths.BonsaiProjectDir, _webRoot.Path);
        UrlHelper = CreateUrlHelper();
        Jobs = Substitute.For<IBackgroundJobService>();
        HtmlHelper = Substitute.For<IHtmlHelper>();
        _httpAccessor = new TestHttpContextAccessor();

        var services = new ServiceCollection();
        RegisterServices(services);
        configureServices?.Invoke(services);

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        Scope = _provider.CreateScope();

        // request services point at the default scope, like in a real request (SignInManager etc. resolve scoped services)
        _httpAccessor.HttpContext = new DefaultHttpContext { RequestServices = Scope.ServiceProvider };
    }

    #region Properties

    /// <summary>
    /// The test database backing AppDbContext.
    /// </summary>
    public TestDatabase Database { get; }

    /// <summary>
    /// Static configuration registered as a singleton. Changes made after creation are visible
    /// to services that read it lazily, but prefer the configureConfig callback.
    /// </summary>
    public StaticConfig Config { get; }

    /// <summary>
    /// Fake web host environment: ContentRootPath = src/Bonsai, WebRootPath = private temp dir.
    /// </summary>
    public IWebHostEnvironment Environment { get; }

    /// <summary>
    /// Private "media" folder inside the web root (empty unless copySeedMedia was set).
    /// </summary>
    public string MediaPath { get; }

    /// <summary>
    /// NSubstitute fake. Content("~/x") returns "/x" (other paths unchanged);
    /// Action(...) returns "/{area}/{controller}/{action}" followed by the remaining route values
    /// as a query string sorted by name, e.g. Url.Action("Description", "Page", new { area = "Front", key = "A" })
    /// returns "/Front/Page/Description?key=A". Reconfigure with NSubstitute if a test needs something else.
    /// </summary>
    public IUrlHelper UrlHelper { get; }

    /// <summary>
    /// NSubstitute fake of the background job runner: use Received() to check that jobs were queued.
    /// </summary>
    public IBackgroundJobService Jobs { get; }

    /// <summary>
    /// NSubstitute fake used by the changeset renderers.
    /// </summary>
    public IHtmlHelper HtmlHelper { get; }

    /// <summary>
    /// Root service provider (singletons). Use <see cref="Get{T}"/> or <see cref="CreateScope"/> for scoped services.
    /// </summary>
    public IServiceProvider Provider => _provider;

    /// <summary>
    /// Default scope shared by <see cref="Get{T}"/> and <see cref="Db"/>, alive until disposal.
    /// </summary>
    public IServiceScope Scope { get; }

    /// <summary>
    /// AppDbContext of the default scope (the same instance the services from <see cref="Get{T}"/> use).
    /// For verifying persisted state without the change tracker, use Database.CreateContext() instead.
    /// </summary>
    public AppDbContext Db => Get<AppDbContext>();

    /// <summary>
    /// The current HTTP context seen by services through IHttpContextAccessor.
    /// </summary>
    public HttpContext HttpContext => _httpAccessor.HttpContext;

    #endregion

    #region Factory methods

    /// <summary>
    /// Creates a new private database from the template and a service provider on top of it.
    /// The database is disposed together with this instance.
    /// </summary>
    /// <param name="template">Initial database content.</param>
    /// <param name="configureServices">Called after all default registrations: add or replace services here
    /// (e.g. services.AddSingleton&lt;IGraphvizService&gt;(fake) - the last registration wins).</param>
    /// <param name="configureConfig">Modifies the default <see cref="StaticConfig"/>.</param>
    /// <param name="copySeedMedia">Copies the seeded media files into <see cref="MediaPath"/> (Seeded template only).</param>
    public static async Task<TestServices> CreateAsync(
        DbTemplate template = DbTemplate.Seeded,
        Action<IServiceCollection> configureServices = null,
        Action<StaticConfig> configureConfig = null,
        bool copySeedMedia = false)
    {
        var db = await TestDatabase.CreateAsync(template);
        try
        {
            return new TestServices(db, true, configureServices, configureConfig, copySeedMedia);
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Creates a service provider on top of an existing database. The database is NOT disposed with this instance.
    /// </summary>
    public static TestServices Create(
        TestDatabase database,
        Action<IServiceCollection> configureServices = null,
        Action<StaticConfig> configureConfig = null,
        bool copySeedMedia = false)
    {
        ArgumentNullException.ThrowIfNull(database);
        return new TestServices(database, false, configureServices, configureConfig, copySeedMedia);
    }

    /// <summary>
    /// Default static config used by <see cref="TestServices"/>: en-US, password auth, demo mode off.
    /// </summary>
    public static StaticConfig CreateDefaultConfig()
    {
        return new StaticConfig
        {
            Locale = TestCulture.Locale,
            ConnectionStrings = new ConnectionStringsConfig
            {
                UseEmbeddedDatabase = true,
                EmbeddedDatabase = TestDatabase.InMemoryConnectionString,
                Database = ""
            },
            Auth = new AuthConfig { AllowPasswordAuth = true },
            DemoMode = new DemoModeConfig(),
            Debug = new DebugConfig(),
            WebServer = new WebServerConfig(),
            Mcp = new McpConfig()
        };
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Resolves a required service from the default scope.
    /// </summary>
    public T Get<T>() where T : notnull => Scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>
    /// Creates a new scope (e.g. to simulate a separate request with a fresh AppDbContext).
    /// </summary>
    public IServiceScope CreateScope() => _provider.CreateScope();

    /// <summary>
    /// Creates a password user with the given role (validated unless the role is Unvalidated)
    /// and returns a principal that UserManager.GetUserAsync resolves to it.
    /// </summary>
    /// <param name="role">Role of the new user.</param>
    /// <param name="email">Email and user name; a unique one is generated when omitted.</param>
    public async Task<ClaimsPrincipal> CreateUserAsync(UserRole role, string email = null)
    {
        email ??= $"{role.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";

        using var scope = CreateScope();
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsValidated = role != UserRole.Unvalidated,
            AuthType = AuthType.Password,
            FirstName = "Test",
            LastName = role.ToString(),
            MiddleName = ""
        };

        EnsureSucceeded(await userMgr.CreateAsync(user, "123456"), "create user");
        EnsureSucceeded(await userMgr.AddToRoleAsync(user, role.ToString()), "assign role");

        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<AppUser>>();
        return await factory.CreateAsync(user);

        static void EnsureSucceeded(IdentityResult result, string action)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException($"Failed to {action}: " + string.Join("; ", result.Errors.Select(x => x.Description)));
        }
    }

    /// <summary>
    /// Sets the principal as HttpContext.User for services that read the current user from IHttpContextAccessor
    /// (e.g. McpUserContext). Returns this instance for chaining.
    /// </summary>
    public TestServices WithCurrentUser(ClaimsPrincipal principal)
    {
        _httpAccessor.HttpContext.User = principal ?? new ClaimsPrincipal(new ClaimsIdentity());
        return this;
    }

    /// <summary>
    /// Adds all pages (with aliases) of the database to the registered search engine, like app startup does.
    /// </summary>
    public async Task IndexPagesAsync()
    {
        using var scope = CreateScope();
        var search = scope.ServiceProvider.GetRequiredService<ISearchEngine>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var page in await db.Pages.Include(x => x.Aliases).ToListAsync())
            await search.AddPageAsync(page);
    }

    /// <summary>
    /// Disposes the provider, the web root folder and (when owned) the database.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        Scope.Dispose();
        await _provider.DisposeAsync();
        _webRoot.Dispose();

        if (_ownsDatabase)
            await Database.DisposeAsync();
    }

    #endregion

    #region Registration

    private void RegisterServices(IServiceCollection services)
    {
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IHttpContextAccessor>(_httpAccessor);

        services.AddSingleton(Config);
        services.AddSingleton<Serilog.ILogger>(Serilog.Core.Logger.None);
        services.AddSingleton(_mapper.Value);
        services.AddSingleton(Environment);
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(Environment);

        var connection = Database.Connection;
        services.AddDbContext<AppDbContext>(opts => opts.UseSqlite(connection));

        // same options as Startup.ConfigureDatabaseServices
        services.AddIdentity<AppUser, IdentityRole>(o =>
                {
                    o.Password.RequireDigit = false;
                    o.Password.RequireLowercase = false;
                    o.Password.RequireUppercase = false;
                    o.Password.RequireNonAlphanumeric = false;
                    o.Password.RequiredLength = 6;
                    o.Password.RequiredUniqueChars = 1;
                })
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();

        services.AddBonsaiAppServices();

        services.AddSingleton<ISearchEngine, LuceneNetService>();

        // MCP-related services (normally registered in Startup.ConfigureMcpServices)
        services.AddScoped<McpUserContext>();
        services.AddScoped<McpToolAuthorizationService>();
        services.AddSingleton<MediaUploadTokenService>();

        // jobs (normally registered in Program.CreateHostBuilder); executed directly by tests
        services.AddTransient<MediaEncoderJob>();
        services.AddTransient<TreeLayoutJob>();

        // web infrastructure fakes
        services.AddSingleton(Jobs);
        services.AddSingleton(UrlHelper);
        services.AddSingleton(HtmlHelper);
        services.TryAddScoped(sp => new ViewRenderService(
            Substitute.For<IRazorViewEngine>(),
            Substitute.For<ITempDataProvider>(),
            sp
        ));
    }

    private static IUrlHelper CreateUrlHelper()
    {
        var url = Substitute.For<IUrlHelper>();

        url.Content(Arg.Any<string>())
           .Returns(ci =>
           {
               var path = ci.Arg<string>();
               return path != null && path.StartsWith("~/") ? path[1..] : path;
           });

        url.Action(Arg.Any<Microsoft.AspNetCore.Mvc.Routing.UrlActionContext>())
           .Returns(ci => FormatAction(ci.Arg<Microsoft.AspNetCore.Mvc.Routing.UrlActionContext>()));

        url.IsLocalUrl(Arg.Any<string>())
           .Returns(ci => ci.Arg<string>() is { } s && s.StartsWith('/') && !s.StartsWith("//"));

        return url;
    }

    private static string FormatAction(Microsoft.AspNetCore.Mvc.Routing.UrlActionContext ctx)
    {
        var values = new Microsoft.AspNetCore.Routing.RouteValueDictionary(ctx.Values);
        values.Remove("area", out var area);

        var segments = new[] { area?.ToString(), ctx.Controller, ctx.Action }.Where(x => !string.IsNullOrEmpty(x));
        var path = "/" + string.Join("/", segments);

        var query = values.Where(x => x.Value != null)
                          .OrderBy(x => x.Key, StringComparer.Ordinal)
                          .Select(x => Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value.ToString() ?? ""))
                          .ToList();

        return query.Count > 0 ? path + "?" + string.Join("&", query) : path;
    }

    #endregion

    /// <summary>
    /// Non-AsyncLocal accessor: the context set by the test is visible from any thread or async flow.
    /// </summary>
    private sealed class TestHttpContextAccessor : IHttpContextAccessor
    {
        public HttpContext HttpContext { get; set; }
    }
}
