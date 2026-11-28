using System.Text.RegularExpressions;
using Bonsai.Data.Models;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// User management: an administrator validates a newly registered account.
/// </summary>
public class AdminUsersTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task Admin_validates_new_user()
    {
        var token = UniqueToken();
        var email = $"ui-validate-{token}@example.com";
        await UiAssemblyFixture.CreateUserAsync(App, email, UiAssemblyFixture.Password, UserRole.Unvalidated, $"Новиков{token} Новичок Новикович");

        var admin = await NewPageAsync();
        await admin.GotoAsync("/admin/users?SearchQuery=" + Uri.EscapeDataString(email));
        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "User index" })).ToBeVisibleAsync();

        var row = admin.Locator("tr.admin-row").Filter(new() { HasText = email });
        await Expect(row).ToContainTextAsync("New");
        await row.GetByRole(AriaRole.Link, new() { Name = $"Новиков{token}" }).ClickAsync();

        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "User validation" })).ToBeVisibleAsync();
        await Expect(admin.GetByLabel("E-mail")).ToHaveValueAsync(email);
        await admin.GetByLabel("Access", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = "Reader" });
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await ExpectToastAsync(admin, "User updated");
        row = admin.Locator("tr.admin-row").Filter(new() { HasText = email });
        await Expect(row).ToContainTextAsync("Reader");

        // the validated user can now log in
        var user = await NewPageAsync(Role.Anonymous);
        await UiAssemblyFixture.SubmitLoginFormAsync(user, email, UiAssemblyFixture.Password);
        await Expect(user.GetByRole(AriaRole.Heading, new() { Name = "Updated pages" })).ToBeVisibleAsync();
        await Expect(user.Locator(".account-text")).ToContainTextAsync($"Новиков{token}");
        await Expect(user).ToHaveURLAsync(MainPageUrl);
    }
}
