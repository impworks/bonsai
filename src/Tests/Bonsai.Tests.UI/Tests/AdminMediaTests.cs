using System.Text.RegularExpressions;
using Bonsai.Tests.Common;
using Bonsai.Tests.UI.Infrastructure;

namespace Bonsai.Tests.UI.Tests;

/// <summary>
/// Media upload (jQuery File Upload), the media editor and removal.
/// Uploaded files go to the temporary web root of the test host, never to src/Bonsai/wwwroot/media.
/// </summary>
public class AdminMediaTests(UiAssemblyFixture fixture) : UiTestBase(fixture)
{
    [Fact]
    public async Task Upload_edit_and_remove_photo()
    {
        var ct = TestContext.Current.CancellationToken;
        var token = UniqueToken();
        var fileName = $"ui-photo-{token}.jpg";
        var newTitle = $"Фото после правки {token}";
        var page = await NewPageAsync();

        // upload: the file name becomes the title (without the extension, dashes become spaces)
        await page.GotoAsync("/admin/media/upload");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Media upload" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Use file name as title")).ToBeCheckedAsync();

        await page.Locator(".media-uploader input[type='file']").SetInputFilesAsync(new FilePayload
        {
            Name = fileName,
            MimeType = "image/jpeg",
            Buffer = await File.ReadAllBytesAsync(Path.Combine(TestPaths.SeedMediaSourcePath, "2.jpg"), ct)
        });

        var editLink = page.Locator(".media-uploader-items").GetByRole(AriaRole.Link, new() { Name = "Edit" });
        await Expect(editLink).ToBeVisibleAsync();
        await Expect(page.Locator(".media-uploader-items .error")).ToBeHiddenAsync();

        var editUrl = await editLink.GetAttributeAsync("href");
        var mediaId = Regex.Match(editUrl!, "id=([0-9a-f-]+)").Groups[1].Value;

        // the file is stored in the test host's web root
        Assert.NotEmpty(Directory.GetFiles(App.MediaPath, "*", SearchOption.AllDirectories));

        // edit: title and date
        await page.GotoAsync(editUrl);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Edit media" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Title")).ToHaveValueAsync($"ui photo {token}");
        await Expect(page.Locator(".media-editor-tags-wrapper img")).ToBeVisibleAsync();

        await page.GetByLabel("Title").FillAsync(newTitle);
        await page.GetByLabel("Date", new() { Exact = true }).FillAsync("2001.02.03");
        await page.GetByLabel("Date", new() { Exact = true }).PressAsync("Escape");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await ExpectToastAsync(page, "Media updated.");
        await page.GotoAsync("/admin/media?SearchQuery=" + Uri.EscapeDataString(newTitle));
        var row = page.Locator("tr").Filter(new() { HasText = newTitle });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row).ToContainTextAsync("February 3, 2001");

        // remove
        await page.GotoAsync($"/admin/media/remove?id={mediaId}");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Remove media" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove", Exact = true }).ClickAsync();

        await ExpectToastAsync(page, "Media removed.");
        await page.GotoAsync("/admin/media?SearchQuery=" + Uri.EscapeDataString(newTitle));
        await Expect(page.Locator("tr").Filter(new() { HasText = newTitle })).ToHaveCountAsync(0);
    }
}
