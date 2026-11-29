using System.Net;
using System.Text.RegularExpressions;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Integration.Http;

/// <summary>
/// One hosted Bonsai app (TestServer, demo family, demo admin) shared by the HTTP smoke tests.
/// Provides an anonymous client and a client logged in as the demo admin, plus the keys and ids
/// of the seeded entities used to build routes.
/// </summary>
public sealed partial class AppHostFixture : IAsyncLifetime
{
    public BonsaiAppFactory App { get; private set; }

    /// <summary>Client with the admin's auth cookie.</summary>
    public HttpClient Admin { get; private set; }

    /// <summary>Route placeholders ("{page}", "{pageId}", ...) and their values.</summary>
    public IReadOnlyDictionary<string, string> Values { get; private set; }

    public async ValueTask InitializeAsync()
    {
        App = new BonsaiAppFactory();
        await App.WaitForStartupAsync();

        Values = await LoadValuesAsync();
        Admin = CreateClient();
        await LoginAsync(Admin, BonsaiAppFactory.AdminEmail, BonsaiAppFactory.AdminPassword);
    }

    /// <summary>
    /// New client that keeps cookies and does not follow redirects.
    /// </summary>
    public HttpClient CreateClient()
    {
        return App.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
    }

    /// <summary>
    /// Replaces "{name}" placeholders with the values of the seeded entities.
    /// </summary>
    public string Resolve(string template)
    {
        return PlaceholderRegex().Replace(template, m => Values.TryGetValue(m.Groups[1].Value, out var v)
            ? Uri.EscapeDataString(v)
            : throw new ArgumentException($"Unknown placeholder '{m.Value}' in '{template}'."));
    }

    /// <summary>
    /// Logs in through the real login form (GET for cookies and antiforgery token, then POST).
    /// </summary>
    public static async Task LoginAsync(HttpClient client, string login, string password)
    {
        var form = await client.GetAsync("/auth/login");
        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        var html = await form.Content.ReadAsStringAsync();

        var fields = new Dictionary<string, string>
        {
            ["Login"] = login,
            ["Password"] = password,
            ["returnUrl"] = ""
        };

        // the login form does not use antiforgery today; send the token if a later version adds it
        var token = AntiforgeryRegex().Match(html);
        if (token.Success)
            fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value);

        var response = await client.PostAsync("/auth/login", new FormUrlEncodedContent(fields));
        Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"Login must redirect, got {(int) response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        Assert.DoesNotContain("/auth/", response.Headers.Location?.ToString() ?? "");
    }

    private async Task<Dictionary<string, string>> LoadValuesAsync()
    {
        using var scope = App.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var person = await db.Pages.Include(x => x.Relations).Where(x => x.Type == PageType.Person && x.MainPhotoId != null).FirstAsync();
        var eventPage = await db.Pages.FirstAsync(x => x.Type == PageType.Event);
        var photo = await db.Media.Where(x => x.Type == MediaType.Photo).OrderBy(x => x.Key).FirstAsync();
        var video = await db.Media.FirstAsync(x => x.Type == MediaType.Video);
        var relation = await db.Relations.FirstAsync(x => x.SourceId == person.Id && !x.IsComplementary);
        // the demo admin cannot be edited in demo mode (ValidateDemoModeRestrictions), so the user
        // editor routes use a separate account
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser
        {
            UserName = "editor@example.com",
            Email = "editor@example.com",
            EmailConfirmed = true,
            IsValidated = true,
            AuthType = AuthType.Password,
            FirstName = "Test",
            LastName = "Editor",
            MiddleName = ""
        };
        Assert.True((await userMgr.CreateAsync(user, "123456")).Succeeded);
        Assert.True((await userMgr.AddToRoleAsync(user, nameof(UserRole.Editor))).Succeeded);

        return new Dictionary<string, string>
        {
            ["page"] = person.Key,
            ["pageId"] = person.Id.ToString(),
            ["eventPage"] = eventPage.Key,
            ["photo"] = photo.Key,
            ["photoId"] = photo.Id.ToString(),
            ["video"] = video.Key,
            ["relationId"] = relation.Id.ToString(),
            ["userId"] = user.Id,
            ["title"] = person.Title.Split(' ')[0]
        };
    }

    public async ValueTask DisposeAsync()
    {
        Admin?.Dispose();
        if (App != null)
            await App.DisposeAsync();
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex PlaceholderRegex();

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryRegex();
}
