using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.DynamicConfig;
using Bonsai.Code.Services.Config;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Reading and updating the dynamic configuration. BonsaiConfigService caches the config in a static
/// field shared by the whole process, so these tests run in the non-parallel <see cref="DynamicConfigCollection"/>.
/// </summary>
[Collection(DynamicConfigCollection.Name)]
public class DynamicConfigTests : DynamicConfigTestBase
{
    [Fact]
    public async Task Fresh_database_has_the_default_config()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        var cfg = ts.Get<BonsaiConfigService>().GetDynamicConfig();

        Assert.Equal("Bonsai", cfg.Title);
        Assert.False(cfg.AllowGuests);
        Assert.True(cfg.AllowRegistration);
        Assert.False(cfg.McpEnabled);
    }

    [Fact]
    public async Task Fresh_database_enables_at_least_the_full_tree()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);

        var cfg = ts.Get<BonsaiConfigService>().GetDynamicConfig();

        Assert.True(cfg.TreeKinds.HasFlag(TreeKind.FullTree));
    }

    [Fact]
    public async Task RequestUpdate_maps_the_tree_kind_flags_to_a_list()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await UpdateAsync(ts, vm => vm.TreeKinds = [TreeKind.FullTree, TreeKind.Ancestors]);

        var vm = await ts.Get<DynamicConfigManagerService>().RequestUpdateAsync();

        Assert.Equal([TreeKind.FullTree, TreeKind.Ancestors], vm.TreeKinds);
    }

    [Fact]
    public async Task Update_is_persisted_and_visible_after_cache_reset()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var cfgService = ts.Get<BonsaiConfigService>();
        Assert.Equal("Bonsai", cfgService.GetDynamicConfig().Title); // fills the cache

        var svc = ts.Get<DynamicConfigManagerService>();
        var vm = await svc.RequestUpdateAsync();
        vm.Title = "Семейное дерево";
        vm.AllowGuests = true;
        vm.McpEnabled = true;
        vm.TreeKinds = [TreeKind.CloseFamily, TreeKind.Descendants];
        vm.TreeDirection = TreeDirection.BottomToTop;
        vm.TreeViewMode = TreeViewMode.Compact;
        await svc.UpdateAsync(vm);
        await ts.Db.SaveChangesAsync(ct);

        // the cached instance is served until the cache is reset (the controller does that)
        Assert.Equal("Bonsai", cfgService.GetDynamicConfig().Title);

        cfgService.ResetCache();
        var cfg = cfgService.GetDynamicConfig();

        Assert.Equal("Семейное дерево", cfg.Title);
        Assert.True(cfg.AllowGuests);
        Assert.True(cfg.McpEnabled);
        Assert.Equal(TreeKind.CloseFamily | TreeKind.Descendants, cfg.TreeKinds);
        Assert.Equal(TreeDirection.BottomToTop, cfg.TreeDirection);
        Assert.Equal(TreeViewMode.Compact, cfg.TreeViewMode);
    }

    [Fact]
    public async Task Empty_tree_kind_list_disables_all_trees()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        await UpdateAsync(ts, vm => vm.TreeKinds = null);

        Assert.Equal((TreeKind) 0, ts.Get<BonsaiConfigService>().GetDynamicConfig().TreeKinds);
    }

    [Fact]
    public async Task Page_tree_uses_the_first_enabled_kind()
    {
        await using var ts = await TestServices.CreateAsync();
        await UpdateAsync(ts, vm => vm.TreeKinds = [TreeKind.Descendants, TreeKind.CloseFamily]);

        var tree = await ts.Get<Bonsai.Areas.Front.Logic.PagePresenterService>().GetPageTreeAsync("Иванов_Иван_Петрович");

        Assert.Equal([TreeKind.CloseFamily, TreeKind.Descendants], tree.SupportedKinds);
        Assert.Equal(TreeKind.CloseFamily, tree.TreeKind);
    }

    [Fact]
    public async Task Page_tree_falls_back_to_an_enabled_kind_when_the_requested_one_is_disabled()
    {
        await using var ts = await TestServices.CreateAsync();
        await UpdateAsync(ts, vm => vm.TreeKinds = [TreeKind.Ancestors]);

        var tree = await ts.Get<Bonsai.Areas.Front.Logic.PagePresenterService>().GetPageTreeAsync("Иванов_Иван_Петрович", TreeKind.FullTree);

        Assert.Equal([TreeKind.Ancestors], tree.SupportedKinds);
        Assert.Equal(TreeKind.Ancestors, tree.TreeKind);
    }

    [Fact]
    public async Task Page_tree_is_not_found_when_all_kinds_are_disabled()
    {
        await using var ts = await TestServices.CreateAsync();
        await UpdateAsync(ts, vm => vm.TreeKinds = null);
        var svc = ts.Get<Bonsai.Areas.Front.Logic.PagePresenterService>();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageTreeAsync("Иванов_Иван_Петрович"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageTreeAsync("Иванов_Иван_Петрович", TreeKind.FullTree));
    }
}

/// <summary>
/// Test collection for everything that changes the process-wide dynamic config cache.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DynamicConfigCollection
{
    public const string Name = "Dynamic config (non-parallel)";
}

/// <summary>
/// Resets the static dynamic config cache before and after every test of the collection.
/// </summary>
public abstract class DynamicConfigTestBase : IDisposable
{
    protected DynamicConfigTestBase()
    {
        GlobalState.ResetDynamicConfigCache();
    }

    public void Dispose()
    {
        GlobalState.ResetDynamicConfigCache();
    }

    /// <summary>
    /// Changes the dynamic config like the admin controller does: update, save, reset the cache.
    /// </summary>
    protected static async Task UpdateAsync(TestServices ts, Action<UpdateDynamicConfigVM> change)
    {
        var svc = ts.Get<DynamicConfigManagerService>();
        var vm = await svc.RequestUpdateAsync();
        change(vm);
        await svc.UpdateAsync(vm);
        await ts.Db.SaveChangesAsync();
        GlobalState.ResetDynamicConfigCache();
    }
}
