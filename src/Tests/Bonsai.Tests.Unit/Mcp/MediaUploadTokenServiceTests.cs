using Bonsai.Areas.Admin.ViewModels.Media;
using Bonsai.Areas.Mcp.Logic.Services;
using Bonsai.Code.Services.Config;

namespace Bonsai.Tests.Unit.Mcp;

/// <summary>
/// One-time media upload tokens.
/// </summary>
public class MediaUploadTokenServiceTests
{
    [Fact]
    public void Created_token_is_redeemed_once()
    {
        var svc = Create();
        var request = new MediaUploadRequestVM();

        var ticket = svc.Create("user-1", request);
        var redeemed = svc.TryRedeem(ticket.Token);

        Assert.NotNull(redeemed);
        Assert.Same(ticket, redeemed);
        Assert.Equal("user-1", redeemed.UserId);
        Assert.Same(request, redeemed.Request);

        Assert.Null(svc.TryRedeem(ticket.Token));
    }

    [Fact]
    public void Tokens_are_unique_and_url_safe()
    {
        var svc = Create();
        var tokens = Enumerable.Range(0, 100).Select(_ => svc.Create("u", new MediaUploadRequestVM()).Token).ToList();

        Assert.Equal(tokens.Count, tokens.Distinct().Count());
        Assert.All(tokens, t =>
        {
            Assert.Equal(43, t.Length); // 32 random bytes, base64url without padding
            Assert.Matches("^[A-Za-z0-9_-]+$", t);
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown-token")]
    public void Unknown_tokens_are_rejected(string token)
    {
        var svc = Create();
        svc.Create("u", new MediaUploadRequestVM());

        Assert.Null(svc.TryRedeem(token));
    }

    [Fact]
    public void Default_lifetime_is_used_without_configuration()
    {
        var svc = new MediaUploadTokenService(new StaticConfig());
        var before = DateTimeOffset.Now;

        var ticket = svc.Create("u", new MediaUploadRequestVM());

        Assert.InRange(ticket.ExpiresAt, before + McpConfig.DefaultUploadTokenLifetime, DateTimeOffset.Now + McpConfig.DefaultUploadTokenLifetime);
    }

    [Fact]
    public void Configured_lifetime_is_used()
    {
        var svc = Create(TimeSpan.FromMinutes(1));
        var before = DateTimeOffset.Now;

        var ticket = svc.Create("u", new MediaUploadRequestVM());

        Assert.InRange(ticket.ExpiresAt, before.AddMinutes(1), DateTimeOffset.Now.AddMinutes(1));
    }

    [Fact]
    public void Expired_token_is_rejected()
    {
        var svc = Create(TimeSpan.FromMilliseconds(-1));

        var ticket = svc.Create("u", new MediaUploadRequestVM());

        Assert.Null(svc.TryRedeem(ticket.Token));
    }

    [Fact]
    public async Task Token_expires_after_its_lifetime()
    {
        var svc = Create(TimeSpan.FromMilliseconds(50));
        var ticket = svc.Create("u", new MediaUploadRequestVM());

        await Task.Delay(150, TestContext.Current.CancellationToken);

        Assert.Null(svc.TryRedeem(ticket.Token));
    }

    [Fact]
    public void Tokens_of_different_users_are_independent()
    {
        var svc = Create();
        var a = svc.Create("a", new MediaUploadRequestVM());
        var b = svc.Create("b", new MediaUploadRequestVM());

        Assert.Equal("b", svc.TryRedeem(b.Token).UserId);
        Assert.Equal("a", svc.TryRedeem(a.Token).UserId);
    }

    [Fact]
    public void Concurrent_redemption_succeeds_exactly_once()
    {
        var svc = Create();
        var ticket = svc.Create("u", new MediaUploadRequestVM());

        var results = new MediaUploadTicket[16];
        Parallel.For(0, results.Length, i => results[i] = svc.TryRedeem(ticket.Token));

        Assert.Single(results, x => x != null);
    }

    private static MediaUploadTokenService Create(TimeSpan? lifetime = null)
    {
        return new MediaUploadTokenService(new StaticConfig
        {
            Mcp = new McpConfig { UploadTokenLifetime = lifetime }
        });
    }
}
