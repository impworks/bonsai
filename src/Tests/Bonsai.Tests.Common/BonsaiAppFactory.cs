using Bonsai.Code.Services;
using Bonsai.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Common;

/// <summary>
/// Options of <see cref="BonsaiAppFactory"/>.
/// </summary>
public sealed class BonsaiAppOptions
{
    /// <summary>
    /// Host the app on real Kestrel at http://127.0.0.1:{random port} (needed by Playwright).
    /// When false (default), the in-memory TestServer is used: use CreateClient() to send requests.
    /// </summary>
    public bool UseKestrel { get; init; }

    /// <summary>
    /// Seed the demo family pages and media (DemoMode:CreateDefaultPages). Default: true.
    /// </summary>
    public bool CreateDefaultPages { get; init; } = true;

    /// <summary>
    /// Create the demo admin <see cref="BonsaiAppFactory.AdminEmail"/> / <see cref="BonsaiAppFactory.AdminPassword"/>
    /// (DemoMode:CreateDefaultAdmin). Set to false to test first-run registration. Default: true.
    /// </summary>
    public bool CreateDefaultAdmin { get; init; } = true;

    /// <summary>
    /// Extra configuration overrides (keys use ":" separators, e.g. "Debug:DetailedExceptions"),
    /// applied after the factory defaults.
    /// </summary>
    public IDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// Called after the app has registered its services: replace registrations here.
    /// </summary>
    public Action<IServiceCollection> ConfigureServices { get; init; }
}

/// <summary>
/// Hosts the real Bonsai app in the test process.
/// <list type="bullet">
/// <item>Environment "Test": appsettings.Development.json / Production.json and user secrets are never loaded.</item>
/// <item>SQLite file database in a private temp directory (<see cref="RootPath"/>), demo mode with seeded family and admin.</item>
/// <item>Content root = src/Bonsai; web root = a private temp copy of src/Bonsai/wwwroot without the media folder,
/// so uploads and seeded media never touch the source tree (<see cref="WebRootPath"/>, <see cref="MediaPath"/>).</item>
/// <item>TestServer by default, or real Kestrel on a random port (<see cref="BonsaiAppOptions.UseKestrel"/>, <see cref="ServerAddress"/>).</item>
/// </list>
/// Call <see cref="WaitForStartupAsync"/> before the first request, so tests never see the loading page.
/// Front-end assets (wwwroot/assets) must be built beforehand (npm ci and npm run build in src/Bonsai) for UI tests.
/// </summary>
/// <example>
/// <code>
/// await using var app = new BonsaiAppFactory();
/// await app.WaitForStartupAsync();
/// var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
/// var response = await client.GetAsync("/");
/// </code>
/// </example>
public class BonsaiAppFactory : WebApplicationFactory<Program>
{
    /// <summary>Email of the demo admin account.</summary>
    public const string AdminEmail = "admin@example.com";

    /// <summary>Password of the demo admin account.</summary>
    public const string AdminPassword = "123456";

    /// <summary>Environment name of the hosted app.</summary>
    public const string EnvironmentName = "Test";

    private readonly TempDirectory _root;
    private bool _kestrelStarted;

    /// <summary>
    /// Creates a TestServer-based factory with default options.
    /// </summary>
    public BonsaiAppFactory() : this(new BonsaiAppOptions())
    {
    }

    /// <summary>
    /// Creates a factory with the given options.
    /// </summary>
    public BonsaiAppFactory(BonsaiAppOptions options)
    {
        Options = options ?? new BonsaiAppOptions();

        _root = new TempDirectory("app");
        WebRootPath = _root.Combine("wwwroot");
        MediaPath = Path.Combine(WebRootPath, "media");
        DatabasePath = _root.Combine("bonsai.db");

        PrepareWebRoot();

        if (Options.UseKestrel)
            UseKestrel(0);
    }

    #region Properties

    /// <summary>
    /// Options this factory was created with.
    /// </summary>
    public BonsaiAppOptions Options { get; }

    /// <summary>
    /// Private temp directory holding the database and the web root.
    /// </summary>
    public string RootPath => _root.Path;

    /// <summary>
    /// Web root of the hosted app (temp copy of src/Bonsai/wwwroot).
    /// </summary>
    public string WebRootPath { get; }

    /// <summary>
    /// Media folder of the hosted app (WebRootPath/media).
    /// </summary>
    public string MediaPath { get; }

    /// <summary>
    /// Path of the SQLite database file.
    /// </summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Base address of the Kestrel server, e.g. "http://127.0.0.1:51234" (no trailing slash).
    /// Starts the server if needed. Only available when <see cref="BonsaiAppOptions.UseKestrel"/> is set.
    /// </summary>
    public string ServerAddress
    {
        get
        {
            if (!Options.UseKestrel)
                throw new InvalidOperationException("ServerAddress is only available with BonsaiAppOptions.UseKestrel = true.");

            EnsureStarted();

            var server = Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
                          ?? throw new InvalidOperationException("Kestrel did not report a listening address.");
            return address.TrimEnd('/');
        }
    }

