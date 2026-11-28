using Bonsai.Data;
using Bonsai.Data.Utils;
using Bonsai.Tests.Common;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Bonsai.Tests.Integration.Database;

/// <summary>
/// The single migration set (generated for Npgsql) applied to both supported providers.
/// </summary>
[Trait("Category", "Integration")]
public class MigrationTests(PostgresFixture pg)
{
    /// <summary>
    /// Connection string for tests that only inspect the Npgsql model and never connect.
    /// </summary>
    private const string UnusedPostgres = "Host=unused.invalid;Database=unused";

    [Fact]
    [Trait("Requires", "docker")]
    public async Task Migrations_apply_cleanly_on_PostgreSQL()
    {
        var conn = await pg.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await using var db = DbFactory.CreatePostgres(conn);

        await AssertMigratesAsync(db);
    }

    [Fact]
    public async Task Migrations_apply_cleanly_on_SQLite()
    {
        await using var conn = new SqliteConnection(TestDatabase.InMemoryConnectionString);
        await conn.OpenAsync(TestContext.Current.CancellationToken);
        await using var db = new AppDbContext(TestDatabase.CreateOptions(conn));

        await AssertMigratesAsync(db);
    }

    [Fact(Skip = "BUG: HasPendingModelChanges() is true on PostgreSQL at runtime (AppDbContext hides it by ignoring PendingModelChangesWarning). Startup sets Npgsql.EnableLegacyTimestampBehavior, which maps DateTime to 'timestamp without time zone', while the snapshot/migrations were generated without it ('timestamp with time zone'): JobStates.StartDate/FinishDate, OpenIddictTokens.CreationDate/ExpirationDate/RedemptionDate, OpenIddictAuthorizations.CreationDate. A migration scaffolded with the switch on would silently ALTER these columns; see Model_differs_from_snapshot_only_by_legacy_timestamp_columns for the exact diff.")]
    public async Task Model_has_no_pending_changes_on_PostgreSQL()
    {
        // the model comparison does not touch the database
        await using var db = DbFactory.CreatePostgres(UnusedPostgres);

        // AppDbContext suppresses PendingModelChangesWarning, so a model change without a migration
        // would otherwise go unnoticed until a column is missing at runtime
        var changes = GetModelChanges(db);
        Assert.False(db.Database.HasPendingModelChanges(), "The EF model differs from the migration snapshot:" + Environment.NewLine + string.Join(Environment.NewLine, changes.Select(Describe)));
    }

    [Fact]
    public async Task Model_differs_from_snapshot_only_by_legacy_timestamp_columns()
    {
        // guards against a forgotten migration while the known legacy-timestamp mismatch exists
        // (see Model_has_no_pending_changes_on_PostgreSQL): every other model change fails here
        await using var db = DbFactory.CreatePostgres(UnusedPostgres);

        var unexpected = GetModelChanges(db)
                         .Where(op => op is not AlterColumnOperation
                         {
                             ColumnType: "timestamp without time zone",
                             OldColumn.ColumnType: "timestamp with time zone"
                         } alter || (alter.ClrType != typeof(DateTime) && alter.ClrType != typeof(DateTime?)))
                         .Select(Describe)
                         .ToList();

        Assert.True(unexpected.Count == 0, "Model changes without a migration:" + Environment.NewLine + string.Join(Environment.NewLine, unexpected));
    }

    /// <summary>
    /// Returns the migration operations a new migration would contain (the same comparison as HasPendingModelChanges).
    /// </summary>
    private static IReadOnlyList<MigrationOperation> GetModelChanges(AppDbContext db)
    {
        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot?.Model
                       ?? throw new InvalidOperationException("The migrations assembly has no model snapshot.");

        // HasPendingModelChanges may have already finalized and initialized the (cached) snapshot model
        try
        {
            if (snapshot is IMutableModel mutable)
                snapshot = mutable.FinalizeModel();
            snapshot = db.GetService<IModelRuntimeInitializer>().Initialize(snapshot);
        }
        catch (InvalidOperationException)
        {
            // already initialized
        }

        return db.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshot.GetRelationalModel(),
            db.GetService<IDesignTimeModel>().Model.GetRelationalModel()
        );
    }

    private static string Describe(MigrationOperation op)
    {
        return op switch
        {
            AlterColumnOperation x => $"AlterColumn {x.Table}.{x.Name}: {x.OldColumn.ColumnType ?? x.OldColumn.ClrType?.Name} null={x.OldColumn.IsNullable} -> {x.ColumnType ?? x.ClrType?.Name} null={x.IsNullable}",
            AddColumnOperation x => $"AddColumn {x.Table}.{x.Name} {x.ColumnType}",
            DropColumnOperation x => $"DropColumn {x.Table}.{x.Name}",
            CreateTableOperation x => $"CreateTable {x.Name}",
            DropTableOperation x => $"DropTable {x.Name}",
            CreateIndexOperation x => $"CreateIndex {x.Name} on {x.Table}",
            DropIndexOperation x => $"DropIndex {x.Name} on {x.Table}",
            _ => op.GetType().Name
        };
    }

    [Fact]
    [Trait("Requires", "docker")]
    public async Task Migrations_are_idempotent_on_PostgreSQL()
    {
        var conn = await pg.CreateDatabaseAsync(TestContext.Current.CancellationToken);

        await using (var db = DbFactory.CreatePostgres(conn))
            await AppDbContextHelper.UpdateDatabaseAsync(db);

        // second startup: nothing to migrate, system items are not duplicated
        await using (var db = DbFactory.CreatePostgres(conn))
        {
            await AppDbContextHelper.UpdateDatabaseAsync(db);
            Assert.Equal(1, await db.DynamicConfig.CountAsync(TestContext.Current.CancellationToken));
            Assert.Equal(Enum.GetValues<Bonsai.Data.Models.UserRole>().Length, await db.Roles.CountAsync(TestContext.Current.CancellationToken));
        }
    }

    private static async Task AssertMigratesAsync(AppDbContext db)
    {
        var ct = TestContext.Current.CancellationToken;

        await AppDbContextHelper.UpdateDatabaseAsync(db);

        var all = db.GetService<IMigrationsAssembly>().Migrations.Keys.ToList();
        var applied = (await db.Database.GetAppliedMigrationsAsync(ct)).ToList();
        Assert.NotEmpty(all);
        Assert.Equal(all.Order(), applied.Order());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(ct));

        // system items
        Assert.Equal(1, await db.DynamicConfig.CountAsync(ct));
        Assert.Equal(Enum.GetValues<Bonsai.Data.Models.UserRole>().Length, await db.Roles.CountAsync(ct));

        // every table and view of the model is queryable (columns match the model)
        Assert.Equal(0, await db.Pages.CountAsync(ct));
        Assert.Equal(0, await db.PagesScored.CountAsync(ct));
        Assert.Equal(0, await db.ChangeEvents.CountAsync(ct));
        Assert.Equal(0, await db.OAuthKeys.CountAsync(ct));
        Assert.Equal(0, await db.TreeLayouts.CountAsync(ct));
        Assert.Equal(0, await db.JobStates.CountAsync(ct));
        Assert.Empty(await db.Pages.Include(x => x.LivingBeingOverview).Include(x => x.Aliases).ToListAsync(ct));
        Assert.Empty(await db.Changes.Include(x => x.Author).ToListAsync(ct));
        Assert.Empty(await db.Media.Include(x => x.Tags).ToListAsync(ct));
    }
}
