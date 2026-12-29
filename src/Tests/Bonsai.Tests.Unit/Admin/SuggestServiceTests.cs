using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Pages;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Suggestions of fact values in the page editor.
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
    [InlineData(null, "Value")]
    [InlineData("Bio.Unknown", "Value")]
    [InlineData("Birth.Date", "Value")]
    [InlineData("Bio.Eyes", null)]
    [InlineData("Bio.Eyes", "Name")]
    [InlineData("Person.Language", "Proficiency")]
    public async Task Unsupported_facts_and_fields_are_not_suggested(string key, string field)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(birth: "1990.01.01", factsJson: """{ "Bio.Eyes": { "Value": "Blue" }, "Person.Language": { "Values": [ { "Name": "English", "Proficiency": "Native" } ] } }""");
        await data.SaveAsync();

        Assert.Empty(await SuggestAsync(ts, "", key, field: field));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task Most_used_values_are_suggested_for_empty_query(string query)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        // "Green" has the most usages only when both spellings are counted
        await AddEyesAsync(ts, "a", "b", "c", "d", "e", "Grey", "Grey", "Green", "Green", "green");

        Assert.Equal(["Green", "Grey", "a", "b", "c"], await SuggestAsync(ts, query));
    }

    [Theory]
    [InlineData("Person.Language", "Name", "English")]
    [InlineData("Person.Skill", "Name", "Chess")]
    [InlineData("Main.Name", "LastName", "Smith")]
    [InlineData("Main.Name", "FirstName", "Anna")]
    [InlineData("Main.Name", "MiddleName", "Maria")]
    public async Task Fields_of_list_facts_are_suggested(string key, string field, string expected)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(factsJson: """
            {
              "Person.Language": { "Values": [ { "Name": "English", "Proficiency": "Native" } ] },
              "Person.Skill": { "Values": [ { "Name": "Chess" } ] },
              "Main.Name": { "Values": [ { "LastName": "Smith", "FirstName": "Anna", "MiddleName": "Maria" } ] }
            }
            """);
        await data.SaveAsync();

        Assert.Equal([expected], await SuggestAsync(ts, "", key, field: field));
    }

    [Fact]
    public async Task Values_repeated_in_one_page_are_counted_once()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var data = new TestData(ts.Db);
        data.Person(factsJson: """{ "Main.Name": { "Values": [ { "FirstName": "Zoe" }, { "FirstName": "Zoe" }, { "FirstName": "Zoe" } ] } }""");
        for (var i = 0; i < 2; i++)
            data.Person(factsJson: """{ "Main.Name": { "Values": [ { "FirstName": "Zara" } ] } }""");
        await data.SaveAsync();

        Assert.Equal(["Zara", "Zoe"], await SuggestAsync(ts, "z", "Main.Name", field: "FirstName"));
    }

    private static async Task<List<Page>> AddEyesAsync(TestServices ts, params string[] values)
    {
        var data = new TestData(ts.Db);
        var pages = values.Select(x => data.Person(factsJson: $$"""{ "Bio.Eyes": { "Value": "{{x}}" } }""")).ToList();
        await data.SaveAsync();
        return pages;
    }

    private static Task<IReadOnlyList<string>> SuggestAsync(TestServices ts, string query, string key = "Bio.Eyes", Guid? pageId = null, string field = "Value")
    {
        return ts.Get<SuggestService>().SuggestFactValuesAsync(new FactSuggestQueryVM { Query = query, FactKey = key, Field = field, PageId = pageId });
    }
}
