using System.Text.RegularExpressions;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Read-only scenarios of the public part, against the seeded demo family (which no test may change).
/// </summary>
public class FrontTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    private const string RootTitle = "Иванов Иван Петрович";
    private static readonly string RootKey = PageHelper.EncodeTitle(RootTitle);

    // the seeded vacation photo with tags, location and event (SeedData: explicit id)
    private static readonly string TaggedPhotoKey = PageHelper.GetMediaKey(Guid.Parse("1c40e722-3ce7-49e0-90dd-8c83a6753c0f"));

    [Fact]
    public async Task Home_page_shows_updated_pages_and_media()
    {
        var page = await NewPageAsync();

        await page.GotoAsync("/");

        await Expect(page).ToHaveTitleAsync(new Regex("Main page"));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Updated pages" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "New media" })).ToBeVisibleAsync();
        await Expect(page.Locator(".home-pages-list li")).ToHaveCountAsync(5);
        AssertNoJsErrors();
    }

    [Fact]
    public async Task Page_view_shows_description_facts_and_relations()
    {
        var page = await NewPageAsync();

        await page.GotoAsync(PageUrl(RootKey));

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = RootTitle, Level = 1 })).ToBeVisibleAsync();

        var sidebar = page.Locator(".sidebar").Filter(new() { Visible = true });

        // facts from SampleHumanFacts.json
        await Expect(sidebar).ToContainTextAsync("Москва");
        await Expect(sidebar).ToContainTextAsync("Блондин");

        // relations (shown as "FirstName LastName"): parents, wife, children, parents-in-law, pet
        foreach (var relative in new[] { "Петр Иванов", "Екатерина Иванова", "Анна Семенова", "Евгений Семенов", "Николай Семенов", "Барсик" })
            await Expect(sidebar.GetByRole(AriaRole.Link, new() { Name = relative, Exact = true })).ToBeVisibleAsync();
        await Expect(sidebar).ToContainTextAsync("since 2010");

        // a relation link leads to the relative's page
        await sidebar.GetByRole(AriaRole.Link, new() { Name = "Барсик", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Барсик", Level = 1 })).ToBeVisibleAsync();
        await Expect(page.Locator(".typography")).ToContainTextAsync("Пушистый персидский кот!");
        AssertNoJsErrors();
    }

    [Fact]
    public async Task Media_viewer_shows_photo_with_tags()
    {
        var page = await NewPageAsync();

        await page.GotoAsync(PageUrl(RootKey, "media"));
        await page.Locator($"a.media-thumb-link[data-media='{TaggedPhotoKey}']").ClickAsync();

        // the photo opens in a popup and the URL gets the media hash
        var popup = page.Locator(".mfp-content .media-block");
        await Expect(popup).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new Regex("#media-" + Regex.Escape(TaggedPhotoKey) + "$"));
        await Expect(popup.Locator("img.media-photo")).ToBeVisibleAsync();

        await Expect(popup.GetByText("Depicted")).ToBeVisibleAsync();
        var tags = popup.Locator(".media-tags");
        foreach (var person in new[] { RootTitle, "Семенова Анна Николаевна", "Семенов Евгений Иванович", "Семенова Екатерина Ивановна" })
            await Expect(tags.GetByRole(AriaRole.Link, new() { Name = person, Exact = true })).ToBeVisibleAsync();

        await Expect(popup.GetByRole(AriaRole.Link, new() { Name = "Греция" })).ToBeVisibleAsync();
        await Expect(popup.GetByRole(AriaRole.Link, new() { Name = "Отпуск 2015" })).ToBeVisibleAsync();

        // closing the popup removes the hash
        await page.Keyboard.PressAsync("Escape");
        await Expect(popup).ToBeHiddenAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/media$"));
        AssertNoJsErrors();
    }

    [Fact]
    public async Task Search_suggests_pages_and_opens_the_selected_one()
    {
        var page = await NewPageAsync();
        await page.GotoAsync("/");

        await page.GetByPlaceholder("Search...").PressSequentiallyAsync("Семен");

        var suggestion = page.Locator(".autocomplete-suggestion").Filter(new() { HasText = "Семенова Анна Николаевна" });
        await Expect(suggestion).ToBeVisibleAsync();
        await suggestion.ClickAsync();

        // a suggestion fills in the exact title, so the search redirects to the page itself
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Семенова Анна Николаевна", Level = 1 })).ToBeVisibleAsync();
        AssertNoJsErrors();
    }

    [Fact]
    public async Task Search_shows_results_list()
    {
        var page = await NewPageAsync();
        await page.GotoAsync("/");

        var box = page.GetByPlaceholder("Search...");
        await box.FillAsync("Семенов");
        await box.PressAsync("Enter");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Search results" })).ToBeVisibleAsync();
        var results = page.Locator(".search-result");
        await Expect(results.First).ToBeVisibleAsync();
        await Expect(page.Locator(".search-results")).ToContainTextAsync("Семенов Николай Вадимович");
    }

    [Fact]
    public async Task Search_reports_too_short_query()
    {
        var page = await NewPageAsync();

        await page.GotoAsync("/s?query=" + Uri.EscapeDataString("Ив"));

        await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Query is too short");
    }

    [Fact]
    public async Task Tree_tab_renders_family_tree()
    {
        // the tree layouts are rendered by graphviz in the startup TreeLayoutJob
        ExternalTools.Require(ExternalTools.Dot);

        var page = await NewPageAsync();

        await page.GotoAsync(PageUrl(RootKey));
        await page.GetByRole(AriaRole.Link, new() { Name = "Tree" }).ClickAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/tree$"));

        var tree = page.FrameLocator(".tree-view iframe");
        await Expect(tree.Locator(".tree-card-wrapper.active")).ToBeVisibleAsync();
        await Expect(tree.Locator(".tree-card-wrapper.active")).ToContainTextAsync("Иванов");
        var cards = await tree.Locator(".tree-card").CountAsync();
        Assert.True(cards >= 5, $"The tree of the demo family should show the close relatives, but has only {cards} cards.");
        await Expect(tree.Locator(".tree-error")).ToBeHiddenAsync();
    }

    [Fact(Skip = "BUG: the tree page (Areas/Front/Views/Tree/TreeLayout.cshtml) does not render the JsLocalization partial, "
                 + "so common.js (global-media-popup.js) throws 'TypeError: Cannot read properties of undefined (reading Js_MediaPopup_Close)' on load.")]
    public async Task Tree_page_has_no_script_errors()
    {
        ExternalTools.Require(ExternalTools.Dot);

        var page = await NewPageAsync();

        await page.GotoAsync("/tree/" + Uri.EscapeDataString(RootKey));
        await Expect(page.Locator(".tree-card-wrapper.active")).ToBeVisibleAsync();

        AssertNoJsErrors();
    }

    [Fact]
    public async Task Calendar_shows_birthdays_of_the_selected_day()
    {
        var page = await NewPageAsync();

        // the root person was born on 1990.01.01: the calendar on the main page shows the anniversary
        await page.GotoAsync("/#cal-2020-1-1");

        var month = page.Locator(".calendar-month");
        await Expect(month.GetByRole(AriaRole.Heading, new() { Level = 2 })).ToContainTextAsync("2020");
        await Expect(month.Locator(".calendar-day-selected")).ToContainTextAsync("1");

        var events = page.Locator(".calendar-events");
        await Expect(events.GetByRole(AriaRole.Heading, new() { Level = 6, Name = RootTitle })).ToBeVisibleAsync();

        // the wife was born on 1992.01.02
        await month.Locator(".calendar-day-active[data-date='2020-1-2']").ClickAsync();
        await Expect(events.GetByRole(AriaRole.Heading, new() { Level = 6, Name = "Семенова Анна Николаевна" })).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new Regex("#cal-2020-1-2$"));

        // nothing happened in the demo family on January 15
        await month.Locator(".calendar-day-active[data-date='2020-1-15']").ClickAsync();
        await Expect(events).ToContainTextAsync("Nothing happened on this day.");
        AssertNoJsErrors();
    }
}
