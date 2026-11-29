using Bonsai.Data;
using Bonsai.Data.Utils;
using Bonsai.Data.Utils.Seed;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bonsai.Tests.Common;

/// <summary>
/// Initial content of a <see cref="TestDatabase"/>.
/// </summary>
public enum DbTemplate
{
    /// <summary>
    /// Migrated schema with roles and the default dynamic config, no pages or users.
    /// </summary>
    Empty,

    /// <summary>
    /// <see cref="Empty"/> plus the demo family from <see cref="SeedData.EnsureSampleDataSeededAsync"/>
    /// (pages, relations, media, tags). Media files live in <see cref="TestDatabase.SeedMediaPath"/>.
    /// No users are created.
    /// </summary>
    Seeded
}

/// <summary>
/// A private SQLite in-memory database for a single test.
///
/// Templates are built lazily once per process (migrations + seed) and every
/// <see cref="CreateAsync"/> call copies a template into a brand new in-memory
/// connection with the SQLite backup API, which takes milliseconds. Tests therefore
/// never share data and can run in parallel.
/// </summary>
/// <example>
/// <code>
/// await using var db = await TestDatabase.CreateAsync(DbTemplate.Seeded);
/// await using var ctx = db.CreateContext();
/// var count = await ctx.Pages.CountAsync();
/// </code>
/// </example>
public sealed class TestDatabase : IAsyncDisposable
{
    /// <summary>
    /// Connection string of a private, non-pooled in-memory database.
    /// Pooling is disabled so that a closed connection never hands its data to the next one.
    /// </summary>
    public const string InMemoryConnectionString = "Data Source=:memory:;Pooling=False";

    private static readonly Lazy<Task<SqliteConnection>> _emptyTemplate = new(() => BuildTemplateAsync(DbTemplate.Empty));
    private static readonly Lazy<Task<SqliteConnection>> _seededTemplate = new(() => BuildTemplateAsync(DbTemplate.Seeded));
    private static readonly Lazy<string> _seedMediaPath = new(CreateSeedMediaDirectory);

    private TestDatabase(DbTemplate template, SqliteConnection connection)
    {
        Template = template;
        Connection = connection;
        Options = CreateOptions(connection);
    }

    /// <summary>
    /// Process-wide folder with the media files referenced by the <see cref="DbTemplate.Seeded"/> template
    /// (originals and sized previews, named by media key). Filled when the Seeded template is first built.
    /// Read-only for tests: copy it if files need to be modified (TestServices can do that).
    /// </summary>
    public static string SeedMediaPath => _seedMediaPath.Value;

    /// <summary>
    /// Template this database was created from.
    /// </summary>
    public DbTemplate Template { get; }

    /// <summary>
    /// The open in-memory connection holding the data. Closing it destroys the database.
    /// </summary>
    public SqliteConnection Connection { get; }

    /// <summary>
    /// Options for creating <see cref="AppDbContext"/> instances bound to <see cref="Connection"/>.
    /// </summary>
    public DbContextOptions<AppDbContext> Options { get; }

    /// <summary>
    /// Creates a new private database from the given template.
    /// The first call per template builds it (migrations, seed), which takes a few seconds.
    /// </summary>
    public static async Task<TestDatabase> CreateAsync(DbTemplate template = DbTemplate.Seeded)
    {
        var source = await GetTemplateAsync(template);

        var conn = new SqliteConnection(InMemoryConnectionString);
        await conn.OpenAsync();

        // backups from the shared template connection must not run concurrently
        lock (source)
            source.BackupDatabase(conn);

        return new TestDatabase(template, conn);
    }

    /// <summary>
    /// Creates a new <see cref="AppDbContext"/> on this database. The caller owns (disposes) it.
    /// Contexts are cheap; do not use one context from several threads at once.
    /// </summary>
    public AppDbContext CreateContext() => new(Options);

    /// <summary>
    /// Builds DbContext options for an existing SQLite connection, the same way the app configures SQLite.
    /// </summary>
    public static DbContextOptions<AppDbContext> CreateOptions(SqliteConnection connection)
    {
        return new DbContextOptionsBuilder<AppDbContext>()
               .UseSqlite(connection)
               .Options;
    }

    /// <summary>
    /// Closes the connection, which discards the database.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
    }

    #region Templates

    private static Task<SqliteConnection> GetTemplateAsync(DbTemplate template)
    {
        return template switch
        {
            DbTemplate.Empty => _emptyTemplate.Value,
            DbTemplate.Seeded => _seededTemplate.Value,
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, null)
        };
    }

    /// <summary>
    /// Creates a template database. Runs once per template per process.
    /// </summary>
    private static async Task<SqliteConnection> BuildTemplateAsync(DbTemplate template)
    {
        var conn = new SqliteConnection(InMemoryConnectionString);
        await conn.OpenAsync();

        await using (var db = new AppDbContext(CreateOptions(conn)))
        {
            // same as app startup: migrations, roles, default dynamic config
            await AppDbContextHelper.UpdateDatabaseAsync(db);

            if (template == DbTemplate.Seeded)
            {
                await SeedData.EnsureSampleDataSeededAsync(db, TestPaths.SeedPath, SeedMediaPath);

                // the app fills normalized titles on the next startup; do it now so the
                // template looks like a database that has been running for a while
                await AppDbContextHelper.UpdateDatabaseAsync(db);
            }
        }

        return conn;
    }

    /// <summary>
    /// Creates the process-wide seed media folder and schedules its removal on process exit.
    /// </summary>
    private static string CreateSeedMediaDirectory()
    {
        var dir = new TempDirectory("seed-media");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => dir.Dispose();
        return dir.Path;
    }

    #endregion
}
