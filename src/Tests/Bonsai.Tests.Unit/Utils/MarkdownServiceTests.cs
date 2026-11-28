using Bonsai.Code.Services;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Localization;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Helpers;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Markdown stripping, page reference extraction and compilation of [[links]] and [[media:...]] tags.
/// </summary>
public class MarkdownServiceTests
{
    #region Strip

    [Theory]
    [InlineData("Hello **world**", "Hello world")]
    [InlineData("# Title\n\n_italic_ text", " Title\n\nitalic text")]
    [InlineData("See [[Иванов Петр Михайлович|Петр]] here", "See Петр here")]
    [InlineData("See [[Иванов Петр Михайлович]] here", "See Иванов Петр Михайлович here")]
    [InlineData("[[media:abc|size:large|Caption]]Text", "Text")]
    [InlineData("a | b = c", "a  b  c")]
    [InlineData("Plain text, nothing to do.", "Plain text, nothing to do.")]
    public void Strip_removes_markup_media_and_link_syntax(string markdown, string expected)
    {
        Assert.Equal(expected, MarkdownService.Strip(markdown));
    }

    #endregion

    #region GetPageReferences

    [Fact]
    public void GetPageReferences_returns_distinct_encoded_keys()
    {
        var refs = MarkdownService.GetPageReferences("[[Иванов Петр]] and [[Иванов Петр|Петя]], also [[Other_Page]] and [[Third, Page|x]]");

        Assert.Equal(["Иванов_Петр", "Other_Page", "Third,_Page"], refs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("No links at all")]
    [InlineData("[single brackets](http://example.com)")]
    [InlineData("[[]]")]
    public void GetPageReferences_without_links_is_empty(string markdown)
    {
        Assert.Empty(MarkdownService.GetPageReferences(markdown));
    }

    #endregion

    #region CompileAsync

    [Fact]
    public async Task Compile_returns_null_for_empty_input()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        Assert.Null(await ts.Get<MarkdownService>().CompileAsync(null));
        Assert.Null(await ts.Get<MarkdownService>().CompileAsync(""));
    }

    [Fact]
    public async Task Compile_links_existing_pages_by_any_casing()
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync("Dad: [[иванов петр михайлович|Папа]].");

        var url = "/Front/Page/Description?key=" + Uri.EscapeDataString("Иванов_Петр_Михайлович");
        Assert.Contains($"<a href=\"{url}\" class=\"link\">Папа</a>", html);
    }

    [Fact]
    public async Task Compile_marks_missing_pages()
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync("[[Nobody Here]]");

        Assert.Contains("<span class=\"link-missing\"", html);
        Assert.Contains(string.Format(Texts.MarkdownService_PageNotFound, "Nobody Here"), html);
        Assert.Contains(">Nobody Here</span>", html);
    }

    [Fact]
    public async Task Compile_renders_media_thumbnails_with_options()
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync($"[[media:{SeedPages.TaggedPhotoKey}|size:small|align:right|A caption]]");

        Assert.Contains("class=\"media-wrapper-inline small right\"", html);
        Assert.Contains($"data-media=\"{SeedPages.TaggedPhotoKey}\"", html);
        Assert.Contains($"<img src=\"/media/{SeedPages.TaggedPhotoKey}.sm.jpg\" />", html);
        Assert.Contains($"href=\"/Front/Media/ViewMedia?key={SeedPages.TaggedPhotoKey}\"", html);
        Assert.Contains("<p class='caption'>A caption</p>", html);
        Assert.DoesNotContain("[[", html);
    }

    [Fact]
    public async Task Compile_uses_default_media_size_and_alignment()
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync($"[[media:{SeedPages.TaggedPhotoKey}]]");

        Assert.Contains("class=\"media-wrapper-inline large left\"", html);
    }

    public static TheoryData<string, string> BadMediaOptions => new()
    {
        { "size:huge", Texts.MarkdownService_SizeUnknown },
        { "size:small|size:large", Texts.MarkdownService_SizeAmbiguous },
        { "align:center", Texts.MarkdownService_AlignmentUnknown },
        { "align:left|align:right", Texts.MarkdownService_AlignmentAmbiguous },
        { "one|two", Texts.MarkdownService_DescriptionAmbiguous },
    };

    [Theory]
    [MemberData(nameof(BadMediaOptions))]
    public async Task Compile_reports_bad_media_options(string options, string message)
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync($"[[media:{SeedPages.TaggedPhotoKey}|{options}]]");

        Assert.Contains("media-wrapper-inline right error", html);
        Assert.Contains(message, html);
    }

    [Fact]
    public async Task Compile_reports_missing_media()
    {
        await using var ts = await TestServices.CreateAsync();
        var key = PageHelper.GetMediaKey(Guid.NewGuid());

        var html = await ts.Get<MarkdownService>().CompileAsync($"[[media:{key}]]");

        Assert.Contains("error", html);
        Assert.Contains(string.Format(Texts.MarkdownService_MediaNotFound, $"<span class='break-word'>{key}</span>"), html);
    }

    [Fact(Skip = "BUG: MarkdownService.ProcessMediaAsync (MarkdownService.cs:98) converts every media key with PageHelper.GetMediaId, so a malformed key such as [[media:oops]] throws FormatException and breaks the whole page instead of showing 'media not found'")]
    public async Task Compile_reports_malformed_media_keys_as_missing()
    {
        await using var ts = await TestServices.CreateAsync();

        var html = await ts.Get<MarkdownService>().CompileAsync("Text [[media:oops]]");

        Assert.Contains(string.Format(Texts.MarkdownService_MediaNotFound, "<span class='break-word'>oops</span>"), html);
    }

    #endregion
}
