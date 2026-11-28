using System.Text.RegularExpressions;
using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.DynamicConfig;
using Bonsai.Data;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Toggles AllowGuests in the admin settings. This changes global state of the shared host,
/// so it runs alone (after all parallel tests) and restores the original settings afterwards.
/// </summary>
[Collection(Collections.Exclusive)]
public class GuestsTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    private UpdateDynamicConfigVM _original;

    public override async ValueTask InitializeAsync()
    {
        using var scope = App.CreateScope();
        _original = await scope.ServiceProvider.GetRequiredService<DynamicConfigManagerService>().RequestUpdateAsync();
    }

    public override async ValueTask DisposeAsync()
    {
        using (var scope = App.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<DynamicConfigManagerService>().UpdateAsync(_original);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        GlobalState.ResetDynamicConfigCache();
        await base.DisposeAsync();
    }

    [Fact]
    public async Task Allowing_guests_opens_pages_to_anonymous_visitors()
    {
        Assert.False(_original.AllowGuests, "The demo setup is expected to start with guests disallowed.");

        var guest = await NewPageAsync(Role.Anonymous);
        await guest.GotoAsync("/");
        await Expect(guest).ToHaveURLAsync(new Regex("/auth/login"));

        // allow guests in the settings
        var admin = await NewPageAsync();
        await admin.GotoAsync("/admin/config");
        await Expect(admin.GetByRole(AriaRole.Heading, new() { Name = "Settings" })).ToBeVisibleAsync();
        await admin.GetByText("Any visitor can read").ClickAsync();
        await Expect(admin.GetByLabel("Any visitor can read")).ToBeCheckedAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await ExpectToastAsync(admin, "Settings saved.");

        // a guest can read pages now, and sees the "Log in" link instead of the account menu
        await guest.GotoAsync("/");
        await Expect(guest.GetByRole(AriaRole.Heading, new() { Name = "Updated pages" })).ToBeVisibleAsync();
        await Expect(guest.Locator(".account-text").GetByRole(AriaRole.Link, new() { Name = "Log in" })).ToBeVisibleAsync();

        await guest.GotoAsync(PageUrl("Барсик"));
        await Expect(guest.GetByRole(AriaRole.Heading, new() { Name = "Барсик", Level = 1 })).ToBeVisibleAsync();

        // but not the admin area
        await guest.GotoAsync("/admin/pages");
        await Expect(guest).ToHaveURLAsync(new Regex("/auth/login"));

        // disallow guests again through the UI
        await admin.GotoAsync("/admin/config");
        await admin.GetByText("Only registered can read").ClickAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await ExpectToastAsync(admin, "Settings saved.");

        await guest.GotoAsync("/");
        await Expect(guest).ToHaveURLAsync(new Regex("/auth/login"));
    }
}
