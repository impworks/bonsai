using System.Security.Claims;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

[assembly: AssemblyFixture(typeof(UiAssemblyFixture))]

namespace Bonsai.Tests.UI.Infrastructure;

/// <summary>
/// One per test run (xUnit v3 assembly fixture):
/// <list type="bullet">
/// <item>makes sure Playwright's Chromium is installed (no-op when it already is);</item>
/// <item>hosts Bonsai on Kestrel with the seeded demo family (<see cref="App"/>, <see cref="BaseUrl"/>);</item>
/// <item>launches Chromium (headless unless HEADED=1);</item>
/// <item>creates an editor and a plain reader account and logs in once per <see cref="Role"/>
/// through the real login form, keeping the storage state (auth cookies) for new browser contexts.</item>
/// </list>
/// </summary>
public sealed class UiAssemblyFixture : IAsyncLifetime
{
    /// <summary>Password of all accounts created by the UI tests.</summary>
    public const string Password = "Passw0rd!";

    /// <summary>Email of the editor account.</summary>
    public const string EditorEmail = "ui-editor@example.com";

    /// <summary>Email of the plain reader account.</summary>
    public const string UserEmail = "ui-user@example.com";

    private readonly Dictionary<Role, string> _storageStates = new();

    /// <summary>The hosted app.</summary>
    public BonsaiAppFactory App { get; private set; }

    /// <summary>Base address of the hosted app, e.g. "http://127.0.0.1:51234".</summary>
    public string BaseUrl { get; private set; }

    /// <summary>Playwright driver.</summary>
    public IPlaywright Playwright { get; private set; }

    /// <summary>Shared Chromium instance (each test uses its own browser contexts).</summary>
    public IBrowser Browser { get; private set; }

    /// <summary>
    /// Returns the storage state JSON (auth cookies) of the given role, or null for <see cref="Role.Anonymous"/>.
    /// </summary>
    public string GetStorageState(Role role) => role == Role.Anonymous ? null : _storageStates[role];

    /// <summary>
    /// Returns the login credentials of the given role.
    /// </summary>
    public static (string Email, string Password) GetCredentials(Role role) => role switch
    {
        Role.Admin => (BonsaiAppFactory.AdminEmail, BonsaiAppFactory.AdminPassword),
        Role.Editor => (EditorEmail, Password),
        Role.User => (UserEmail, Password),
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null)
    };

    public async ValueTask InitializeAsync()
    {
        EnsureBrowserInstalled();

        // the app may need a few seconds on a cold CI runner: be generous with the assertion timeout
        SetDefaultExpectTimeout(15_000);

        App = UiAppHost.Create();
        await App.WaitForStartupAsync();
        BaseUrl = App.ServerAddress;

        await CreateUserAsync(App, EditorEmail, Password, UserRole.Editor);
        await CreateUserAsync(App, UserEmail, Password, UserRole.User);

        Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        Browser = await Playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = Environment.GetEnvironmentVariable("HEADED") != "1"
        });

        foreach (var role in new[] { Role.Admin, Role.Editor, Role.User })
            _storageStates[role] = await LoginAsync(role);
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser != null)
            await Browser.DisposeAsync();

        Playwright?.Dispose();

        if (App != null)
            await App.DisposeAsync();
    }

    #region Helpers for tests

    /// <summary>
    /// Creates a password account with the given role.
    /// Users with <see cref="UserRole.Unvalidated"/> are created with IsValidated = false, like after a registration.
    /// </summary>
    public static async Task<AppUser> CreateUserAsync(BonsaiAppFactory app, string email, string password, UserRole role, string name = "Тестов Тест Тестович")
    {
        using var scope = app.CreateScope();
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var parts = name.Split(' ');
        var user = new AppUser
        {
            IsValidated = role != UserRole.Unvalidated,
            AuthType = AuthType.Password,
            UserName = email,
            Email = email,
            LastName = parts.ElementAtOrDefault(0) ?? "",
            FirstName = parts.ElementAtOrDefault(1) ?? "",
            MiddleName = parts.ElementAtOrDefault(2) ?? "",
            Birthday = "1980.01.01"
        };

        Check(await userMgr.CreateAsync(user, password), "create user " + email);
        Check(await userMgr.AddToRoleAsync(user, role.ToString()), "add role to " + email);
        return user;

        static void Check(IdentityResult result, string action)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException($"Failed to {action}: {string.Join("; ", result.Errors.Select(x => x.Description))}");
        }
    }

    /// <summary>
    /// Returns a principal of the given account, e.g. to call manager services that record the author of a change.
    /// </summary>
    public async Task<ClaimsPrincipal> GetPrincipalAsync(IServiceProvider services, string email)
    {
        var userMgr = services.GetRequiredService<UserManager<AppUser>>();
        var factory = services.GetRequiredService<IUserClaimsPrincipalFactory<AppUser>>();
        var user = await userMgr.FindByEmailAsync(email) ?? throw new InvalidOperationException($"User {email} not found.");
        return await factory.CreateAsync(user);
    }

    /// <summary>
    /// Fills and submits the real login form.
    /// </summary>
    public static async Task SubmitLoginFormAsync(IPage page, string email, string password)
    {
        await page.GotoAsync("/auth/login");
        await page.GetByLabel("Username").FillAsync(email);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Log in", Exact = true }).ClickAsync();
    }

    #endregion

    #region Private helpers

    /// <summary>
    /// Installs Chromium for this Playwright version, if it is missing. CI installs it with --with-deps beforehand.
    /// </summary>
    private static void EnsureBrowserInstalled()
    {
        var exitCode = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        if (exitCode != 0)
            throw new InvalidOperationException($"'playwright install chromium' failed with exit code {exitCode}.");
    }

    /// <summary>
    /// Logs in through the real form and returns the storage state.
    /// </summary>
    private async Task<string> LoginAsync(Role role)
    {
        var (email, password) = GetCredentials(role);

        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = BaseUrl, Locale = TestCulture.Locale });
        var page = await context.NewPageAsync();

        await SubmitLoginFormAsync(page, email, password);

        // a successful login redirects to the main page, where the account menu replaces the "Log in" link
        try
        {
            await Expect(page.Locator(".user-image")).ToBeVisibleAsync();
        }
        catch (PlaywrightException ex)
        {
            var text = await page.ContentAsync(); var resp = await page.GotoAsync("/"); text += "\nSTATUS " + resp?.Status + "\n" + await page.ContentAsync();
            throw new InvalidOperationException($"Login as {role} ({email}) failed at {page.Url}. Page text:\n{text}", ex);
        }

        return await context.StorageStateAsync();
    }

    #endregion
}
