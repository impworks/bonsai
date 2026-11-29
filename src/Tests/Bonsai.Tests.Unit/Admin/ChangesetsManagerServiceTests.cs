using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.Logic.Changesets;
using Bonsai.Areas.Admin.ViewModels.Pages;
using Bonsai.Areas.Admin.ViewModels.Relations;
using Bonsai.Code.Utils;
using Bonsai.Data.Models;
using Bonsai.Tests.Common;
using Microsoft.EntityFrameworkCore;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Reverting page and relation changes.
/// </summary>
public class ChangesetsManagerServiceTests
{
    [Fact]
    public async Task Reverting_a_page_edit_restores_the_previous_state()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var pages = ts.Get<PagesManagerService>();

        var page = await pages.CreateAsync(new PageEditorVM { Title = "Original", Type = PageType.Other, Description = "first" }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var vm = await pages.RequestUpdateAsync(page.Id, editor);
        vm.Title = "Edited";
        vm.Description = "second";
        await pages.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        var editId = await LastChangeIdAsync(ts);
        await ts.Get<ChangesetsManagerService>().RevertChangeAsync(editId, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages.Include(x => x.Aliases).SingleAsync(ct);
        Assert.Equal("Original", saved.Title);
        Assert.Equal("Original", saved.Key);
        Assert.Equal("first", saved.Description);
        Assert.Equal(["original"], saved.Aliases.Select(x => x.Key));

        var changes = await db.Changes.OrderBy(x => x.Date).ToListAsync(ct);
        Assert.Equal([ChangesetType.Created, ChangesetType.Updated, ChangesetType.Restored], changes.Select(x => x.ChangeType));
        Assert.Equal(editId, changes[2].RevertedChangesetId);
    }

    [Fact]
    public async Task Reverting_a_page_creation_removes_the_page()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var page = await ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "Mistake", Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await ts.Get<ChangesetsManagerService>().RevertChangeAsync(await LastChangeIdAsync(ts), editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.True((await db.Pages.SingleAsync(x => x.Id == page.Id, ct)).IsDeleted);
        Assert.Equal(ChangesetType.Removed, (await db.Changes.OrderByDescending(x => x.Date).FirstAsync(ct)).ChangeType);
    }

    [Fact]
    public async Task Reverting_a_page_removal_restores_the_page()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var pages = ts.Get<PagesManagerService>();

        var page = await pages.CreateAsync(new PageEditorVM { Title = "Lazarus", Type = PageType.Other, Description = "alive" }, editor);
        await ts.Db.SaveChangesAsync(ct);
        await pages.RemoveAsync(page.Id, editor);
        await ts.Db.SaveChangesAsync(ct);

        await ts.Get<ChangesetsManagerService>().RevertChangeAsync(await LastChangeIdAsync(ts), editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages.Include(x => x.Aliases).SingleAsync(ct);
        Assert.False(saved.IsDeleted);
        Assert.Equal("alive", saved.Description);
        Assert.Single(saved.Aliases);
    }

    [Fact]
    public async Task Reverting_a_relation_edit_restores_the_duration()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var data = new TestData(ts.Db);
        var a = data.Person("A", isMale: true);
        var b = data.Person("B", isMale: false);
        await data.SaveAsync();
        var rels = ts.Get<RelationsManagerService>();

        await rels.CreateAsync(new RelationEditorVM { SourceIds = [a.Id], DestinationId = b.Id, Type = RelationType.Spouse, DurationStart = "2000.01.01" }, editor);
        await ts.Db.SaveChangesAsync(ct);
        var relId = (await ts.Db.Relations.SingleAsync(x => !x.IsComplementary, ct)).Id;

        var vm = await rels.RequestUpdateAsync(relId);
        vm.DurationEnd = "2005.01.01";
        await rels.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        await ts.Get<ChangesetsManagerService>().RevertChangeAsync(await LastChangeIdAsync(ts), editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var direct = await db.Relations.SingleAsync(x => x.Id == relId, ct);
        Assert.Equal("2000.01.01-", direct.Duration);
        Assert.Equal(ChangesetType.Restored, (await db.Changes.OrderByDescending(x => x.Date).FirstAsync(ct)).ChangeType);
    }

    [Fact]
    public async Task Reverting_a_relation_creation_removes_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var data = new TestData(ts.Db);
        var a = data.Person("A", isMale: true);
        var b = data.Person("B", isMale: true);
        await data.SaveAsync();

        await ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM { SourceIds = [a.Id], DestinationId = b.Id, Type = RelationType.Friend }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await ts.Get<ChangesetsManagerService>().RevertChangeAsync(await LastChangeIdAsync(ts), editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var remaining = await db.Relations.ToListAsync(ct);
        var direct = Assert.Single(remaining);
        Assert.True(direct.IsDeleted);
    }

    [Fact]
    public async Task Reverting_an_unknown_changeset_throws()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        await Assert.ThrowsAsync<OperationException>(() => ts.Get<ChangesetsManagerService>().RevertChangeAsync(Guid.NewGuid(), editor));
    }

    [Fact]
    public async Task Changesets_are_listed_newest_first()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var pages = ts.Get<PagesManagerService>();

        await pages.CreateAsync(new PageEditorVM { Title = "One", Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);
        await pages.CreateAsync(new PageEditorVM { Title = "Two", Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var list = await ts.Get<ChangesetsManagerService>().GetChangesetsAsync(null);

        Assert.Equal(["Two", "One"], list.Items.Select(x => x.EntityTitle));
        Assert.True(list.Request.OrderDescending);
    }

    private static async Task<Guid> LastChangeIdAsync(TestServices ts)
    {
        await using var db = ts.Database.CreateContext();
        return await db.Changes.OrderByDescending(x => x.Date).Select(x => x.Id).FirstAsync();
    }
}
