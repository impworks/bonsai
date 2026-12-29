using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bonsai.Areas.Admin.Logic;
using Bonsai.Code.Services.Config;
using Bonsai.Data;
using Bonsai.Tests.Common;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Integration.Http;

/// <summary>
/// The OAuth 2.1 flow of the MCP server (OpenIddict) against the real app on TestServer:
/// dynamic client registration, authorization code with PKCE, token exchange, refresh
/// and a bearer-authenticated call of the MCP endpoint.
/// Runs in the global-state collection: the tests enable MCP in the dynamic config.
/// </summary>
[Collection(GlobalStateCollection.Name)]
[Trait("Category", "Integration")]
public class McpOAuthFlowTests(AppHostFixture host) : IClassFixture<AppHostFixture>, IAsyncLifetime
{
    private const string RedirectUri = "http://localhost:51234/callback";
    private const string Scopes = "openid profile email mcp offline_access";

    /// <summary>
    /// RFC 8707 resource indicator: MCP clients send it with every authorization and token request.
    /// </summary>
    private const string Resource = "https://localhost/mcp/server";

    /// <summary>
    /// JSON-RPC initialize request of an MCP client.
    /// </summary>
    private const string InitializeRequest = """
        {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"bonsai-tests","version":"1.0"}}}
        """;

    public async ValueTask InitializeAsync()
    {
        await SetMcpEnabledAsync(true);
    }

