using System.Security.Claims;
using Bonsai.Areas.Mcp.Logic.Services;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Unit.Mcp;

/// <summary>
/// Role checks of MCP tools. RequireRoleAsync reads McpEnabled from the dynamic config,
/// so the class runs in the non-parallel dynamic config collection.
/// </summary>
[Collection(DynamicConfigCollection.Name)]
public class McpToolAuthorizationServiceTests : DynamicConfigTestBase
{
    [Theory]
    [InlineData(UserRole.Admin, UserRole.Admin, true)]
    [InlineData(UserRole.Admin, UserRole.Editor, true)]
    [InlineData(UserRole.Editor, UserRole.Editor, true)]
    [InlineData(UserRole.Editor, UserRole.User, true)]
    [InlineData(UserRole.Editor, UserRole.Admin, false)]
    [InlineData(UserRole.User, UserRole.Editor, false)]
    [InlineData(UserRole.Unvalidated, UserRole.User, false)]
    [InlineData(UserRole.Unvalidated, UserRole.Unvalidated, true)]
    public async Task HasRole_compares_against_the_role_hierarchy(UserRole actual, UserRole required, bool expected)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        ts.WithCurrentUser(await ts.CreateUserAsync(actual));

        var svc = ts.Get<McpToolAuthorizationService>();

        Assert.Equal(expected, await svc.HasRoleAsync(required));
        Assert.Equal(actual, await svc.GetCurrentRoleAsync());
    }

    [Fact]
    public async Task RequireRole_fails_while_MCP_is_disabled()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        ts.WithCurrentUser(await ts.CreateUserAsync(UserRole.Admin));

        await Assert.ThrowsAsync<InvalidOperationException>(() => ts.Get<McpToolAuthorizationService>().RequireRoleAsync(UserRole.User));
    }

    [Fact]
    public async Task RequireRole_passes_or_throws_unauthorized_when_enabled()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await UpdateAsync(ts, vm => vm.McpEnabled = true);
        ts.WithCurrentUser(await ts.CreateUserAsync(UserRole.Editor));

        using (var scope = ts.CreateScope())
            await scope.ServiceProvider.GetRequiredService<McpToolAuthorizationService>().RequireRoleAsync(UserRole.Editor);

        using (var scope = ts.CreateScope())
        {
            var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scope.ServiceProvider.GetRequiredService<McpToolAuthorizationService>().RequireRoleAsync(UserRole.Admin));
            Assert.Contains("Admin", ex.Message);
            Assert.Contains("Current role: Editor", ex.Message);
        }
    }

    [Fact]
    public async Task Anonymous_user_is_unvalidated()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        ts.WithCurrentUser(null);

        var svc = ts.Get<McpToolAuthorizationService>();

        Assert.Equal(UserRole.Unvalidated, await svc.GetCurrentRoleAsync());
        Assert.Null(svc.GetCurrentUserId());
    }

    [Fact]
    public async Task Role_claim_from_OAuth_token_is_trusted()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        ts.WithCurrentUser(new ClaimsPrincipal(new ClaimsIdentity([new Claim("bonsai_role", "Editor"), new Claim("sub", "some-user")], "Bearer")));

        var svc = ts.Get<McpToolAuthorizationService>();

        Assert.Equal(UserRole.Editor, await svc.GetCurrentRoleAsync());
        Assert.Equal("some-user", svc.GetCurrentUserId());
    }

    [Fact]
    public async Task Subject_claim_is_resolved_to_the_user()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var principal = await ts.CreateUserAsync(UserRole.Admin);
        var userId = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        ts.WithCurrentUser(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId)], "Bearer")));

        var svc = ts.Get<McpToolAuthorizationService>();

        Assert.Equal(UserRole.Admin, await svc.GetCurrentRoleAsync());
        Assert.Equal(userId, svc.GetCurrentUserId());
    }
}
