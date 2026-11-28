using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Relations;
using Bonsai.Code.Utils;
using Bonsai.Code.Utils.Validation;
using Bonsai.Data.Models;
using Bonsai.Localization;
using Bonsai.Tests.Common;
using Bonsai.Tests.Unit.Helpers;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace Bonsai.Tests.Unit.Admin;

/// <summary>
/// Relation editing: inverse relations, changesets, request validation and consistency checks (RelationValidator).
/// </summary>
public class RelationsManagerServiceTests
{
    [Fact]
    public async Task Create_adds_the_relation_and_its_inverse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var (husband, wife) = await TwoPeopleAsync(ts, true, false);
        var wedding = await AddPageAsync(ts, PageType.Event);

        await ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [husband],
            DestinationId = wife,
            Type = RelationType.Spouse,
            EventId = wedding,
            DurationStart = "2000.01.01"
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var rels = await db.Relations.ToListAsync(ct);
        Assert.Equal(2, rels.Count);

        var direct = Assert.Single(rels, x => !x.IsComplementary);
        Assert.Equal((husband, wife, RelationType.Spouse), (direct.SourceId, direct.DestinationId, direct.Type));
        Assert.Equal("2000.01.01-", direct.Duration);
        Assert.Equal(wedding, direct.EventId);

        var inverse = Assert.Single(rels, x => x.IsComplementary);
        Assert.Equal((wife, husband, RelationType.Spouse), (inverse.SourceId, inverse.DestinationId, inverse.Type));
        Assert.Equal("2000.01.01-", inverse.Duration);
        Assert.Equal(wedding, inverse.EventId);

