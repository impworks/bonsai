using System.Text.RegularExpressions;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Page editor: create (with facts in the Vue editor and an alias), edit the description in EasyMDE, delete.
/// Every test works on its own uniquely named page.
/// </summary>
public class AdminPagesTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task Create_person_with_facts_and_alias()
    {
        var token = UniqueToken();
        var title = $"Тестов Создан {token}";
        var alias = $"Создан-псевдоним {token}";

        // the editor keeps a draft per user for new pages: use the editor account,
        // so that no other test can pick up or discard this draft
        var page = await NewPageAsync(Role.Editor);

        await page.GotoAsync("/admin/pages");
        await page.GetByRole(AriaRole.Button, new() { Name = "Create" }).ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Person", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Create page" })).ToBeVisibleAsync();

        await page.GetByLabel("Title", new() { Exact = true }).FillAsync(title);

        // facts: Vue components rendered from <script type="text/x-template"> templates
        await page.GetByRole(AriaRole.Tab, new() { Name = "Facts" }).ClickAsync();
        var facts = page.Locator("#editor-facts");

        var birthPlace = facts.Locator(".fact-wrapper").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Birth place" }) });
        await birthPlace.GetByTitle("Add fact").ClickAsync();
        await birthPlace.GetByRole(AriaRole.Textbox).FillAsync("Санкт-Петербург");

        var gender = facts.Locator(".fact-wrapper").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Gender" }) });
        await gender.GetByTitle("Add fact").ClickAsync();
        await gender.GetByRole(AriaRole.Combobox).SelectOptionAsync(new SelectOptionValue { Label = "Female" });

        var hair = facts.Locator(".fact-wrapper").Filter(new() { Has = page.GetByRole(AriaRole.Heading, new() { Name = "Hair color" }) });
        await hair.GetByTitle("Add fact").ClickAsync();
        await hair.GetByRole(AriaRole.Textbox).FillAsync("Рыжий");

        // aliases: another Vue list
        await page.GetByRole(AriaRole.Tab, new() { Name = "Aliases" }).ClickAsync();
        var aliases = page.Locator("#editor-aliases");
        var aliasCount = await aliases.GetByRole(AriaRole.Textbox).CountAsync();
        await aliases.GetByTitle("Add new alias").ClickAsync();
        var aliasBox = aliases.GetByRole(AriaRole.Textbox).Nth(aliasCount);
        await aliasBox.FillAsync(alias);
        await aliasBox.PressAsync("Tab"); // the alias list is synced on "change"

        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await ExpectToastAsync(page, "Page created.");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Page index" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = title })).ToBeVisibleAsync();

        // the front page shows the facts
        await page.GotoAsync(PageUrl(PageHelper.EncodeTitle(title)));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
        var sidebar = page.Locator(".sidebar").Filter(new() { Visible = true });
        await Expect(sidebar).ToContainTextAsync("Санкт-Петербург");
        await Expect(sidebar).ToContainTextAsync("Рыжий");

        // the alias is an exact title for the search, which then opens the page directly
        await page.GotoAsync("/s?query=" + Uri.EscapeDataString(alias));
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = title, Level = 1 })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Create_page_without_title_shows_validation_error()
    {
        var page = await NewPageAsync(Role.Admin);

        await page.GotoAsync("/admin/pages/create?type=Location");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await Expect(page.GetByText("Please enter the page title")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Create page" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Edit_description_in_markdown_editor()
    {
        var person = await CreatePersonAsync("Тестов Редактируемый", isMale: true, description: "Старое описание.");
        var page = await NewPageAsync();

        await page.GotoAsync($"/admin/pages/update?id={person.Id}");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Edit page" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Title", new() { Exact = true })).ToHaveValueAsync(person.Title);

        // EasyMDE (CodeMirror) replaces the textarea: type into the editor itself
        var editor = page.Locator(".EasyMDEContainer .CodeMirror");
        await Expect(editor).ToContainTextAsync("Старое описание.");
        await editor.ClickAsync();
        await page.Keyboard.PressAsync("ControlOrMeta+A");
        await page.Keyboard.InsertTextAsync("Новое **жирное** описание.");

        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await ExpectToastAsync(page, "Page updated.");

        await page.GotoAsync(PageUrl(person.Key));
        var text = page.Locator(".typography").First;
        await Expect(text).ToContainTextAsync("Новое жирное описание.");
        await Expect(text.Locator("strong")).ToHaveTextAsync("жирное");
        await Expect(text).Not.ToContainTextAsync("Старое");
    }

    [Fact]
    public async Task Delete_page()
    {
        var person = await CreatePersonAsync("Тестов Удаляемый", isMale: true);
        var page = await NewPageAsync();

        await page.GotoAsync("/admin/pages?SearchQuery=" + Uri.EscapeDataString(person.Title));
        var row = page.Locator("tr").Filter(new() { Has = page.GetByRole(AriaRole.Link, new() { Name = person.Title }) });
        await row.GetByTitle("Remove").ClickAsync();

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Remove page" })).ToBeVisibleAsync();
        await Expect(page.Locator("p").Filter(new() { HasText = "Are you sure" })).ToContainTextAsync(person.Title);
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();

        await ExpectToastAsync(page, "Page removed");
        await page.GotoAsync("/admin/pages?SearchQuery=" + Uri.EscapeDataString(person.Title));
        await Expect(page.GetByText("No pages have been found for your request.")).ToBeVisibleAsync();

        var response = await page.GotoAsync(PageUrl(person.Key));
        Assert.Equal(404, response!.Status);
    }
}