    public ValueTask DisposeAsync()
    {
        // the cache is process-wide: the next app host must load its own config
        GlobalState.ResetDynamicConfigCache();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Authorization_code_flow_issues_tokens_accepted_by_the_MCP_endpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = CreateHttpsClient();
        using var admin = CreateHttpsClient();
        await AppHostFixture.LoginAsync(admin, BonsaiAppFactory.AdminEmail, BonsaiAppFactory.AdminPassword);

        // discovery
        var metadata = await GetJsonAsync(anon, "/.well-known/oauth-authorization-server", ct);
        Assert.Equal("https://localhost/oauth/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://localhost/oauth/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://localhost/oauth/register", metadata.GetProperty("registration_endpoint").GetString());

        // dynamic client registration
        var (clientId, clientSecret) = await RegisterClientAsync(anon, ct);

        // authorization code with PKCE: the logged-in user is redirected back with a code
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Guid.NewGuid().ToString("N");
        var authorizeUrl = QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["scope"] = Scopes,
            ["state"] = state,
            ["resource"] = Resource,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256"
        });

        var authorize = await admin.GetAsync(authorizeUrl, ct);
        Assert.True(authorize.StatusCode == HttpStatusCode.Redirect, $"Authorize must redirect, got {(int) authorize.StatusCode}: {await authorize.Content.ReadAsStringAsync(ct)}");
        var callback = authorize.Headers.Location!;
        Assert.StartsWith(RedirectUri, callback.OriginalString);
        var callbackQuery = QueryHelpers.ParseQuery(callback.Query);
        Assert.False(callbackQuery.ContainsKey("error"), callback.Query);
        Assert.Equal(state, callbackQuery["state"].ToString());
        var code = callbackQuery["code"].ToString();
        Assert.NotEmpty(code);

        // token exchange
        var tokens = await PostTokenAsync(anon, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = verifier,
            ["resource"] = Resource,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        }, ct);
        var accessToken = tokens.GetProperty("access_token").GetString();
        var refreshToken = tokens.GetProperty("refresh_token").GetString();
        Assert.Equal("Bearer", tokens.GetProperty("token_type").GetString());
        Assert.NotEmpty(accessToken!);
        Assert.NotEmpty(refreshToken!);

        // the access token opens the MCP endpoint
        var body = await InitializeMcpAsync(anon, accessToken, ct);
        Assert.Contains("Bonsai Family Wiki", body);

        // refresh
        var refreshed = await PostTokenAsync(anon, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["resource"] = Resource,
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        }, ct);
        var refreshedAccessToken = refreshed.GetProperty("access_token").GetString();
        Assert.NotEmpty(refreshedAccessToken!);
        Assert.NotEmpty(refreshed.GetProperty("refresh_token").GetString()!);

        body = await InitializeMcpAsync(anon, refreshedAccessToken, ct);
        Assert.Contains("Bonsai Family Wiki", body);
    }

    [Fact]
    public async Task Anonymous_authorization_request_redirects_to_login()
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = CreateHttpsClient();
        var (clientId, _) = await RegisterClientAsync(anon, ct);

        var authorizeUrl = QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["scope"] = Scopes,
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData("verifier"u8)),
            ["code_challenge_method"] = "S256"
        });

        var response = await anon.GetAsync(authorizeUrl, ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/auth/login", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Token_request_with_a_wrong_code_verifier_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = CreateHttpsClient();
        using var admin = CreateHttpsClient();
        await AppHostFixture.LoginAsync(admin, BonsaiAppFactory.AdminEmail, BonsaiAppFactory.AdminPassword);
        var (clientId, clientSecret) = await RegisterClientAsync(anon, ct);

        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var authorizeUrl = QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = RedirectUri,
            ["scope"] = Scopes,
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256"
        });
        var authorize = await admin.GetAsync(authorizeUrl, ct);
        var code = QueryHelpers.ParseQuery(authorize.Headers.Location!.Query)["code"].ToString();
        Assert.NotEmpty(code);

        var response = await anon.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["code_verifier"] = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32)),
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret
        }), ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)).RootElement;
        Assert.Equal("invalid_grant", error.GetProperty("error").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-token")]
    public async Task MCP_endpoint_rejects_requests_without_a_valid_token(string token)
    {
        var ct = TestContext.Current.CancellationToken;
        using var anon = CreateHttpsClient();

        var response = await SendInitializeAsync(anon, token, ct);
        var body = await response.Content.ReadAsStringAsync(ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, x => x.Scheme == "Bearer");
        Assert.DoesNotContain("Bonsai Family Wiki", body);
    }

    /// <summary>
    /// New HTTPS client: OpenIddict rejects plain HTTP requests outside the Development environment.
    /// </summary>
    private HttpClient CreateHttpsClient()
    {
        return host.App.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
    }

    private static async Task<(string ClientId, string ClientSecret)> RegisterClientAsync(HttpClient client, CancellationToken ct)
    {
        var response = await client.PostAsJsonAsync("/oauth/register", new
        {
            client_name = "Bonsai tests",
            redirect_uris = new[] { RedirectUri },
            grant_types = new[] { "authorization_code", "refresh_token" },
            response_types = new[] { "code" },
            token_endpoint_auth_method = "client_secret_post"
        }, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"Client registration returned {(int) response.StatusCode}: {body}");

        var json = JsonDocument.Parse(body).RootElement;
        var clientId = json.GetProperty("client_id").GetString();
        var clientSecret = json.GetProperty("client_secret").GetString();
        Assert.NotEmpty(clientId!);
        Assert.NotEmpty(clientSecret!);
        return (clientId, clientSecret);
    }

    private static async Task<JsonElement> PostTokenAsync(HttpClient client, Dictionary<string, string> fields, CancellationToken ct)
    {
        var response = await client.PostAsync("/oauth/token", new FormUrlEncodedContent(fields), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Token request ({fields["grant_type"]}) returned {(int) response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string url, CancellationToken ct)
    {
        var response = await client.GetAsync(url, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} returned {(int) response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    private static async Task<string> InitializeMcpAsync(HttpClient client, string accessToken, CancellationToken ct)
    {
        var response = await SendInitializeAsync(client, accessToken, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"MCP initialize returned {(int) response.StatusCode}: {body}");
        return body;
    }

    private static Task<HttpResponseMessage> SendInitializeAsync(HttpClient client, string accessToken, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp/server")
        {
            Content = new StringContent(InitializeRequest, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (accessToken != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        return client.SendAsync(request, ct);
    }

    /// <summary>
    /// Switches the MCP server on or off in the dynamic config of the hosted app.
    /// </summary>
    private async Task SetMcpEnabledAsync(bool enabled)
    {
        using var scope = host.App.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<DynamicConfigManagerService>();

        var vm = await manager.RequestUpdateAsync();
        vm.McpEnabled = enabled;
        await manager.UpdateAsync(vm);
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();

        scope.ServiceProvider.GetRequiredService<BonsaiConfigService>().ResetCache();
    }
}
