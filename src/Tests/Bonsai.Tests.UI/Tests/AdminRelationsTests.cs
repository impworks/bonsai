using Bonsai.Data.Models;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Relation editor: selectize-based pickers for the type and the related pages.
/// </summary>
public class AdminRelationsTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task Create_spouse_relation_and_reject_duplicate()
    {
        var husband = await CreatePersonAsync("Мужев Супруг", isMale: true);
        var wife = await CreatePersonAsync("Женина Супруга", isMale: false);
        // two editors fill in the same relation at the same time
        var page = await NewPageAsync();
        var concurrent = await NewPageAsync();
        await FillRelationFormAsync(page, "Spouse", husband, wife);
        await FillRelationFormAsync(concurrent, "Spouse", husband, wife);

        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await ExpectToastAsync(page, "Relation created.");

        // the second one is rejected by the server-side validation
        await concurrent.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(concurrent.GetByText("The same relation already exists.")).ToBeVisibleAsync();
        await Expect(concurrent.GetByRole(AriaRole.Heading, new() { Name = "Create relation" })).ToBeVisibleAsync();

        // both pages show the relation (the inverse one is created automatically)
        await page.GotoAsync(PageUrl(husband.Key));
        var sidebar = page.Locator(".sidebar").Filter(new() { Visible = true });
        await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "Женина" })).ToBeVisibleAsync();

        await page.GotoAsync(PageUrl(wife.Key));
        sidebar = page.Locator(".sidebar").Filter(new() { Visible = true });
        await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = "Мужев" })).ToBeVisibleAsync();

        // a new form no longer offers the already related page
        await page.GotoAsync("/admin/relations/create");
        await PickAsync(page, "type", "Spouse", "Spouse");
        await PickAsync(page, "destination", husband.Title, husband.Title);
        var source = page.Locator(".form-row[data-tier='source']");
        await source.Locator(".selectize-input").ClickAsync();
        await source.Locator(".selectize-input input").PressSequentiallyAsync(wife.Title);
        await Expect(source.Locator(".selectize-dropdown .option").Filter(new() { HasText = wife.Title })).ToHaveCountAsync(0);
    }

    /// <summary>
    /// Opens the "create relation" form and picks the type and both pages.
    /// The form rows have a data-tier attribute: the labels of the page pickers depend on the relation type
    /// (e.g. both are "Spouse"), so they cannot identify the pickers.
    /// </summary>
    private static async Task FillRelationFormAsync(IPage page, string type, Page destination, Page source)
    {
        await page.GotoAsync("/admin/relations/create");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Create relation" })).ToBeVisibleAsync();

        await PickAsync(page, "type", type, type);
        await PickAsync(page, "destination", destination.Title, destination.Title);
        await PickAsync(page, "source", source.Title, source.Title);
    }

    /// <summary>
    /// Types into a selectize picker and clicks the matching option.
    /// </summary>
    private static async Task PickAsync(IPage page, string tier, string query, string option)
    {
        var row = page.Locator($".form-row[data-tier='{tier}']");
        await row.Locator(".selectize-input").ClickAsync();
        await row.Locator(".selectize-input input").PressSequentiallyAsync(query);

        var item = row.Locator(".selectize-dropdown .option").Filter(new() { HasText = option });
        await item.First.ClickAsync();

        await Expect(row.Locator(".selectize-input .item")).ToContainTextAsync(option);
    }
}
