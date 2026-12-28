using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Pages;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Suggestions of string fact values in the page editor.
/// </summary>
public class SuggestServiceTests
{
    [Fact]
    public async Task Facts_are_matched_by_case_insensitive_prefix()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await AddEyesAsync(ts, "Голубой", "Голубовато-серый", "Серо-голубой", "Карий");

        Assert.Equal(["Голубовато-серый", "Голубой"], await SuggestAsync(ts, "гОЛ"));
    }

    [Fact]
    public async Task Facts_are_distinct_ordered_by_frequency_and_limited()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await AddEyesAsync(ts, "a1", "a2", "a3", "a4", "a5", "a6", "A6", "a6 ");

        Assert.Equal(["a6", "a1", "a2", "a3", "a4"], await SuggestAsync(ts, "a"));
    }

    [Fact]
    public async Task Facts_of_removed_and_current_pages_are_skipped()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var pages = await AddEyesAsync(ts, "Green", "Grey", "Greenish");
        pages[0].IsDeleted = true;
        await ts.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Greenish"], await SuggestAsync(ts, "gr", pageId: pages[1].Id));
    }

    [Fact]
    public async Task Facts_with_other_keys_are_skipped()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(factsJson: """{ "Bio.Hair": { "Value": "Brown" }, "Bio.Eyes": { "Value": "Blue" } }""");
        await data.SaveAsync();

        Assert.Equal(["Blue"], await SuggestAsync(ts, "b"));
    }

    [Fact]
    public async Task Facts_with_multiple_values_are_supported()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(factsJson: """{ "Person.Profession": { "Values": [ { "Value": "Doctor" }, { "Value": "Driver" }, { "Value": "Cook" }, {} ] } }""");
        await data.SaveAsync();

        Assert.Equal(["Doctor", "Driver"], await SuggestAsync(ts, "d", "Person.Profession"));
    }

    [Theory]
    [InlineData("", "Bio.Eyes")]
    [InlineData(null, "Bio.Eyes")]
    [InlineData("b", null)]
    [InlineData("b", "Bio.Unknown")]
    [InlineData("1", "Birth.Date")]
    public async Task Facts_are_empty_for_blank_query_or_unsupported_fact(string query, string key)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(birth: "1990.01.01", factsJson: """{ "Bio.Eyes": { "Value": "Blue" } }""");
        await data.SaveAsync();

        Assert.Empty(await SuggestAsync(ts, query, key));
    }

    private static async Task<List<Page>> AddEyesAsync(TestServices ts, params string[] values)
    {
        var data = new TestData(ts.Db);
        var pages = values.Select(x => data.Person(factsJson: $$"""{ "Bio.Eyes": { "Value": "{{x}}" } }""")).ToList();
        await data.SaveAsync();
        return pages;
    }

    private static Task<IReadOnlyList<string>> SuggestAsync(TestServices ts, string query, string key = "Bio.Eyes", Guid? pageId = null)
    {
        return ts.Get<SuggestService>().SuggestFactValuesAsync(new FactSuggestQueryVM { Query = query, FactKey = key, PageId = pageId });
    }
}
