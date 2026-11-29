using Bonsai.Code.DomainModel.Relations;
using Bonsai.Code.Utils.Helpers;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Data.Utils.Seed;

namespace Bonsai.Tests.Common;

/// <summary>
/// Small builders for test entities, based on the demo <see cref="SeedContext"/>.
/// Every title gets a unique suffix (<see cref="Suffix"/> plus a counter), so tests that share a database
/// (e.g. UI tests against one app host) never collide.
/// Entities are added to the context; call <see cref="SaveAsync"/> to persist them.
/// </summary>
/// <example>
/// <code>
/// var data = new TestData(ts.Db);
/// var dad = data.Person("Smith John", isMale: true, birth: "1960.01.01");
/// var son = data.Person("Smith Bob", isMale: true);
/// data.Relation(son, RelationType.Parent, dad);
/// await data.SaveAsync();
/// </code>
/// </example>
public sealed class TestData
{
    private readonly AppDbContext _db;
    private readonly SeedContext _seed;
    private readonly string _mediaPath;

    /// <param name="db">Context to add entities to.</param>
    /// <param name="mediaPath">Folder for media files created by <see cref="Photo"/>
    /// (e.g. TestServices.MediaPath, or WebRoot/media of the app host). Not needed for pages and relations.</param>
    public TestData(AppDbContext db, string mediaPath = null)
    {
        _db = db;
        _mediaPath = mediaPath;
        _seed = new SeedContext(db, TestPaths.SeedPath, mediaPath ?? Path.Combine(TempDirectory.Root, "unused-media"));
        Suffix = Guid.NewGuid().ToString("N")[..8];
    }

    private int _counter;

    /// <summary>
    /// Random token contained in all titles created by this instance (useful for searching them).
    /// </summary>
    public string Suffix { get; }

    /// <summary>
    /// Appends a unique suffix to the text: "Title" becomes "Title {Suffix}{N}", where N is
    /// incremented on every call, so the same text can be used several times.
    /// </summary>
    public string Unique(string text) => $"{text} {Suffix}{Interlocked.Increment(ref _counter)}";

    /// <summary>
    /// Adds a person page. The name is "LastName FirstName [MiddleName]"; the unique suffix is appended to the title.
    /// Dates use the FuzzyDate format ("1990.01.01", "1990.??.??").
    /// </summary>
    public Page Person(string name = "Test Person", bool? isMale = null, string birth = null, string death = null, string description = null, string factsJson = null)
    {
        return Add(_seed.AddPage(Unique(name), isMale, birth, death, PageType.Person, description, factsJson));
    }

    /// <summary>
    /// Adds a page of any type with a unique title.
    /// </summary>
    public Page Page(PageType type, string title = null, string description = null, string factsJson = null)
    {
        return Add(_seed.AddPage(Unique(title ?? $"Test {type}"), type: type, descrSource: description, factsSource: factsJson));
    }

    /// <summary>
    /// Adds a relation and its complementary (inverse) relation, like the editor does.
    /// Throws if the relation type is not allowed between the page types.
    /// </summary>
    public Relation Relation(Page source, RelationType type, Page target, string duration = null, Page eventPage = null)
    {
        return _seed.AddRelation(source, type, target, duration, eventPage);
    }

    /// <summary>
    /// Adds a processed photo record, copying a sample image from the seed folder ("1.jpg", "2.jpg", "3.jpg")
    /// into the media path given to the constructor.
    /// </summary>
    public Media Photo(string sampleFile = "1.jpg", string date = null, string description = null)
    {
        if (_mediaPath == null)
            throw new InvalidOperationException("TestData was created without a media path.");

        return _seed.AddPhoto(sampleFile, date, description);
    }

    /// <summary>
    /// Fills normalized titles (the app does it in PagesManagerService) and saves all pending changes.
    /// </summary>
    public async Task SaveAsync()
    {
        foreach (var entry in _db.ChangeTracker.Entries<Page>())
            entry.Entity.NormalizedTitle ??= PageHelper.NormalizeTitle(entry.Entity.Title);

        foreach (var entry in _db.ChangeTracker.Entries<PageAlias>())
            entry.Entity.NormalizedTitle ??= PageHelper.NormalizeTitle(entry.Entity.Title);

        await _db.SaveChangesAsync();
    }

    private Page Add(Page page)
    {
        page.NormalizedTitle = PageHelper.NormalizeTitle(page.Title);
        return page;
    }
}
