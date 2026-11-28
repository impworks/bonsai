using System.Text.RegularExpressions;
using Bonsai.Data.Models;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Login, logout and access rules of the roles. Every test logs in with its own fresh browser context;
/// tests that need a throwaway account create their own (wrong passwords count towards the lockout).
/// </summary>
public class AuthTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task Anonymous_visitor_is_sent_to_login_page()
    {
        var page = await NewPageAsync(Role.Anonymous);

        await page.GotoAsync("/");

        await Expect(page).ToHaveURLAsync(new Regex("/auth/login"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Log in", Level = 1 })).ToBeVisibleAsync();
        await Expect(page.GetByText("Page is only available to registered users.")).ToBeVisibleAsync();

        // demo mode shows the admin credentials
        await Expect(page.GetByText("Demo admin account:")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Login_with_password_opens_requested_page()
    {
        var page = await NewPageAsync(Role.Anonymous);
        var (email, password) = UiAssemblyFixture.GetCredentials(Role.User);

        // the return URL survives the login
        await page.GotoAsync("/s?query=" + Uri.EscapeDataString("Семенов"));
        await Expect(page).ToHaveURLAsync(new Regex("/auth/login\\?returnUrl=", RegexOptions.IgnoreCase));

        await page.GetByLabel("Username").FillAsync(email);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Log in", Exact = true }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Search results" })).ToBeVisibleAsync();
        await Expect(page.Locator(".account-text")).ToContainTextAsync("Тест Тестов");
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        var page = await NewPageAsync(Role.Anonymous);
        var (email, password) = UiAssemblyFixture.GetCredentials(Role.User);

        await UiAssemblyFixture.SubmitLoginFormAsync(page, email, password);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Updated pages" })).ToBeVisibleAsync();

        // the account menu is a popover opened by clicking the user name
        await page.Locator(".account-text .user-popover-toggle").ClickAsync();
        await page.Locator(".popover").GetByRole(AriaRole.Link, new() { Name = "Log out" }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new Regex("/auth/login"));
        await Expect(page.GetByLabel("Username")).ToBeVisibleAsync();

        // the session is gone: protected pages redirect to the login page again
        await page.GotoAsync("/admin/pages");
        await Expect(page).ToHaveURLAsync(new Regex("/auth/login"));
    }

    [Fact]
    public async Task Wrong_password_shows_error()
    {
        var email = $"ui-wrong-{UniqueToken()}@example.com";
        await UiAssemblyFixture.CreateUserAsync(App, email, UiAssemblyFixture.Password, UserRole.User);
        var page = await NewPageAsync(Role.Anonymous);

        await UiAssemblyFixture.SubmitLoginFormAsync(page, email, "not-the-password");

        await Expect(page.GetByText("Authorization failed.")).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Username")).ToBeVisibleAsync();
        await Expect(page.Locator(".user-image")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Unvalidated_user_sees_pending_message()
    {
        var email = $"ui-new-{UniqueToken()}@example.com";
        await UiAssemblyFixture.CreateUserAsync(App, email, UiAssemblyFixture.Password, UserRole.Unvalidated);
        var page = await NewPageAsync(Role.Anonymous);

        await UiAssemblyFixture.SubmitLoginFormAsync(page, email, UiAssemblyFixture.Password);

        await Expect(page.GetByText("Your account has not yet been checked by the administrator.")).ToBeVisibleAsync();
        await page.GotoAsync("/");
        await Expect(page).ToHaveURLAsync(new Regex("/auth/login"));
    }

    [Fact]
    public async Task Reader_cannot_open_admin_area()
    {
        var page = await NewPageAsync(Role.User);

        await page.GotoAsync("/admin/pages");

        // access denied leads to the login page, which sends a logged-in user to the main page
        await Expect(page).ToHaveURLAsync(MainPageUrl);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Updated pages" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Editor_can_edit_pages_but_not_manage_users()
    {
        var page = await NewPageAsync(Role.Editor);

        await page.GotoAsync("/admin/pages");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Page index" })).ToBeVisibleAsync();

        var menu = page.Locator(".side-menu");
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Pages" })).ToBeVisibleAsync();
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Access" })).ToHaveCountAsync(0);
        await Expect(menu.GetByRole(AriaRole.Link, new() { Name = "Config" })).ToHaveCountAsync(0);

        await page.GotoAsync("/admin/users");
        await Expect(page).ToHaveURLAsync(MainPageUrl);
    }
}
