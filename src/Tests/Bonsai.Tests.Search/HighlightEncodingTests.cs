using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bonsai.Code.Services.Search;
using Bonsai.Data.Models;
using Xunit;

namespace Bonsai.Tests.Search;

/// <summary>
/// Highlighted titles and descriptions are written to pages as HTML: the text in them must be encoded
/// and the only tags must be the highlighter's own.
/// Uses a private index, so the shared search fixture is not affected.
/// </summary>
public class HighlightEncodingTests
{
    private const string Markup = "<img src=x onerror=alert(1)>";
    private const string EncodedMarkup = "&lt;img src=x onerror=alert(1)&gt;";

    [Fact]
    public async Task Search_encodes_markup_in_highlighted_title()
    {
        await using var search = await CreateIndexAsync();

        var result = Assert.Single(await search.SearchAsync("Zzprobe"));

        Assert.Equal("Zzprobe " + Markup, result.Title);
        Assert.Equal("<b>Zzprobe</b> " + EncodedMarkup, result.HighlightedTitle);
    }

    [Fact]
    public async Task Search_encodes_markup_in_highlighted_description()
    {
        await using var search = await CreateIndexAsync();

        var result = Assert.Single(await search.SearchAsync("Zzdescr"));

        Assert.Contains("<b>Zzdescr</b>", result.HighlightedDescription);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", result.HighlightedDescription);
        Assert.DoesNotContain("<script", result.HighlightedDescription);
    }

    [Fact]
    public async Task Search_encodes_title_without_matches()
    {
        await using var search = await CreateIndexAsync();

        // the query is found in the description only: the title is returned as is, without highlighting
        var result = Assert.Single(await search.SearchAsync("Zzdescr"));

        Assert.Equal("Zzprobe " + EncodedMarkup, result.HighlightedTitle);
    }

    [Fact]
    public async Task Suggest_encodes_markup_in_highlighted_title()
    {
        await using var search = await CreateIndexAsync();

        var result = Assert.Single(await search.SuggestAsync("Zzprobe"));

        Assert.Equal("<b>Zzprobe</b> " + EncodedMarkup, result.HighlightedTitle);
    }

    [Fact]
    public async Task Search_keeps_ordinary_text_and_ellipsis()
    {
        await using var search = new LuceneNetService();
        var filler = string.Join(" ", Enumerable.Repeat("слово", 100));
        await search.AddPageAsync(CreatePage("Петров Олег & Co", $"Начало. {filler} середина Zzdescr текста {filler} конец."));

        var result = Assert.Single(await search.SearchAsync("Петров"));
        Assert.Equal("<b>Петров</b> Олег &amp; Co", result.HighlightedTitle);

        var byText = Assert.Single(await search.SearchAsync("Zzdescr"));
        Assert.StartsWith("...", byText.HighlightedDescription);
        Assert.EndsWith("...", byText.HighlightedDescription);
        Assert.Contains("<b>Zzdescr</b>", byText.HighlightedDescription);
    }

    [Fact]
    public async Task Search_does_not_add_ellipsis_to_a_whole_description_with_encoded_characters()
    {
        await using var search = new LuceneNetService();
        await search.AddPageAsync(CreatePage("Some page", "Tom & Jerry, Zzdescr \"quoted\" end"));

        var result = Assert.Single(await search.SearchAsync("Zzdescr"));

        Assert.Equal("Tom &amp; Jerry, <b>Zzdescr</b> &quot;quoted&quot; end", result.HighlightedDescription);
    }

    private static async Task<LuceneNetService> CreateIndexAsync()
    {
        var search = new LuceneNetService();
        await search.AddPageAsync(CreatePage("Zzprobe " + Markup, "Zzdescr <script>alert(1)</script> text"));
        return search;
    }

    private static Page CreatePage(string title, string description)
    {
        return new Page
        {
            Id = Guid.NewGuid(),
            Key = "Zzprobe",
            Title = title,
            Description = description,
            Type = PageType.Other,
            Aliases = new List<PageAlias>()
        };
    }
}
