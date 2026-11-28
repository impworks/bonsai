using Bonsai.Areas.Admin.Logic;
using Bonsai.Areas.Admin.ViewModels.Pages;
using Bonsai.Areas.Front.ViewModels.Page;
using Bonsai.Areas.Front.ViewModels.Page.InfoBlock;
using Bonsai.Code.Services;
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
/// Page editing: create, update, remove, changesets, aliases, references, validation and cache invalidation.
/// The service does not save; like the controllers, the tests call SaveChangesAsync.
/// </summary>
public class PagesManagerServiceTests
{
    private const string PersonFacts = """
        {
          "Birth.Date": { "Value": "1990.02.03" },
          "Bio.Gender": { "IsMale": true },
          "Main.Name": { "Values": [ { "FirstName": "John", "LastName": "Doe" } ] }
        }
        """;

    #region Create

    [Fact]
    public async Task Create_adds_page_alias_overview_and_changeset()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        var page = await svc.CreateAsync(new PageEditorVM
        {
            Title = "Doe John Test",
            Type = PageType.Person,
            Description = "Some **text**",
            Facts = PersonFacts
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages
                            .Include(x => x.Aliases)
                            .Include(x => x.LivingBeingOverview)
                            .SingleAsync(x => x.Id == page.Id, ct);

        Assert.Equal("Doe_John_Test", saved.Key);
        Assert.Equal("doe john test", saved.NormalizedTitle);
        Assert.False(saved.IsDeleted);

        var alias = Assert.Single(saved.Aliases);
        Assert.Equal("doe_john_test", alias.Key);
        Assert.Equal("Doe John Test", alias.Title);

        Assert.Equal("1990.02.03", saved.LivingBeingOverview.BirthDate);
        Assert.True(saved.LivingBeingOverview.Gender);
        Assert.False(saved.LivingBeingOverview.IsDead);
        Assert.Equal("John Doe", saved.LivingBeingOverview.ShortName);

        var chg = Assert.Single(await db.Changes.Include(x => x.Author).ToListAsync(ct));
        Assert.Equal(ChangesetType.Created, chg.ChangeType);
        Assert.Equal(ChangesetEntityType.Page, chg.EntityType);
        Assert.Equal(page.Id, chg.EditedPageId);
        Assert.Equal("Editor", chg.Author.LastName);
        Assert.False(chg.IsAIGenerated);

        var state = JsonConvert.DeserializeObject<PageEditorVM>(chg.UpdatedState);
        Assert.Equal("Doe John Test", state.Title);
        Assert.Equal(page.Id, state.Id);
    }

    [Fact]
    public async Task Create_marks_AI_generated_changesets()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        await ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "Event X", Type = PageType.Event }, editor, isAIGenerated: true);
        await ts.Db.SaveChangesAsync(ct);

        Assert.True((await ts.Db.Changes.SingleAsync(ct)).IsAIGenerated);
    }

    [Fact]
    public async Task Create_stores_aliases_in_order_with_the_title_last()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var page = await ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM
        {
            Title = "Москва",
            Type = PageType.Location,
            Aliases = JsonConvert.SerializeObject(new[] { "Moscow", "Столица России" })
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var aliases = await db.PageAliases.Where(x => x.PageId == page.Id).OrderBy(x => x.Order).ToListAsync(ct);

        Assert.Equal(["Moscow", "Столица России", "Москва"], aliases.Select(x => x.Title));
        Assert.Equal(["moscow", "столица_россии", "москва"], aliases.Select(x => x.Key));
        Assert.Equal(["moscow", "столица россии", "москва"], aliases.Select(x => x.NormalizedTitle));
    }

    [Fact]
    public async Task Create_records_references_to_existing_pages()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var dadId = await SeedPages.IdAsync(ts.Db, SeedPages.Father);

        var page = await ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM
        {
            Title = "Family story",
            Type = PageType.Other,
            Description = $"See [[{SeedPages.Father}|dad]], [[{SeedPages.Father}]] and [[Nobody Known]]."
        }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var reference = Assert.Single(await db.PageReferences.Where(x => x.SourceId == page.Id).ToListAsync(ct));
        Assert.Equal(dadId, reference.DestinationId);
    }

    [Theory]
    [InlineData(SeedPages.Root)]
    [InlineData("иванов иван петрович")]
    [InlineData("Иванов_Иван_Петрович")]
    public async Task Create_rejects_a_title_used_by_another_page(string title)
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = title, Type = PageType.Person }, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(nameof(PageEditorVM.Title), error.Key);
        Assert.Equal(Texts.Admin_Validation_Page_TitleAlreadyExists, error.Value);
    }

    [Fact]
    public async Task Create_rejects_aliases_used_by_another_page()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var vm = new PageEditorVM
        {
            Title = "Unique title",
            Type = PageType.Person,
            Aliases = JsonConvert.SerializeObject(new[] { "Иванов_Петр_Михайлович" })
        };
        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<PagesManagerService>().CreateAsync(vm, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(nameof(PageEditorVM.Aliases), error.Key);
        Assert.Equal(string.Format(Texts.Admin_Validation_Page_AliasesAlreadyExist, SeedPages.Father), error.Value);
    }

    [Fact]
    public async Task Create_rejects_malformed_aliases()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "X", Type = PageType.Other, Aliases = "not json" }, editor));

        Assert.Equal(Texts.Admin_Validation_Page_InvalidAliases, Assert.Single(ex.Errors).Value);
    }

    public static TheoryData<string, string> InvalidFacts => new()
    {
        { """{ "Unknown.Fact": { "Value": "x" } }""", string.Format(Texts.Admin_Validation_Page_UnknownFact, "Unknown.Fact") },
        { """{ "Birth.Date": { "Value": "not a date" } }""", string.Format(Texts.Admin_Validation_Page_IncorrectFact, "Birth.Date") },
        // consistency errors list the affected page titles
        { """{ "Birth.Date": { "Value": "2000.01.01" }, "Death.Date": { "Value": "1990.01.01" } }""", Texts.Admin_Validation_Page_BirthAfterDeath + " (Person)" },
    };

    /// <summary>
    /// Facts that cannot even be read into the living being overview.
    /// </summary>
    public static TheoryData<string, string> UnreadableFacts => new()
    {
        { "{ broken", Texts.Admin_Validation_Page_BadFactsFormat },
        { """{ "Bio.Gender": { "IsMale": "maybe" } }""", string.Format(Texts.Admin_Validation_Page_IncorrectFact, "Bio.Gender") },
    };

    [Theory]
    [MemberData(nameof(InvalidFacts))]
    public async Task Create_validates_facts(string facts, string expected)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "Person", Type = PageType.Person, Facts = facts }, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(nameof(PageEditorVM.Facts), error.Key);
        Assert.Equal(expected, error.Value);
    }

    [Theory]
    [MemberData(nameof(UnreadableFacts))]
    public async Task Create_reports_unreadable_facts_as_validation_errors(string facts, string expected)
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var ex = await Assert.ThrowsAsync<ValidationException>(() => ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "Person", Type = PageType.Person, Facts = facts }, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(nameof(PageEditorVM.Facts), error.Key);
        Assert.Equal(expected, error.Value);
    }

    [Theory]
    [MemberData(nameof(UnreadableFacts))]
    public async Task Update_reports_unreadable_facts_as_validation_errors(string facts, string expected)
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        var vm = await svc.RequestUpdateAsync(await SeedPages.IdAsync(ts.Db, SeedPages.Father), editor);
        vm.Facts = facts;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(vm, editor));

        var error = Assert.Single(ex.Errors);
        Assert.Equal(nameof(PageEditorVM.Facts), error.Key);
        Assert.Equal(expected, error.Value);
    }

    [Fact]
    public async Task Create_rejects_unknown_or_non_photo_main_photo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var videoKey = await ts.Db.Media.Where(x => x.Type == MediaType.Video).Select(x => x.Key).FirstAsync(ct);

        var missing = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(new PageEditorVM { Title = "P1", Type = PageType.Person, MainPhotoKey = "nope" }, editor));
        Assert.Equal(Texts.Admin_Validation_Page_PhotoNotFound, Assert.Single(missing.Errors).Value);

        var video = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(new PageEditorVM { Title = "P2", Type = PageType.Person, MainPhotoKey = videoKey }, editor));
        Assert.Equal(Texts.Admin_Validation_Page_InvalidPhoto, Assert.Single(video.Errors).Value);
    }

    [Fact]
    public async Task Create_sets_main_photo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var page = await ts.Get<PagesManagerService>().CreateAsync(new PageEditorVM { Title = "With photo", Type = PageType.Person, MainPhotoKey = SeedPages.TaggedPhotoKey }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages.Include(x => x.MainPhoto).SingleAsync(x => x.Id == page.Id, ct);
        Assert.Equal(SeedPages.TaggedPhotoKey, saved.MainPhoto.Key);
    }

    [Fact]
    public async Task Create_with_the_title_of_a_removed_page_restores_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        var page = await svc.CreateAsync(new PageEditorVM { Title = "Phoenix", Type = PageType.Other, Description = "v1" }, editor);
        await ts.Db.SaveChangesAsync(ct);
        await svc.RemoveAsync(page.Id, editor);
        await ts.Db.SaveChangesAsync(ct);

        var again = await svc.CreateAsync(new PageEditorVM { Title = "Phoenix", Type = PageType.Other, Description = "v2" }, editor);
        await ts.Db.SaveChangesAsync(ct);

        Assert.Equal(page.Id, again.Id);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages.Include(x => x.Aliases).SingleAsync(ct);
        Assert.False(saved.IsDeleted);
        Assert.Equal("v2", saved.Description);
        Assert.Single(saved.Aliases);

        var types = await db.Changes.OrderBy(x => x.Date).Select(x => x.ChangeType).ToListAsync(ct);
        Assert.Equal([ChangesetType.Created, ChangesetType.Removed, ChangesetType.Created], types);
    }

    #endregion

    #region Update

    [Fact]
    public async Task Update_changes_title_key_aliases_and_adds_changeset()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        var page = await svc.CreateAsync(new PageEditorVM { Title = "Old title", Type = PageType.Event }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var vm = await svc.RequestUpdateAsync(page.Id, editor);
        Assert.Equal("Old title", vm.Title);
        Assert.Equal("[\"Old title\"]", vm.Aliases);

        vm.Title = "New title";
        vm.Aliases = JsonConvert.SerializeObject(new[] { "Old title" });
        vm.Description = "Updated";
        await svc.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var saved = await db.Pages.Include(x => x.Aliases).SingleAsync(ct);
        Assert.Equal("New_title", saved.Key);
        Assert.Equal("new title", saved.NormalizedTitle);
        Assert.Equal("Updated", saved.Description);
        Assert.Equal(["old_title", "new_title"], saved.Aliases.OrderBy(x => x.Order).Select(x => x.Key));

        var changes = await db.Changes.OrderBy(x => x.Date).ToListAsync(ct);
        Assert.Equal([ChangesetType.Created, ChangesetType.Updated], changes.Select(x => x.ChangeType));
        Assert.Equal("New title", JsonConvert.DeserializeObject<PageEditorVM>(changes[1].UpdatedState).Title);
    }

    [Fact]
    public async Task Update_can_keep_its_own_title()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var id = await SeedPages.IdAsync(ts.Db, SeedPages.Father);

        var vm = await svc.RequestUpdateAsync(id, editor);
        vm.Description = "Changed description";
        await svc.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.Equal("Changed description", (await db.Pages.SingleAsync(x => x.Id == id, ct)).Description);
    }

    [Fact]
    public async Task Update_rejects_a_title_of_another_page()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var id = await SeedPages.IdAsync(ts.Db, SeedPages.Father);

        var vm = await svc.RequestUpdateAsync(id, editor);
        vm.Title = SeedPages.Root;

        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(vm, editor));
        Assert.Equal(nameof(PageEditorVM.Title), Assert.Single(ex.Errors).Key);
    }

    [Fact]
    public async Task Update_of_unknown_page_throws()
    {
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);

        var ex = await Assert.ThrowsAsync<OperationException>(() => ts.Get<PagesManagerService>().UpdateAsync(new PageEditorVM { Id = Guid.NewGuid(), Title = "X", Type = PageType.Other }, editor));
        Assert.Equal(Texts.Admin_Pages_NotFound, ex.Message);
    }

    [Fact]
    public async Task Update_of_title_clears_the_whole_cache()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var cache = ts.Get<CacheService>();
        var data = new TestData(ts.Db);

        var page = await svc.CreateAsync(new PageEditorVM { Title = data.Unique("Cached"), Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var otherKey = data.Unique("other-page");
        await cache.GetOrAddAsync(otherKey, () => Task.FromResult(new PageDescriptionVM { Title = "stale" }));

        var vm = await svc.RequestUpdateAsync(page.Id, editor);
        vm.Title = data.Unique("Renamed");
        await svc.UpdateAsync(vm, editor);

        Assert.False(await IsCachedAsync<PageDescriptionVM>(cache, otherKey));
    }

    [Fact]
    public async Task Update_of_description_removes_only_the_page_entries()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var cache = ts.Get<CacheService>();
        var data = new TestData(ts.Db);

        var page = await svc.CreateAsync(new PageEditorVM { Title = data.Unique("Cached"), Type = PageType.Other }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await cache.GetOrAddAsync(page.Key, () => Task.FromResult(new PageDescriptionVM { Title = "stale" }));
        await cache.GetOrAddAsync(page.Key, () => Task.FromResult(new InfoBlockVM()));

        var vm = await svc.RequestUpdateAsync(page.Id, editor);
        vm.Description = "New description";
        await svc.UpdateAsync(vm, editor);

        Assert.False(await IsCachedAsync<PageDescriptionVM>(cache, page.Key));
        Assert.False(await IsCachedAsync<InfoBlockVM>(cache, page.Key));
    }

    [Fact]
    public async Task Update_replaces_references()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();
        var momId = await SeedPages.IdAsync(ts.Db, SeedPages.Mother);

        var page = await svc.CreateAsync(new PageEditorVM { Title = "Story", Type = PageType.Other, Description = $"[[{SeedPages.Father}]]" }, editor);
        await ts.Db.SaveChangesAsync(ct);

        var vm = await svc.RequestUpdateAsync(page.Id, editor);
        vm.Description = $"[[{SeedPages.Mother}|mom]]";
        await svc.UpdateAsync(vm, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        var reference = Assert.Single(await db.PageReferences.Where(x => x.SourceId == page.Id).ToListAsync(ct));
        Assert.Equal(momId, reference.DestinationId);
    }

    #endregion

    #region Remove

    [Fact]
    public async Task Remove_marks_page_deleted_and_drops_aliases_and_references()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        var page = await svc.CreateAsync(new PageEditorVM { Title = "Temporary", Type = PageType.Other, Description = $"[[{SeedPages.Root}]]" }, editor);
        await ts.Db.SaveChangesAsync(ct);

        await svc.RemoveAsync(page.Id, editor);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.True((await db.Pages.SingleAsync(x => x.Id == page.Id, ct)).IsDeleted);
        Assert.False(await db.PageAliases.AnyAsync(x => x.PageId == page.Id, ct));
        Assert.False(await db.PageReferences.AnyAsync(x => x.SourceId == page.Id, ct));

        var last = await db.Changes.Where(x => x.EditedPageId == page.Id).OrderByDescending(x => x.Date).FirstAsync(ct);
        Assert.Equal(ChangesetType.Removed, last.ChangeType);
        Assert.Null(last.UpdatedState);

        await Assert.ThrowsAsync<OperationException>(() => svc.RequestUpdateAsync(page.Id, editor, force: true));
        await Assert.ThrowsAsync<OperationException>(() => svc.RemoveAsync(page.Id, editor));
    }

    [Fact]
    public async Task RequestRemove_allows_complete_removal_only_for_admins()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var svc = ts.Get<PagesManagerService>();
        var id = await SeedPages.IdAsync(ts.Db, SeedPages.Cat);

        Assert.False((await svc.RequestRemoveAsync(id, editor)).CanRemoveCompletely);

        var info = await svc.RequestRemoveAsync(id, admin);
        Assert.True(info.CanRemoveCompletely);
        Assert.Equal(SeedPages.Cat, info.Entry.Title);
    }

    [Fact]
    public async Task RemoveCompletely_requires_admin()
    {
        await using var ts = await TestServices.CreateAsync();
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var id = await SeedPages.IdAsync(ts.Db, SeedPages.Cat);

        var ex = await Assert.ThrowsAsync<OperationException>(() => ts.Get<PagesManagerService>().RemoveCompletelyAsync(id, editor));
        Assert.Equal(Texts.Admin_Users_Forbidden, ex.Message);
    }

    [Fact]
    public async Task RemoveCompletely_deletes_page_with_relations_tags_and_event_references()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync();
        var admin = await ts.CreateUserAsync(UserRole.Admin);
        var weddingId = await SeedPages.IdAsync(ts.Db, SeedPages.Wedding);

        await ts.Get<PagesManagerService>().RemoveCompletelyAsync(weddingId, admin);
        await ts.Db.SaveChangesAsync(ct);

        await using var db = ts.Database.CreateContext();
        Assert.False(await db.Pages.AnyAsync(x => x.Id == weddingId, ct));
        Assert.False(await db.Relations.AnyAsync(x => x.SourceId == weddingId || x.DestinationId == weddingId, ct));
        Assert.False(await db.Relations.AnyAsync(x => x.EventId == weddingId, ct));
        Assert.False(await db.PageAliases.AnyAsync(x => x.PageId == weddingId, ct));

        // the marriage itself survives, only its event reference is gone
        var rootId = await SeedPages.IdAsync(db, SeedPages.Root);
        Assert.True(await db.Relations.AnyAsync(x => x.SourceId == rootId && x.Type == RelationType.Spouse, ct));
    }

    #endregion

    #region Drafts

    [Fact]
    public async Task Draft_is_returned_for_a_new_page_and_discarded_on_create()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var editor = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        Assert.Equal(PageType.Pet, (await svc.RequestCreateAsync(PageType.Pet, editor)).Type);

        var info = await svc.UpdatePageDraftAsync(new PageEditorVM { Title = "Draft title", Type = PageType.Event }, editor);
        await ts.Db.SaveChangesAsync(ct);
        Assert.True(info.LastUpdateDate > DateTimeOffset.Now.AddMinutes(-1));

        var restored = await svc.RequestCreateAsync(PageType.Person, editor);
        Assert.Equal("Draft title", restored.Title);
        Assert.Equal(PageType.Event, restored.Type);

        var preview = await svc.GetPageDraftPreviewAsync(null, editor);
        Assert.Equal("Draft_title", preview.Key);

        await svc.CreateAsync(restored, editor);
        await ts.Db.SaveChangesAsync(ct);

        Assert.Null(await svc.GetPageDraftAsync(null, editor));
    }

    [Fact]
    public async Task Drafts_are_per_user()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ts = await TestServices.CreateAsync(DbTemplate.Empty);
        var first = await ts.CreateUserAsync(UserRole.Editor);
        var second = await ts.CreateUserAsync(UserRole.Editor);
        var svc = ts.Get<PagesManagerService>();

        await svc.UpdatePageDraftAsync(new PageEditorVM { Title = "Mine", Type = PageType.Event }, first);
        await ts.Db.SaveChangesAsync(ct);

        Assert.NotNull(await svc.GetPageDraftAsync(null, first));
        Assert.Null(await svc.GetPageDraftAsync(null, second));
        Assert.Null(await svc.GetPageDraftPreviewAsync(null, second));
    }

    #endregion

    #region Listing

    [Fact]
    public async Task GetPages_filters_by_title_and_type()
    {
        await using var ts = await TestServices.CreateAsync();
        var svc = ts.Get<PagesManagerService>();

        // case-insensitive substring of the title, ordered by title; "Семеновой" in the wedding title matches too
        var byName = await svc.GetPagesAsync(new PagesListRequestVM { SearchQuery = "СЕМЕНОВ" });
        string[] expected = [SeedPages.FatherInLaw, SeedPages.Son, SeedPages.Wife, SeedPages.Daughter, SeedPages.MotherInLaw, SeedPages.Wedding];
        Assert.Equal(expected.Order(StringComparer.Ordinal), byName.Items.Select(x => x.Title));

        var events = await svc.GetPagesAsync(new PagesListRequestVM { Types = [PageType.Event] });
        Assert.Equal([SeedPages.Wedding, SeedPages.Vacation], events.Items.Select(x => x.Title).OrderByDescending(x => x, StringComparer.Ordinal));
        Assert.Equal(1, events.PageCount);
    }

    [Fact]
    public async Task GetPages_normalizes_the_request()
    {
        await using var ts = await TestServices.CreateAsync();

        var result = await ts.Get<PagesManagerService>().GetPagesAsync(new PagesListRequestVM { OrderBy = "Drop table", Page = -5 });

        Assert.Equal("Title", result.Request.OrderBy);
        Assert.Equal(0, result.Request.Page);
        Assert.False(result.Request.OrderDescending);
        Assert.Equal(13, result.Items.Count);
    }

    #endregion

    #region Living being overview

    [Fact]
    public void MapLivingBeingOverview_reads_names_dates_and_gender()
    {
        var vm = new PageEditorVM
        {
            Type = PageType.Person,
            Facts = """
                {
                  "Birth.Date": { "Value": "1950.01.01" },
                  "Death.Date": { "Value": "2000.01.01" },
                  "Bio.Gender": { "IsMale": false },
                  "Main.Name": { "Values": [
                    { "FirstName": "Anna", "LastName": "Maiden" },
                    { "FirstName": "Anna", "LastName": "Married" }
                  ] }
                }
                """
        };

        var overview = PagesManagerService.MapLivingBeingOverview(vm);

        Assert.Equal("1950.01.01", overview.BirthDate);
        Assert.Equal("2000.01.01", overview.DeathDate);
        Assert.True(overview.IsDead);
        Assert.False(overview.Gender);
        Assert.Equal("Maiden", overview.MaidenName);
        Assert.Equal("Anna Married", overview.ShortName);
    }

    [Fact]
    public void MapLivingBeingOverview_for_pets_uses_the_name_fact()
    {
        var overview = PagesManagerService.MapLivingBeingOverview(new PageEditorVM
        {
            Type = PageType.Pet,
            Facts = """{ "Main.Name": { "Value": "Барсик" } }"""
        });

        Assert.Equal("Барсик", overview.ShortName);
        Assert.Null(overview.MaidenName);
    }

    [Theory]
    [InlineData(PageType.Event)]
    [InlineData(PageType.Location)]
    [InlineData(PageType.Other)]
    public void MapLivingBeingOverview_is_null_for_non_living_pages(PageType type)
    {
        Assert.Null(PagesManagerService.MapLivingBeingOverview(new PageEditorVM { Type = type, Facts = "{}" }));
    }

    [Fact]
    public void MapLivingBeingOverview_without_a_full_name_has_no_short_name()
    {
        var overview = PagesManagerService.MapLivingBeingOverview(new PageEditorVM
        {
            Type = PageType.Person,
            Facts = """{ "Main.Name": { "Values": [ { "FirstName": "Anna" } ] } }"""
        });

        Assert.Null(overview.ShortName);
        Assert.False(overview.IsDead);
    }

    [Fact]
    public void MapLivingBeingOverview_keeps_unknown_gender_unknown()
    {
        var overview = PagesManagerService.MapLivingBeingOverview(new PageEditorVM { Type = PageType.Person, Facts = "{}" });

        Assert.Null(overview.Gender);
    }

    #endregion

    private static async Task<bool> IsCachedAsync<T>(CacheService cache, string key) where T : class
    {
        var called = false;
        await cache.GetOrAddAsync<T>(key, () =>
        {
            called = true;
            return Task.FromResult<T>(null);
        });

        // the probe itself must not stay in the cache
        cache.Remove<T>(key);
        return !called;
    }
}
