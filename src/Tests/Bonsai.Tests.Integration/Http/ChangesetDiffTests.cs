using System.Net;
using System.Text.RegularExpressions;
using Bonsai.Data;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Integration.Http;

/// <summary>
/// Changeset details page compares facts by words, not by letters (issue 314).
/// The facts are rendered by the actual Razor views, which encode every Cyrillic letter.
/// </summary>
[Collection(GlobalStateCollection.Name)]
[Trait("Category", "Integration")]
public class ChangesetDiffTests(AppHostFixture host) : IClassFixture<AppHostFixture>
{
    [Fact]
    public async Task Changed_words_of_a_fact_are_displayed_as_a_whole()
    {
        var ct = TestContext.Current.CancellationToken;
        const string title = "Диффов Иван";

        await PostAsync("/admin/pages/create", null, "7 апреля 1974");

        using var scope = host.App.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pageId = (await db.Pages.SingleAsync(x => x.Title == title, ct)).Id;

        await PostAsync("/admin/pages/update", pageId, "7 марта 1974");

        var changeId = await db.Changes.Where(x => x.EditedPageId == pageId)
                               .OrderByDescending(x => x.Date)
                               .Select(x => x.Id)
                               .FirstAsync(ct);

        var body = await host.Admin.GetStringAsync("/admin/changes/details?id=" + changeId, ct);

        var del = Assert.Single(Regex.Matches(body, "<del[^>]*>(.*?)</del>"));
        var ins = Assert.Single(Regex.Matches(body, "<ins[^>]*>(.*?)</ins>"));
        Assert.Equal("апреля", del.Groups[1].Value.Trim());
        Assert.Equal("марта", ins.Groups[1].Value.Trim());

        async Task PostAsync(string url, Guid? id, string birthPlace)
        {
            var form = new Dictionary<string, string>
            {
                ["Title"] = title,
                ["Type"] = "Person",
                ["Facts"] = $$"""{ "Birth.Place": { "Value": "{{birthPlace}}" } }"""
            };

            if (id != null)
                form["Id"] = id.ToString();

            var response = await host.Admin.PostAsync(url, new FormUrlEncodedContent(form), ct);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        }
    }
}
