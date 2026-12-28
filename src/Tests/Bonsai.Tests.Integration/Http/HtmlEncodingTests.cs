using System.Net;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;

namespace Bonsai.Tests.Integration.Http;

/// <summary>
/// User input (page titles and texts, user names) with HTML markup is displayed as text on every page
/// that shows it (issue 362: an editor could run scripts in the browser of an administrator).
/// The page and the user are created once in <see cref="InitializeAsync"/>; the tests only read.
/// </summary>
[Collection(GlobalStateCollection.Name)]
[Trait("Category", "Integration")]
public class HtmlEncodingTests(AppHostFixture host) : IClassFixture<AppHostFixture>, IAsyncLifetime
{
    private const string Markup = "<img src=x onerror=alert(362)>";
    private const string EncodedMarkup = "&lt;img src=x onerror=alert(362)&gt;";
    private const string Title = "Zzprobe " + Markup;
    private const string Description = "Zzdescr " + Markup + " <script>alert(362)</script> [click](javascript:alert(362)) [[Nobody|" + Markup + "]]";

    private Guid _pageId;
    private string _pageKey;
    private Guid _changeId;
    private Guid _relationId;
    private string _userId;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;

        // the page is created through the real editor form by a user with the Editor role
        using var editor = host.CreateClient();
        await AppHostFixture.LoginAsync(editor, "editor@example.com", "123456");

        using (var scope = host.App.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Pages.AnyAsync(x => x.Title == Title, ct))
            {
                var response = await editor.PostAsync("/admin/pages/create", new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["Title"] = Title,
                    ["Type"] = "Person",
                    ["Description"] = Description
                }), ct);
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            }
        }

        using (var scope = host.App.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var page = await db.Pages.SingleAsync(x => x.Title == Title, ct);
            _pageId = page.Id;
            _pageKey = page.Key;
            _changeId = (await db.Changes.SingleAsync(x => x.EditedPageId == page.Id, ct)).Id;

            var relation = await db.Relations.FirstOrDefaultAsync(x => x.DestinationId == page.Id && !x.IsComplementary, ct);
            if (relation == null)
            {
                relation = new Relation
                {
                    Id = Guid.NewGuid(),
                    SourceId = Guid.Parse(host.Values["pageId"]),
                    DestinationId = page.Id,
                    Type = RelationType.Friend
                };
                db.Relations.Add(relation);
                await db.SaveChangesAsync(ct);
            }
            _relationId = relation.Id;

            var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await userMgr.FindByEmailAsync("markup@example.com");
            if (user == null)
            {
                user = new AppUser
                {
                    UserName = "markup@example.com",
                    Email = "markup@example.com",
                    EmailConfirmed = true,
                    IsValidated = true,
                    AuthType = AuthType.Password,
                    FirstName = "Zzuser",
                    LastName = Markup,
                    MiddleName = ""
                };
                Assert.True((await userMgr.CreateAsync(user, "123456")).Succeeded);
                Assert.True((await userMgr.AddToRoleAsync(user, nameof(UserRole.User))).Succeeded);
            }
            _userId = user.Id;
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("/admin/home")]
    [InlineData("/admin/home/events")]
    [InlineData("/admin/pages?SearchQuery=Zzprobe")]
    [InlineData("/admin/pages/remove?id={pageId}")]
    [InlineData("/admin/relations?SearchQuery=Zzprobe")]
    [InlineData("/admin/relations/remove?id={relationId}")]
    [InlineData("/admin/changes")]
    [InlineData("/admin/changes/details?id={changeId}")]
    [InlineData("/admin/users")]
    [InlineData("/admin/users/remove?id={userId}")]
    [InlineData("/s/results?query=Zzprobe")]
    [InlineData("/s/results?query=Zzdescr")]
    [InlineData("/p/{pageKey}")]
    public async Task Page_displays_markup_in_user_input_as_text(string route)
    {
        var body = await GetAsync(route);

        Assert.DoesNotContain("<img src=x", body);
        Assert.DoesNotContain("<script>alert(362)", body);
        Assert.DoesNotContain("href=\"javascript:", body);
        Assert.Contains(EncodedMarkup, body);
    }

    [Fact]
    public async Task Search_suggestions_encode_the_highlighted_title()
    {
        var body = await GetAsync("/util/suggest/Zzprobe");

        var item = JArray.Parse(body).Single(x => x["title"]!.Value<string>() == Title);
        Assert.Equal("<b>Zzprobe</b> " + EncodedMarkup, item["highlightedTitle"]!.Value<string>());
    }

    [Fact]
    public async Task Ordinary_titles_and_links_are_not_affected()
    {
        using var scope = host.App.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var page = await db.Pages.FirstAsync(x => x.Key == host.Values["page"], TestContext.Current.CancellationToken);

        var body = await GetAsync("/admin/pages/remove?id=" + page.Id);

        // Razor writes non-ASCII letters as entities: compare the decoded text
        Assert.Contains("<b>" + page.Title + "</b>", WebUtility.HtmlDecode(body));

        var events = await GetAsync("/admin/home/events");
        Assert.Contains($"<a href=\"/p/{_pageKey}\">", events);
    }

    private async Task<string> GetAsync(string route)
    {
        var url = route.Replace("{pageId}", _pageId.ToString())
                       .Replace("{pageKey}", Uri.EscapeDataString(_pageKey))
                       .Replace("{changeId}", _changeId.ToString())
                       .Replace("{relationId}", _relationId.ToString())
                       .Replace("{userId}", _userId);

        var response = await host.Admin.GetAsync(url, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int) response.StatusCode}\n{(body.Length > 2000 ? body[..2000] : body)}");
        return body;
    }
}
