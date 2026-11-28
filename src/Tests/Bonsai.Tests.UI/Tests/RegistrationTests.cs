using System.Text.RegularExpressions;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// First-run registration: on an empty installation the first registered user becomes the administrator.
/// Needs its own app host without the demo admin. It runs alone: the dynamic config cache of
/// BonsaiConfigService is static, i.e. shared by both hosts in this process (both databases hold the same
/// default config, and the cache is reset when the test is done).
/// </summary>
[Collection(Collections.SeparateHost)]
public class RegistrationTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    private BonsaiAppFactory _app;

    public override async ValueTask InitializeAsync()
    {
        _app = UiAppHost.Create(createDefaultAdmin: false, createDefaultPages: false);
        await _app.WaitForStartupAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        if (_app != null)
            await _app.DisposeAsync();

        // make the shared host reload its own dynamic config
        GlobalState.ResetDynamicConfigCache();
    }

    [Fact]
    public async Task First_user_registers_and_becomes_administrator()
    {
        var page = await NewPageAsync(_app.ServerAddress, storageState: null);

        // without users, the login page sends the visitor to the registration form
        await page.GotoAsync("/auth/login");
        await Expect(page).ToHaveURLAsync(new Regex("/auth/register"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Registration" })).ToBeVisibleAsync();
        await Expect(page.GetByText("Your account will get administration rights.")).ToBeVisibleAsync();

        // the labels of this form are not bound to the inputs: use the model-bound ids
        await page.Locator("#LastName").FillAsync("Первый");
        await page.Locator("#FirstName").FillAsync("Администратор");
        await page.Locator("#MiddleName").FillAsync("Системович");
        await page.Locator("#Birthday").FillAsync("1975.04.03");
        await page.Locator("#Birthday").PressAsync("Escape");
        await page.Locator("#Email").FillAsync("first-admin@example.com");
        await page.Locator("#Password").FillAsync("Secret123!");
        await page.Locator("#PasswordCopy").FillAsync("Secret123!");
        await Expect(page.GetByLabel("Create personal page")).ToBeCheckedAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Submit" }).ClickAsync();

        // logged in right away, with a personal page and access to the admin area
        await Expect(page.Locator(".account-text")).ToContainTextAsync("Администратор Первый");
        await page.GotoAsync("/admin/home");
        await Expect(page.Locator(".side-menu .list-group-item.active")).ToContainTextAsync("Dashboard");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Администратор Первый created page" })).ToBeVisibleAsync();
        await Expect(page.Locator(".side-menu").GetByRole(AriaRole.Link, new() { Name = "Config" })).ToBeVisibleAsync();

        await page.GotoAsync(PageUrl("Первый_Администратор_Системович"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Первый Администратор Системович", Level = 1 })).ToBeVisibleAsync();

        // the next visitor registers as a regular user who has to be validated by the administrator
        var other = await NewPageAsync(_app.ServerAddress, storageState: null);
        await other.GotoAsync("/auth/register");
        await Expect(other.GetByRole(AriaRole.Heading, new() { Name = "Registration" })).ToBeVisibleAsync();
        await Expect(other.GetByText("Your account will be validated by the administrator", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(other.GetByText("Your account will get administration rights.")).ToHaveCountAsync(0);
    }
}