    #endregion

    #region Public methods

    /// <summary>
    /// Starts the host (if needed), waits until all startup tasks (migrations, seed, search index, ...) are done
    /// and then until no background job (e.g. the initial TreeLayoutJob) is unfinished.
    /// The tree job finishes (with an error) even when graphviz is missing.
    /// </summary>
    /// <param name="timeout">Overall timeout; default 2 minutes.</param>
    public async Task WaitForStartupAsync(TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeSpan.FromMinutes(2);
        using var cts = new CancellationTokenSource(limit);

        EnsureStarted();

        var startup = Services.GetRequiredService<StartupService>();
        try
        {
            await startup.WaitForStartup().WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Bonsai startup tasks did not complete within {limit}. A startup task has probably failed: check the log output.");
        }

        while (true)
        {
            using (var scope = Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                if (!await db.JobStates.AnyAsync(x => x.FinishDate == null, CancellationToken.None))
                    break;
            }

            if (cts.IsCancellationRequested)
                throw new TimeoutException($"Background jobs did not finish within {limit}.");

            await Task.Delay(100, CancellationToken.None);
        }

        // the dynamic config cache is process-wide: make sure it reflects this app's database
        GlobalState.ResetDynamicConfigCache();
    }

    /// <summary>
    /// Creates a DI scope of the hosted app, e.g. to arrange data with AppDbContext or UserManager.
    /// </summary>
    public IServiceScope CreateScope() => Services.CreateScope();

    #endregion

    #region WebApplicationFactory overrides

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.UseContentRoot(TestPaths.BonsaiProjectDir);
        builder.UseWebRoot(WebRootPath);

        // replaces the http://0.0.0.0:80 default of Program; Kestrel mode binds to a random loopback port
        builder.UseUrls("http://127.0.0.1:0");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(GetSettings());
        });

        if (Options.ConfigureServices != null)
            builder.ConfigureServices(Options.ConfigureServices);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Cleanup();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
            Cleanup();
    }

    #endregion

    #region Helpers

    /// <summary>
    /// Configuration overrides applied on top of appsettings.json.
    /// </summary>
    private Dictionary<string, string> GetSettings()
    {
        var settings = new Dictionary<string, string>
        {
            ["ConnectionStrings:UseEmbeddedDatabase"] = "true",
            ["ConnectionStrings:EmbeddedDatabase"] = $"Data Source={DatabasePath}",
            ["ConnectionStrings:Database"] = "", // never replicate from PostgreSQL
            ["Auth:AllowPasswordAuth"] = "true",
            ["Locale"] = TestCulture.Locale,
            ["DemoMode:Enabled"] = "true",
            ["DemoMode:CreateDefaultPages"] = Options.CreateDefaultPages ? "true" : "false",
            ["DemoMode:CreateDefaultAdmin"] = Options.CreateDefaultAdmin ? "true" : "false",
            ["DemoMode:ClearOnStartup"] = "false",
            ["DemoMode:DefaultAdminEmail"] = AdminEmail,
            ["DemoMode:DefaultAdminPassword"] = AdminPassword,
            ["WebServer:RequireHttps"] = "false",
            ["Debug:DetailedExceptions"] = "false",
        };

        foreach (var (key, value) in Options.Settings)
            settings[key] = value;

        return settings;
    }

    /// <summary>
    /// Copies src/Bonsai/wwwroot (assets etc.) except the media folder, and creates an empty media folder.
    /// </summary>
    private void PrepareWebRoot()
    {
        var sourceMedia = Path.Combine(TestPaths.WwwRootPath, "media");

        if (Directory.Exists(TestPaths.WwwRootPath))
            TempDirectory.CopyRecursive(TestPaths.WwwRootPath, WebRootPath, p => string.Equals(p, sourceMedia, StringComparison.OrdinalIgnoreCase));

        Directory.CreateDirectory(MediaPath);
    }

    /// <summary>
    /// Builds and starts the host on first use, and checks that it is isolated from the source tree.
    /// </summary>
    private void EnsureStarted()
    {
        if (Options.UseKestrel)
        {
            if (!_kestrelStarted)
            {
                StartServer();
                _kestrelStarted = true;
            }
        }
        else
        {
            _ = Server; // builds and starts the TestServer
        }

        var env = Services.GetRequiredService<IWebHostEnvironment>();
        if (env.EnvironmentName != EnvironmentName)
            throw new InvalidOperationException($"The test host runs in environment '{env.EnvironmentName}' instead of '{EnvironmentName}'.");

        if (!string.Equals(Path.GetFullPath(env.WebRootPath), Path.GetFullPath(WebRootPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"The test host uses web root '{env.WebRootPath}' instead of '{WebRootPath}'.");
    }

    private void Cleanup()
    {
        // pooled SQLite connections keep the database file locked
        SqliteConnection.ClearAllPools();
        _root.Dispose();
    }

    #endregion
}
