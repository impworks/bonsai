using System.Net;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Integration.Http;

/// <summary>
/// Every front and admin GET page of the real app (TestServer) renders for the demo admin.
/// Runs in the global-state collection: the app and other tests share the dynamic config cache.
/// </summary>
[Collection(GlobalStateCollection.Name)]
[Trait("Category", "Integration")]
public class HttpSmokeTests(AppHostFixture host) : IClassFixture<AppHostFixture>
{
    public static TheoryData<string> FrontRoutes =>
    [
        "/",
        "/p/{page}",
        "/p/{page}/media",
        "/p/{page}/tree",
        "/p/{page}/refs",
        "/p/{eventPage}",
        "/tree/{page}",
        "/tree/{page}?kind=CloseFamily",
        "/tree/{page}?kind=Ancestors",
        "/tree/{page}?kind=Descendants",
        "/m/{photo}",
        "/m/{video}",
        "/s?query=xyznothingfound",
        "/s/results?query={title}",
        "/util/suggest/{title}",
        "/util/cal/grid?year=2015&month=9",
        "/util/cal/list?year=2015&month=9",
        "/util/cal/list?year=2015&month=9&day=1",
    ];

    public static TheoryData<string> TreeDataRoutes =>
    [
        "/util/tree/{page}",
        "/util/tree/{page}?kind=CloseFamily",
        "/util/tree/{page}?kind=Ancestors",
        "/util/tree/{page}?kind=Descendants",
    ];

    public static TheoryData<string> AdminRoutes =>
    [
        "/admin/home",
        "/admin/home/events",
        "/admin/pages",
        "/admin/pages?SearchQuery={title}",
        "/admin/pages/create",
        "/admin/pages/create?type=Event",
        "/admin/pages/update?id={pageId}",
        "/admin/pages/remove?id={pageId}",
        "/admin/relations",
        "/admin/relations/create",
        "/admin/relations/update?id={relationId}",
        "/admin/relations/remove?id={relationId}",
        "/admin/relations/editorProps?relType=Spouse",
        "/admin/media",
        "/admin/media/upload",
        "/admin/media/update?id={photoId}",
        "/admin/media/remove?id={photoId}",
        "/admin/media/thumbs?ids={photoId}",
        "/admin/users",
        "/admin/users/create",
        "/admin/users/update?id={userId}",
        "/admin/users/reset-password?id={userId}",
        "/admin/changes",
        "/admin/config",
        "/admin/help/markdown",
        "/admin/help/guidelines",
        "/admin/suggest/pages?query={title}",
        "/admin/suggest/facts?query=a&factKey=Bio.Eyes&field=Value&pageId={pageId}",
        "/admin/pick/pages?query={title}",
        "/admin/pick/media",
    ];

    [Theory]
    [MemberData(nameof(FrontRoutes))]
    public Task Front_page_renders_for_admin(string route) => AssertRendersAsync(route);

    [Theory]
    [MemberData(nameof(AdminRoutes))]
    public Task Admin_page_renders_for_admin(string route) => AssertRendersAsync(route);

    [Theory]
    [MemberData(nameof(TreeDataRoutes))]
    [Trait("Requires", "graphviz")]
    public async Task Tree_data_is_available_after_startup_layout(string route)
    {
        // the layouts are produced by the TreeLayoutJob that runs at startup
        Common.ExternalTools.Require(Common.ExternalTools.Dot);

        var body = await AssertRendersAsync(route);
        var json = Newtonsoft.Json.Linq.JObject.Parse(body);
        Assert.IsType<Newtonsoft.Json.Linq.JObject>(json["content"] ?? json["Content"]);
    }

    [Fact]
    public async Task Exact_search_redirects_to_the_page()
    {
        using var scope = host.App.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Bonsai.Data.AppDbContext>();
        var page = db.Pages.First(x => x.Key == host.Values["page"]);

        var response = await host.Admin.GetAsync("/s?query=" + Uri.EscapeDataString(page.Title), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/p/" + page.Key, Uri.UnescapeDataString(response.Headers.Location!.OriginalString));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/p/{page}")]
    [InlineData("/admin/home")]
    [InlineData("/admin/pages")]
    public async Task Anonymous_request_redirects_to_login(string route)
    {
        using var client = host.CreateClient();

        var response = await client.GetAsync(host.Resolve(route), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/auth/login", response.Headers.Location!.IsAbsoluteUri ? response.Headers.Location.PathAndQuery : response.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Login_with_wrong_password_shows_the_form_again()
    {
        using var client = host.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        await client.GetAsync("/auth/login", ct);

        var response = await client.PostAsync("/auth/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Login"] = Common.BonsaiAppFactory.AdminEmail,
            ["Password"] = "definitely-wrong"
        }), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/", ct)).StatusCode);
    }

    [Fact]
    public async Task Unknown_page_returns_not_found()
    {
        var response = await host.Admin.GetAsync("/p/no-such-page-" + Guid.NewGuid().ToString("N"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<string> AssertRendersAsync(string template)
    {
        var url = host.Resolve(template);
        var response = await host.Admin.GetAsync(url, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"GET {url} returned {(int) response.StatusCode} {response.StatusCode}" +
            (response.Headers.Location != null ? " -> " + response.Headers.Location : "") +
            "\n" + Truncate(body));

        Assert.DoesNotContain("An unhandled exception occurred", body);
        Assert.DoesNotContain("Exception:", body);
        return body;
    }

    private static string Truncate(string s) => s.Length > 2000 ? s[..2000] + "..." : s;
}
