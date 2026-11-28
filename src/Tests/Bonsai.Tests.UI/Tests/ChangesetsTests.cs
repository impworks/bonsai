using Bonsai.Areas.Admin.Logic;
using Bonsai.Data;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Change history: viewing the diff of a page edit and reverting it.
/// </summary>
public class ChangesetsTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task View_page_diff_and_revert_it()
    {
        // arrange: a page with two recorded edits of its description
        // (a diff compares a changeset with the previous one of the same page)
        var person = await CreatePersonAsync("Тестов Историй", isMale: true);
        await EditDescriptionAsync(person.Id, "Исходный текст страницы.");
        await EditDescriptionAsync(person.Id, "Изменённый текст страницы.");

        var page = await NewPageAsync();

        // the history of the page lists the edit
        await page.GotoAsync($"/admin/changes?EntityId={person.Id}");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Changesets" })).ToBeVisibleAsync();
        await Expect(page.Locator("tr.admin-row")).ToHaveCountAsync(2);
        var row = page.Locator("tr.admin-row").First; // newest first
        await Expect(row).ToContainTextAsync("Updated");
        await Expect(row).ToContainTextAsync("Админ Тестовый");

        // details show the diff of the text
        await row.GetByRole(AriaRole.Link, new() { Name = person.Title }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Contents" })).ToBeVisibleAsync();
        var diff = page.Locator("dl.changeset");
        await Expect(diff).ToContainTextAsync("Text");
        // HtmlDiff marks only the changed parts of the words with del/ins
        await Expect(diff.Locator("del").First).ToBeVisibleAsync();
        await Expect(diff.Locator("ins").First).ToBeVisibleAsync();
        await Expect(diff).ToContainTextAsync("текст страницы.");

        // revert
        await page.GetByRole(AriaRole.Link, new() { Name = "Restore" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Restore page" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Restore" }).ClickAsync();
        await ExpectToastAsync(page, "Changeset was reverted.");

        // the page has the original text again, and the revert is a new changeset
        await page.GotoAsync(PageUrl(person.Key));
        await Expect(page.Locator(".typography").First).ToContainTextAsync("Исходный текст страницы.");

        await page.GotoAsync($"/admin/changes?EntityId={person.Id}");
        await Expect(page.Locator("tr.admin-row")).ToHaveCountAsync(3);
        await Expect(page.Locator("tr.admin-row").First).ToContainTextAsync("Restored");
    }

    /// <summary>
    /// Changes the page description through PagesManagerService, as the demo admin.
    /// </summary>
    private async Task EditDescriptionAsync(Guid pageId, string description)
    {
        await ArrangeAsync<object>(async (services, _) =>
        {
            var principal = await Fixture.GetPrincipalAsync(services, BonsaiAppFactory.AdminEmail);
            var pagesSvc = services.GetRequiredService<PagesManagerService>();
            var vm = await pagesSvc.RequestUpdateAsync(pageId, principal);
            vm.Description = description;
            await pagesSvc.UpdateAsync(vm, principal);
            await services.GetRequiredService<AppDbContext>().SaveChangesAsync();
            return null;
        });
    }
}
