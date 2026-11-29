using System.Threading.Tasks;
using Bonsai.Code.Services.Search;
using Bonsai.Data;
using Bonsai.Tests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bonsai.Tests.Search.Fixtures;

/// <summary>
/// Shared context for all fulltext search tests.
/// </summary>
public class SearchEngineFixture: IAsyncLifetime
{
    public SearchEngineFixture()
    {
        // Search = new ElasticService(new ElasticSearchConfig { Host = "http://localhost:9200", IndexName = "test_pages" });
        Search = new LuceneNetService();
    }

    private TestDatabase _database;

    public AppDbContext Db { get; private set; }
    public readonly ISearchEngine Search;

    /// <summary>
    /// Initializes the search index with the seeded demo data.
    /// </summary>
    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync(DbTemplate.Seeded);
        Db = _database.CreateContext();

        await Search.ClearDataAsync();

        foreach (var page in await Db.Pages.Include(x => x.Aliases).ToListAsync())
            await Search.AddPageAsync(page);
    }

    /// <summary>
    /// Releases the testing database.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _database.DisposeAsync();
    }
}
