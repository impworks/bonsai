using Bonsai.Areas.Front.Logic;
using Bonsai.Code.Utils;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Helpers;

namespace Bonsai.Tests.Unit.Front;

/// <summary>
/// Page lookup by key/alias, description rendering, info block and references.
/// </summary>
public class PagePresenterServiceTests
{
    private const string RootKey = "Иванов_Иван_Петрович";

    [Fact]
    public async Task Description_is_rendered_with_links_and_media()
    {
        await using var ts = await TestServices.CreateAsync();

        var vm = await ts.Get<PagePresenterService>().GetPageDescriptionAsync(RootKey);

        Assert.Equal(SeedPages.Root, vm.Title);
        Assert.Equal(RootKey, vm.Key);
        Assert.Equal(PageType.Person, vm.Type);

        var fatherUrl = "/Front/Page/Description?key=" + Uri.EscapeDataString("Иванов_Петр_Михайлович");
        Assert.Contains($"<a href=\"{fatherUrl}\" class=\"link\">Петр Михайлович Иванов</a>", vm.Description);
        Assert.Contains($"data-media=\"{SeedPages.TaggedPhotoKey}\"", vm.Description);
        Assert.Contains("media-wrapper-inline medium left", vm.Description);
        Assert.Contains("<h2", vm.Description);
    }

    [Fact]
    public async Task Lookup_by_a_differently_cased_key_requires_a_redirect()
    {
        await using var ts = await TestServices.CreateAsync();

        var ex = await Assert.ThrowsAsync<RedirectRequiredException>(() => ts.Get<PagePresenterService>().GetPageDescriptionAsync(RootKey.ToLowerInvariant()));

        Assert.Equal(RootKey, ex.Key);
    }

    [Fact]
    public async Task Unknown_or_deleted_pages_are_not_found()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var svc = ts.Get<PagePresenterService>();

        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageDescriptionAsync("No_such_page"));

        var cat = await ts.Db.Pages.FindAsync([await SeedPages.IdAsync(ts.Db, SeedPages.Cat)], ct);
        cat.IsDeleted = true;
        await ts.Db.SaveChangesAsync(ct);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageDescriptionAsync(cat.Key));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageInfoBlockAsync(cat.Key));
    }

    [Fact]
    public async Task Info_block_contains_visible_facts_and_relations()
    {
        await using var ts = await TestServices.CreateAsync();

        var vm = await ts.Get<PagePresenterService>().GetPageInfoBlockAsync(RootKey);

        Assert.NotNull(vm.Photo);
        Assert.NotEmpty(vm.Facts);
        var factKeys = vm.Facts.SelectMany(g => g.Facts.Select(f => g.Definition.Id + "." + f.Definition.Id)).ToList();
        Assert.Contains("Birth.Date", factKeys);
        Assert.Contains("Bio.Blood", factKeys);
        Assert.DoesNotContain("Main.Name", factKeys); // a single name is hidden
        Assert.Equal(["Relatives", "Pages"], vm.RelationGroups.Select(x => x.Title));
    }

    [Fact]
    public async Task Info_block_is_found_by_alias_key_case_insensitively()
    {
        await using var ts = await TestServices.CreateAsync();

        var vm = await ts.Get<PagePresenterService>().GetPageInfoBlockAsync(RootKey.ToUpperInvariant());

        Assert.Equal(["Relatives", "Pages"], vm.RelationGroups.Select(x => x.Title));
    }

    [Fact]
    public async Task Media_tab_lists_tagged_media()
    {
        await using var ts = await TestServices.CreateAsync();

        var vm = await ts.Get<PagePresenterService>().GetPageMediaAsync(RootKey);

        // three photos and one video are tagged with the root person
        Assert.Equal(4, vm.Media.Count);
        Assert.All(vm.Media, x => Assert.EndsWith(".sm.jpg", x.ThumbnailUrl));
    }

    [Fact]
    public async Task References_list_pages_linking_here()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        await ts.Get<Bonsai.Areas.Admin.Logic.PagesManagerService>().CreateAsync(new Bonsai.Areas.Admin.ViewModels.Pages.PageEditorVM
        {
            Title = "Family chronicle",
            Type = PageType.Other,
            Description = $"About [[{SeedPages.Father}]]"
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var vm = await ts.Get<PagePresenterService>().GetPageReferencesAsync("Иванов_Петр_Михайлович");

        Assert.Equal(["Family chronicle"], vm.References.Select(x => x.Title));
    }

    [Fact]
    public async Task Tree_is_only_available_for_people()
    {
        await using var ts = await TestServices.CreateAsync();
        var svc = ts.Get<PagePresenterService>();

        // the default config of a fresh database enables the full tree (see DynamicConfigTests)
        var tree = await svc.GetPageTreeAsync(RootKey, TreeKind.FullTree);
        Assert.Equal(TreeKind.FullTree, tree.TreeKind);
        Assert.Equal(SeedPages.Root, tree.Title);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageTreeAsync("Барсик", TreeKind.FullTree));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => svc.GetPageTreeAsync(RootKey, (TreeKind) 12345));
    }

    [Fact]
    public async Task Last_updated_pages()
    {
        await using var ts = await TestServices.CreateAsync();

        var list = await ts.Get<PagePresenterService>().GetLastUpdatedPagesAsync(5);

        Assert.Equal(5, list.Count);
        var root = list.FirstOrDefault(x => x.Title == SeedPages.Root);
        if (root != null)
            Assert.EndsWith(".sm.jpg", root.MainPhotoPath);
    }
}