        var chg = Assert.Single(await db.Changes.ToListAsync(ct));
        Assert.Equal(ChangesetType.Created, chg.ChangeType);
        Assert.Equal(ChangesetEntityType.Relation, chg.EntityType);
        Assert.Equal(direct.Id, chg.EditedRelationId);
        Assert.Null(chg.GroupId);
        var state = JsonConvert.DeserializeObject<RelationEditorVM>(chg.UpdatedState);
        Assert.Equal([husband], state.SourceIds);
        Assert.Equal("2000.01.01", state.DurationStart);
    }

    [Theory]
    [InlineData(RelationType.Parent, RelationType.Child)]
    [InlineData(RelationType.Child, RelationType.Parent)]
    [InlineData(RelationType.StepParent, RelationType.StepChild)]
    [InlineData(RelationType.Friend, RelationType.Friend)]
    public async Task Inverse_relation_has_the_complementary_type(RelationType type, RelationType inverse)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var data = new TestData(ts.Db);
        var a = data.Person("First Person", isMale: true).Id; // no dates: any direction of parenthood is consistent
        var b = data.Person("Second Person", isMale: false).Id;
        await data.SaveAsync();

        await ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM { SourceIds = [a], DestinationId = b, Type = type }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var comp = await ts.Db.Relations.SingleAsync(x => x.IsComplementary, ct);
        Assert.Equal((b, a, inverse), (comp.SourceId, comp.DestinationId, comp.Type));
    }

    [Fact]
    public async Task Create_for_several_sources_groups_the_changesets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var data = new TestData(ts.Db);
        var parent = data.Person("Parent", isMale: true, birth: "1950.01.01");
        var kids = Enumerable.Range(0, 3).Select(i => data.Person("Kid", birth: $"198{i}.01.01")).ToList();
        await data.SaveAsync();

        await ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = kids.Select(x => x.Id).ToArray(),
            DestinationId = parent.Id,
            Type = RelationType.Parent
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.Equal(6, await db.Relations.CountAsync(ct));
        Assert.Equal(3, await db.Relations.CountAsync(x => x.DestinationId == parent.Id && x.Type == RelationType.Parent, ct));

        var changes = await db.Changes.ToListAsync(ct);
        Assert.Equal(3, changes.Count);
        Assert.NotNull(changes[0].GroupId);
        Assert.All(changes, x => Assert.Equal(changes[0].GroupId, x.GroupId));
    }

    private static List<(string Name, RelationEditorVM Vm, string Key, string Message)> InvalidRequests(Guid person, Guid pet, Guid evt)
    {
        return
        [
            ("no source", new RelationEditorVM { DestinationId = person, Type = RelationType.Friend }, "SourceIds", Texts.Admin_Validation_Relation_PageNotSelected),
            ("no destination", new RelationEditorVM { SourceIds = [person], Type = RelationType.Friend }, "DestinationId", Texts.Admin_Validation_Relation_PageNotSelected),
            ("unknown destination", new RelationEditorVM { SourceIds = [person], DestinationId = Guid.NewGuid(), Type = RelationType.Friend }, "DestinationId", Texts.Admin_Pages_NotFound),
            ("unknown source", new RelationEditorVM { SourceIds = [Guid.NewGuid()], DestinationId = person, Type = RelationType.Friend }, "SourceIds", Texts.Admin_Pages_NotFound),
            ("wrong page types", new RelationEditorVM { SourceIds = [person], DestinationId = pet, Type = RelationType.Spouse }, "Type", Texts.Admin_Validation_Relation_RelationNotAllowedForPageTypes),
            ("event is not an event page", new RelationEditorVM { SourceIds = [pet], DestinationId = person, Type = RelationType.Owner, EventId = person }, "EventId", Texts.Admin_Validation_Relation_EventPageRequired),
            ("event not allowed for type", new RelationEditorVM { SourceIds = [pet], DestinationId = person, Type = RelationType.Owner, EventId = evt }, "EventId", Texts.Admin_Validation_Relation_EventPageNotAllowedForType),
            ("unknown event", new RelationEditorVM { SourceIds = [pet], DestinationId = person, Type = RelationType.Owner, EventId = Guid.NewGuid() }, "EventId", Texts.Admin_Pages_NotFound),
            ("date not allowed", new RelationEditorVM { SourceIds = [evt], DestinationId = person, Type = RelationType.EventVisitor, DurationStart = "2000.01.01" }, "DurationStart", Texts.Admin_Validation_Relation_DateNotAllowedForType),
            ("start after end", new RelationEditorVM { SourceIds = [pet], DestinationId = person, Type = RelationType.Owner, DurationStart = "2005.01.01", DurationEnd = "2000.01.01" }, "DurationStart", Texts.Admin_Validation_Relation_StartAfterEnd),
            ("malformed date", new RelationEditorVM { SourceIds = [pet], DestinationId = person, Type = RelationType.Owner, DurationStart = "yesterday" }, "DurationStart", Texts.Admin_Validation_IncorrectDate),
        ];
    }

    [Fact]
    public async Task Create_rejects_invalid_requests()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var person = await AddPageAsync(ts, PageType.Person);
        var pet = await AddPageAsync(ts, PageType.Pet);
        var evt = await AddPageAsync(ts, PageType.Event);
        var svc = ts.Get<RelationsManagerService>();

        foreach (var (name, vm, key, message) in InvalidRequests(person, pet, evt))
        {
            var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(vm, editor));
            Assert.True(ex.Errors.Any(x => x.Key == key && x.Value == message), $"{name}: expected '{key}: {message}', got: {ex.Message}");
        }

        Assert.False(await ts.Db.Relations.AnyAsync(ct));
    }

    [Fact]
    public async Task Create_rejects_a_duplicate_relation()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var dad = await SeedPages.IdAsync(ts.Db, SeedPages.Father);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [root],
            DestinationId = dad,
            Type = RelationType.Parent
        }, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(("DestinationId", Texts.Admin_Validation_Relation_AlreadyExists), (error.Key, error.Value));
    }

    [Fact]
    public async Task Create_rejects_a_third_biological_parent()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var stepdad = await SeedPages.IdAsync(ts.Db, SeedPages.Stepfather);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [root],
            DestinationId = stepdad,
            Type = RelationType.Parent
        }, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal("DestinationId", error.Key);
        Assert.StartsWith(Texts.Admin_Validation_Page_ManyBioParents, error.Value);
        Assert.Contains(SeedPages.Root, error.Value);
    }

    [Fact]
    public async Task Create_allows_a_step_parent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var stepdad = await SeedPages.IdAsync(ts.Db, SeedPages.Stepfather);

        await ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [root],
            DestinationId = stepdad,
            Type = RelationType.StepParent,
            DurationStart = "2000.04.02"
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        Assert.True(await ts.Db.Relations.AnyAsync(x => x.SourceId == stepdad && x.DestinationId == root && x.Type == RelationType.StepChild && x.IsComplementary, ct));
    }

    [Fact]
    public async Task Create_rejects_a_parent_loop()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var son = await SeedPages.IdAsync(ts.Db, SeedPages.Son);

        // "root is a child of his own son" closes a loop (and makes the parent younger than the child)
        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [son],
            DestinationId = root,
            Type = RelationType.Child
        }, editor));

        Assert.Contains(ex.Errors, x => x.Value.StartsWith(Texts.Admin_Validation_Page_ParentLoop));
        Assert.Contains(ex.Errors, x => x.Value.StartsWith(Texts.Admin_Validation_Page_ParentYoungerThanChild));
    }

    [Fact]
    public async Task Create_rejects_a_marriage_outside_of_a_lifetime()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var dad = await SeedPages.IdAsync(ts.Db, SeedPages.Father); // died 2010.03.02
        var motherInLaw = await SeedPages.IdAsync(ts.Db, SeedPages.MotherInLaw);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [dad],
            DestinationId = motherInLaw,
            Type = RelationType.Spouse,
            DurationStart = "2011.01.01",
            DurationEnd = "2012.01.01"
        }, editor));

        Assert.Contains(ex.Errors, x => x.Value.StartsWith(string.Format(Texts.Admin_Validation_Page_MarriageExceedsLifetime, "")));
    }

    [Fact]
    public async Task Create_rejects_an_open_marriage_starting_after_death()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var dad = await SeedPages.IdAsync(ts.Db, SeedPages.Father); // died 2010.03.02
        var motherInLaw = await SeedPages.IdAsync(ts.Db, SeedPages.MotherInLaw);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().CreateAsync(new RelationEditorVM
        {
            SourceIds = [dad],
            DestinationId = motherInLaw,
            Type = RelationType.Spouse,
            DurationStart = "2011.01.01"
        }, editor));

        Assert.Contains(ex.Errors, x => x.Value.StartsWith(string.Format(Texts.Admin_Validation_Page_MarriageExceedsLifetime, "")));
    }

    [Fact]
    public async Task Removed_relation_is_restored_when_created_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var (a, b) = await TwoPeopleAsync(ts, true, true);
        var svc = ts.Get<RelationsManagerService>();

        await svc.CreateAsync(new RelationEditorVM { SourceIds = [a], DestinationId = b, Type = RelationType.Friend }, editor);
        await ts.Db.SaveChangesAsync(ct);
        var id = (await ts.Db.Relations.SingleAsync(x => !x.IsComplementary, ct)).Id;

        await svc.RemoveAsync(id, editor);
        await ts.Db.SaveChangesAsync(ct);

        await svc.CreateAsync(new RelationEditorVM { SourceIds = [a], DestinationId = b, Type = RelationType.Friend }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var rels = await db.Relations.ToListAsync(ct);
        Assert.Equal(2, rels.Count);
        var direct = Assert.Single(rels, x => !x.IsComplementary);
        Assert.Equal(id, direct.Id);
        Assert.False(direct.IsDeleted);
    }

    [Fact]
    public async Task Update_changes_the_relation_and_recreates_the_inverse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var (a, b) = await TwoPeopleAsync(ts, true, false);
        var svc = ts.Get<RelationsManagerService>();

        await svc.CreateAsync(new RelationEditorVM { SourceIds = [a], DestinationId = b, Type = RelationType.Spouse, DurationStart = "2000.01.01" }, editor);
        await ts.Db.SaveChangesAsync(ct);
        var id = (await ts.Db.Relations.SingleAsync(x => !x.IsComplementary, ct)).Id;

        var vm = await svc.RequestUpdateAsync(id);
        Assert.Equal(("2000.01.01", ""), (vm.DurationStart, vm.DurationEnd));

        vm.DurationEnd = "2010.01.01";
        await svc.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var rels = await db.Relations.ToListAsync(ct);
        Assert.Equal(2, rels.Count);
        Assert.All(rels, x => Assert.Equal("2000.01.01-2010.01.01", x.Duration));

        var types = await db.Changes.OrderBy(x => x.Date).Select(x => x.ChangeType).ToListAsync(ct);
        Assert.Equal([ChangesetType.Created, ChangesetType.Updated], types);
    }

    [Fact]
    public async Task Update_accepts_only_one_source()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var son = await SeedPages.IdAsync(ts.Db, SeedPages.Son);
        var friend = await SeedPages.IdAsync(ts.Db, SeedPages.Stepfather);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<RelationsManagerService>().UpdateAsync(new RelationEditorVM
        {
            Id = Guid.NewGuid(),
            SourceIds = [root, son],
            DestinationId = friend,
            Type = RelationType.Friend
        }, editor));

        Assert.Contains(ex.Errors, x => x.Key == "SourceIds" && x.Value == Texts.Admin_Validation_Relation_OnlyOneSource);
    }

    [Fact]
    public async Task Remove_marks_the_relation_deleted_and_drops_the_inverse()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var cat = await SeedPages.IdAsync(ts.Db, SeedPages.Cat);
        var root = await SeedPages.IdAsync(ts.Db, SeedPages.Root);
        var svc = ts.Get<RelationsManagerService>();
        var rel = await ts.Db.Relations.SingleAsync(x => x.SourceId == cat && x.DestinationId == root && !x.IsComplementary, ct);

        await svc.RemoveAsync(rel.Id, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.True((await db.Relations.SingleAsync(x => x.Id == rel.Id, ct)).IsDeleted);
        Assert.False(await db.Relations.AnyAsync(x => x.SourceId == root && x.DestinationId == cat, ct));

        var chg = await db.Changes.SingleAsync(ct);
        Assert.Equal(ChangesetType.Removed, chg.ChangeType);
        Assert.Null(chg.UpdatedState);

        await Assert.ThrowsAsync<OperationException>(() => svc.RequestUpdateAsync(rel.Id));
        await Assert.ThrowsAsync<OperationException>(() => svc.RemoveAsync(rel.Id, editor));
    }

    [Fact]
    public async Task Complementary_relations_cannot_be_edited_directly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var comp = await ts.Db.Relations.FirstAsync(x => x.IsComplementary, ct);

        var ex = await Assert.ThrowsAsync<OperationException>(() => ts.Get<RelationsManagerService>().RequestUpdateAsync(comp.Id));
        Assert.Equal(Texts.Admin_Relations_NotFound, ex.Message);
    }

    [Fact]
    public async Task RemoveCompletely_requires_admin_and_deletes_both_relations()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var cat = await SeedPages.IdAsync(ts.Db, SeedPages.Cat);
        var svc = ts.Get<RelationsManagerService>();
        var rel = await ts.Db.Relations.FirstAsync(x => x.SourceId == cat && !x.IsComplementary, ct);

        await Assert.ThrowsAsync<OperationException>(() => svc.RemoveCompletelyAsync(rel.Id, editor));

        await svc.RemoveCompletelyAsync(rel.Id, admin);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.False(await db.Relations.AnyAsync(x => x.Id == rel.Id, ct));
        Assert.False(await db.Relations.AnyAsync(x => x.SourceId == rel.DestinationId && x.DestinationId == cat, ct));
    }

    [Fact]
    public async Task GetRelations_lists_only_direct_relations_of_a_page()
    {
        await using var ts = await TestServices.CreateAsync();
        var cat = await SeedPages.IdAsync(ts.Db, SeedPages.Cat);

        var result = await ts.Get<RelationsManagerService>().GetRelationsAsync(new RelationsListRequestVM { EntityId = cat });

        Assert.Equal(SeedPages.Cat, result.EntityTitle);
        Assert.Equal(2, result.Items.Count);
        Assert.All(result.Items, x => Assert.Equal(RelationType.Owner, x.Type));
    }

    [Fact]
    public async Task GetRelations_ignores_an_unknown_entity_filter()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await ts.Get<RelationsManagerService>().GetRelationsAsync(new RelationsListRequestVM { EntityId = Guid.NewGuid(), Types = [RelationType.Spouse] });

        Assert.Null(result.Request.EntityId);
        Assert.Null(result.EntityTitle);
        Assert.Equal(3, result.Items.Count); // mom + dad, mom + stepdad, root + wife
    }

    [Fact]
    public void GetPropertiesForRelationType_describes_the_editor()
    {
        var props = new RelationsManagerService(null, null, null, null, null).GetPropertiesForRelationType(RelationType.Spouse);

        Assert.True(props.ShowDuration);
        Assert.True(props.ShowEvent);
        Assert.Equal([PageType.Person], props.SourceTypes);
        Assert.Equal([PageType.Person], props.DestinationTypes);
        Assert.False(string.IsNullOrEmpty(props.SourceName));
    }

    #region Helpers

    private static async Task<(Guid, Guid)> TwoPeopleAsync(TestServices ts, bool? firstIsMale, bool? secondIsMale)
    {
        var data = new TestData(ts.Db);
        var a = data.Person("First Person", isMale: firstIsMale, birth: "1970.01.01");
        var b = data.Person("Second Person", isMale: secondIsMale, birth: "1972.01.01");
        await data.SaveAsync();
        return (a.Id, b.Id);
    }

    private static async Task<Guid> AddPageAsync(TestServices ts, PageType type)
    {
        var data = new TestData(ts.Db);
        var page = type == PageType.Person ? data.Person(birth: "1980.01.01") : data.Page(type);
        await data.SaveAsync();
        return page.Id;
    }

    #endregion
}
