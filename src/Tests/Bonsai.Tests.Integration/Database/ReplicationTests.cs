using System.Data.Common;
using System.Reflection;
using System.Security.Claims;
using Bonsai.Code.Services.Config;
using Bonsai.Data;
using Bonsai.Data.Models;
using Bonsai.Data.Utils;
using Bonsai.Data.Utils.Seed;
using Bonsai.Tests.Common;
using Bonsai.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Newtonsoft.Json.Linq;
using OpenIddict.EntityFrameworkCore.Models;

namespace Bonsai.Tests.Integration.Database;

/// <summary>
/// DatabaseReplicator: a seeded PostgreSQL database copied into a new embedded SQLite file.
/// Every test owns a fresh PostgreSQL database (shared container) and a temp SQLite file.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Requires", "docker")]
public class ReplicationTests(PostgresFixture pg)
{
    private const string UserEmail = "replica-admin@example.com";
    private const string UserPassword = "secret-123";
    private const string LoginProvider = "Google";
    private const string LoginKey = "google-user-42";

    /// <summary>
    /// The sets DatabaseReplicator.ReplicateAsync copies, in its order.
    /// </summary>
    private static readonly Type[] ReplicatedTypes =
    [
        typeof(Changeset), typeof(DynamicConfigWrapper), typeof(JobState), typeof(LivingBeingOverview),
        typeof(Bonsai.Data.Models.Media), typeof(MediaTag), typeof(Page), typeof(PageAlias), typeof(PageDraft),
        typeof(PageReference), typeof(Relation), typeof(IdentityRole), typeof(IdentityRoleClaim<string>),
        typeof(TreeLayout), typeof(AppUser), typeof(IdentityUserClaim<string>), typeof(IdentityUserLogin<string>),
        typeof(IdentityUserRole<string>), typeof(IdentityUserToken<string>), typeof(OAuthKey),
        typeof(OpenIddictEntityFrameworkCoreApplication), typeof(OpenIddictEntityFrameworkCoreAuthorization),
        typeof(OpenIddictEntityFrameworkCoreScope), typeof(OpenIddictEntityFrameworkCoreToken)
    ];

    // values with a non-UTC offset and sub-second precision, to catch lossy timestamp conversions
    private static readonly DateTimeOffset ChangesetDate = new(2021, 5, 6, 7, 8, 9, 123, TimeSpan.FromHours(3));
    private static readonly DateTimeOffset DraftDate = new(2022, 11, 12, 13, 14, 15, 456, TimeSpan.FromHours(-5));
    private static readonly DateTime JobStart = new(2023, 1, 2, 3, 4, 5, 678);

    [Fact]
    public async Task Replication_copies_every_replicated_set_row_by_row()
    {
        await using var env = await ArrangeAsync();

        await using var source = DbFactory.CreatePostgres(env.PostgresConnection);
        await using var target = DbFactory.CreateSqlite(env.SqliteConnection);

        await CompareSetAsync(source, target, x => x.Changes);
        await CompareSetAsync(source, target, x => x.DynamicConfig);
        await CompareSetAsync(source, target, x => x.JobStates);
        await CompareSetAsync(source, target, x => x.LivingBeingOverviews);
        await CompareSetAsync(source, target, x => x.Media);
        await CompareSetAsync(source, target, x => x.MediaTags);
        await CompareSetAsync(source, target, x => x.Pages);
        await CompareSetAsync(source, target, x => x.PageAliases);
        await CompareSetAsync(source, target, x => x.PageDrafts);
        await CompareSetAsync(source, target, x => x.PageReferences);
        await CompareSetAsync(source, target, x => x.Relations);
        await CompareSetAsync(source, target, x => x.Roles);
        await CompareSetAsync(source, target, x => x.RoleClaims);
        await CompareSetAsync(source, target, x => x.TreeLayouts);
        await CompareSetAsync(source, target, x => x.Users);
        await CompareSetAsync(source, target, x => x.UserClaims);
        await CompareSetAsync(source, target, x => x.UserLogins);
        await CompareSetAsync(source, target, x => x.UserRoles);
        await CompareSetAsync(source, target, x => x.UserTokens);
    }

    [Fact]
    public async Task Replicated_values_survive_the_provider_change()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = await ArrangeAsync();
        await using var source = DbFactory.CreatePostgres(env.PostgresConnection);
        await using var target = DbFactory.CreateSqlite(env.SqliteConnection);

        // page facts: identical JSON documents, FuzzyDate values unchanged
        var srcRoot = await source.Pages.AsNoTracking().Include(x => x.LivingBeingOverview).SingleAsync(x => x.Id == env.RootPageId, ct);
        var dstRoot = await target.Pages.AsNoTracking().Include(x => x.LivingBeingOverview).SingleAsync(x => x.Id == env.RootPageId, ct);
        Assert.False(string.IsNullOrEmpty(srcRoot.Facts));
        Assert.True(JToken.DeepEquals(JToken.Parse(srcRoot.Facts), JToken.Parse(dstRoot.Facts)), "Facts JSON differs.");
        Assert.Equal(srcRoot.Description, dstRoot.Description);
        Assert.Equal("1990.01.01", dstRoot.LivingBeingOverview.BirthDate);
        Assert.Equal(srcRoot.CreationDate, dstRoot.CreationDate);
        Assert.Equal(srcRoot.LastUpdateDate, dstRoot.LastUpdateDate);
        Assert.Equal(srcRoot.MainPhotoId, dstRoot.MainPhotoId);

        // relation durations (FuzzyRange strings)
        var srcDurations = await source.Relations.Where(x => x.Duration != null).Select(x => x.Duration).OrderBy(x => x).ToListAsync(ct);
        var dstDurations = await target.Relations.Where(x => x.Duration != null).Select(x => x.Duration).OrderBy(x => x).ToListAsync(ct);
        Assert.NotEmpty(srcDurations);
        Assert.Equal(srcDurations, dstDurations);

        // DateTimeOffset: the same instant (PostgreSQL timestamptz keeps the instant, not the offset)
        var change = await target.Changes.AsNoTracking().SingleAsync(x => x.Id == env.ChangesetId, ct);
        Assert.Equal(ChangesetDate.UtcDateTime, change.Date.UtcDateTime);
        Assert.Equal(env.UserId, change.AuthorId);
        Assert.True(change.IsAIGenerated);

        var draft = await target.PageDrafts.AsNoTracking().SingleAsync(ct);
        Assert.Equal(DraftDate.UtcDateTime, draft.LastUpdateDate.UtcDateTime);

        // legacy DateTime column (JobState): the wall-clock value is preserved
        var job = await target.JobStates.AsNoTracking().SingleAsync(ct);
        Assert.Equal(JobStart, DateTime.SpecifyKind(job.StartDate, DateTimeKind.Unspecified));

        // DateTimeOffset values written by the seed are the same instant on both sides
        var srcMedia = await source.Media.AsNoTracking().OrderBy(x => x.Key).Select(x => x.UploadDate).ToListAsync(ct);
        var dstMedia = (await target.Media.AsNoTracking().ToListAsync(ct)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.UploadDate).ToList();
        Assert.Equal(srcMedia.Select(x => x.UtcTicks), dstMedia.Select(x => x.UtcTicks));

        // the replicated user can log in with the same password, keeps the role and external login
        await using var identity = DbFactory.CreateIdentityServices(o => o.UseSqlite(env.SqliteConnection));
        using var scope = identity.CreateScope();
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();

        var user = await userMgr.FindByEmailAsync(UserEmail);
        Assert.NotNull(user);
        Assert.Equal(env.PasswordHash, user.PasswordHash);
        Assert.True(await userMgr.CheckPasswordAsync(user, UserPassword), "The replicated password hash must still verify.");
        Assert.False(await userMgr.CheckPasswordAsync(user, "wrong-password"));
        Assert.True(await userMgr.IsInRoleAsync(user, nameof(UserRole.Admin)));
        Assert.Equal(user.Id, (await userMgr.FindByLoginAsync(LoginProvider, LoginKey))?.Id);
        Assert.Contains(await userMgr.GetClaimsAsync(user), c => c.Type == "bonsai:test" && c.Value == "claim-value");
        Assert.Equal("token-value", await userMgr.GetAuthenticationTokenAsync(user, LoginProvider, "access_token"));
        Assert.Equal(env.RootPageId, user.PageId);
    }

    [Fact]
    public async Task Replicated_database_is_fully_migrated_and_usable()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var env = await ArrangeAsync();

        await using var db = DbFactory.CreateSqlite(env.SqliteConnection);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(ct));

        // what app startup does on the next run
        await AppDbContextHelper.UpdateDatabaseAsync(db);

        Assert.Equal(1, await db.DynamicConfig.CountAsync(ct));
        Assert.Equal(Enum.GetValues<UserRole>().Length, await db.Roles.CountAsync(ct));
        Assert.Equal(await db.Pages.CountAsync(ct), await db.PagesScored.CountAsync(ct));
        Assert.NotEmpty(await db.ChangeEvents.ToListAsync(ct));
        Assert.Empty(await db.Pages.Where(x => x.NormalizedTitle == null).ToListAsync(ct));
    }

    [Fact]
    public async Task Replication_copies_every_table_of_the_model()
    {
        await using var env = await ArrangeAsync();
        await using var source = DbFactory.CreatePostgres(env.PostgresConnection);
        await using var target = DbFactory.CreateSqlite(env.SqliteConnection);

        var missing = new List<string>();
        foreach (var table in GetTables(source))
        {
            var expected = await CountRowsAsync(source, table);
            var actual = await CountRowsAsync(target, table);
            if (expected != actual)
                missing.Add($"{table}: {expected} rows in PostgreSQL, {actual} in SQLite");
        }

        Assert.True(missing.Count == 0, "Tables not replicated:\n" + string.Join("\n", missing));

        // shadow foreign keys survive the copy
        var ct = TestContext.Current.CancellationToken;
        var token = await target.Set<OpenIddictEntityFrameworkCoreToken>().Include(x => x.Application).Include(x => x.Authorization).SingleAsync(ct);
        Assert.Equal("test-mcp-client", token.Application?.ClientId);
        Assert.NotNull(token.Authorization);

        var srcUploaders = (await source.Media.Select(x => new { x.Id, Uploader = EF.Property<string>(x, "UploaderId") }).ToListAsync(ct)).ToDictionary(x => x.Id, x => x.Uploader);
        var dstUploaders = (await target.Media.Select(x => new { x.Id, Uploader = EF.Property<string>(x, "UploaderId") }).ToListAsync(ct)).ToDictionary(x => x.Id, x => x.Uploader);
        Assert.Contains(env.UserId, srcUploaders.Values);
        Assert.Equal(srcUploaders, dstUploaders);
    }

    [Fact]
    public void Replicator_coverage_of_the_model_is_known()
    {
        // documents exactly which tables the replicator skips; when one is added to the model
        // this list must be reviewed (and the replicator probably extended)
        using var db = DbFactory.CreateSqlite("Data Source=:memory:");
        var skipped = db.Model.GetEntityTypes()
                        .Where(x => x.GetTableName() != null && x.FindPrimaryKey() != null && !x.IsOwned())
                        .Where(x => !ReplicatedTypes.Contains(x.ClrType))
                        .Select(x => x.GetTableName())
                        .Order(StringComparer.Ordinal)
                        .ToList();

        Assert.Empty(skipped);
    }

    #region Arrange

    private async Task<ReplicaEnvironment> ArrangeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var pgConn = await pg.CreateDatabaseAsync(ct);
        var dir = new TempDirectory("replica");

        try
        {
            var env = new ReplicaEnvironment(dir)
            {
                PostgresConnection = pgConn,
                SqliteConnection = $"Data Source={dir.Combine("bonsai.db")};Pooling=False"
            };

            await SeedPostgresAsync(env, dir.Combine("media"));

            await DatabaseReplicator.ReplicateAsync(new ConnectionStringsConfig
            {
                UseEmbeddedDatabase = true,
                EmbeddedDatabase = env.SqliteConnection,
                Database = pgConn
            });

            return env;
        }
        catch
        {
            dir.Dispose();
            throw;
        }
    }

    private static async Task SeedPostgresAsync(ReplicaEnvironment env, string mediaPath)
    {
        await using var sp = DbFactory.CreateIdentityServices(o => o.UseNpgsql(env.PostgresConnection));
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userMgr = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var roleMgr = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        // like app startup: migrate, seed, normalize titles, create the admin
        await AppDbContextHelper.UpdateDatabaseAsync(db);
        await SeedData.EnsureSampleDataSeededAsync(db, TestPaths.SeedPath, mediaPath);
        await AppDbContextHelper.UpdateDatabaseAsync(db);
        await SeedData.EnsureDefaultUserCreatedAsync(userMgr, UserEmail, UserPassword);

        var root = await db.Pages.SingleAsync(x => x.Title == "Иванов Иван Петрович");
        var other = await db.Pages.FirstAsync(x => x.Id != root.Id && x.Type == PageType.Person);
        env.RootPageId = root.Id;

        var user = await userMgr.FindByEmailAsync(UserEmail) ?? throw new InvalidOperationException("Seed user missing.");
        env.UserId = user.Id;
        env.PasswordHash = user.PasswordHash;
        Assert.False(string.IsNullOrEmpty(user.PasswordHash));

        user.PageId = root.Id;
        Check(await userMgr.UpdateAsync(user));
        Check(await userMgr.AddClaimAsync(user, new Claim("bonsai:test", "claim-value")));
        Check(await userMgr.AddLoginAsync(user, new UserLoginInfo(LoginProvider, LoginKey, LoginProvider)));
        Check(await userMgr.SetAuthenticationTokenAsync(user, LoginProvider, "access_token", "token-value"));

        var role = await roleMgr.FindByNameAsync(nameof(UserRole.Editor)) ?? throw new InvalidOperationException("Role missing.");
        Check(await roleMgr.AddClaimAsync(role, new Claim("bonsai:role", "role-claim")));

        env.ChangesetId = Guid.NewGuid();
        db.Changes.Add(new Changeset
        {
            Id = env.ChangesetId,
            GroupId = Guid.NewGuid(),
            Date = ChangesetDate,
            AuthorId = user.Id,
            ChangeType = ChangesetType.Updated,
            EntityType = ChangesetEntityType.Page,
            EditedPageId = root.Id,
            UpdatedState = "{\"Title\":\"" + root.Title + "\"}",
            IsAIGenerated = true
        });

        db.PageDrafts.Add(new PageDraft { Id = Guid.NewGuid(), PageId = root.Id, UserId = user.Id, Content = "{\"Title\":\"Draft\"}", LastUpdateDate = DraftDate });
        db.PageReferences.Add(new PageReference { Id = Guid.NewGuid(), SourceId = root.Id, DestinationId = other.Id });
        db.JobStates.Add(new JobState { Id = Guid.NewGuid(), Type = "Test.Job", ArgumentsType = "System.Guid", Arguments = "\"" + root.Id + "\"", StartDate = JobStart, FinishDate = JobStart.AddMinutes(1), Success = true });
        db.TreeLayouts.Add(new TreeLayout { Id = Guid.NewGuid(), Kind = TreeKind.CloseFamily, PageId = root.Id, LayoutJson = "{\"id\":\"root\"}", GenerationDate = DateTimeOffset.Now });

        // shadow foreign key (see Replication_copies_every_table_of_the_model); the user's own page photo
        // closes the foreign key cycle AspNetUsers -> Pages -> Media -> AspNetUsers
        Assert.NotNull(root.MainPhotoId);
        var uploaded = await db.Media.SingleAsync(x => x.Id == root.MainPhotoId);
        db.Entry(uploaded).Property("UploaderId").CurrentValue = user.Id;

        // MCP OAuth data (see Replication_copies_every_table_of_the_model)
        db.OAuthKeys.Add(new OAuthKey { Purpose = OAuthKeyPurpose.Signing, PrivateKey = "not-a-real-key", CreatedAt = DateTimeOffset.Now });
        var app = new OpenIddictEntityFrameworkCoreApplication
        {
            Id = Guid.NewGuid().ToString(),
            ClientId = "test-mcp-client",
            DisplayName = "Test MCP client",
            ClientType = "public"
        };
        var auth = new OpenIddictEntityFrameworkCoreAuthorization { Id = Guid.NewGuid().ToString(), Application = app, Subject = user.Id, Status = "valid", Type = "permanent" };
        db.Set<OpenIddictEntityFrameworkCoreApplication>().Add(app);
        db.Set<OpenIddictEntityFrameworkCoreAuthorization>().Add(auth);
        db.Set<OpenIddictEntityFrameworkCoreScope>().Add(new OpenIddictEntityFrameworkCoreScope { Id = Guid.NewGuid().ToString(), Name = "test-scope" });
        db.Set<OpenIddictEntityFrameworkCoreToken>().Add(new OpenIddictEntityFrameworkCoreToken
        {
            Id = Guid.NewGuid().ToString(),
            Application = app,
            Authorization = auth,
            Subject = user.Id,
            Status = "valid",
            Type = "refresh_token",
            ReferenceId = "test-reference"
        });

        await db.SaveChangesAsync();

        static void Check(IdentityResult result)
        {
            if (!result.Succeeded)
                throw new InvalidOperationException(string.Join("; ", result.Errors.Select(x => x.Description)));
        }
    }

    private sealed class ReplicaEnvironment(TempDirectory dir) : IAsyncDisposable
    {
        public string PostgresConnection { get; init; }
        public string SqliteConnection { get; init; }
        public Guid RootPageId { get; set; }
        public string UserId { get; set; }
        public string PasswordHash { get; set; }
        public Guid ChangesetId { get; set; }

        public ValueTask DisposeAsync()
        {
            dir.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    #endregion

    #region Comparison helpers

    /// <summary>
    /// Asserts that both databases contain the same rows of a set, comparing every mapped CLR property.
    /// DateTimeOffset values are compared as instants, DateTime values by wall-clock ticks.
    /// </summary>
    private static async Task CompareSetAsync<T>(AppDbContext source, AppDbContext target, Func<AppDbContext, DbSet<T>> set) where T : class
    {
        var ct = TestContext.Current.CancellationToken;
        var entityType = source.Model.FindEntityType(typeof(T)) ?? throw new InvalidOperationException($"{typeof(T).Name} is not mapped.");
        var key = entityType.FindPrimaryKey()!.Properties.Select(x => x.PropertyInfo!).ToList();
        var props = entityType.GetProperties().Where(x => x.PropertyInfo != null).Select(x => x.PropertyInfo).ToList();

        var expected = (await set(source).AsNoTracking().ToListAsync(ct)).ToDictionary(x => KeyOf(x, key));
        var actual = (await set(target).AsNoTracking().ToListAsync(ct)).ToDictionary(x => KeyOf(x, key));

        var name = typeof(T).Name;
        Assert.True(expected.Count > 0, $"{name}: the test seed must contain rows.");
        Assert.True(expected.Count == actual.Count, $"{name}: {expected.Count} rows in PostgreSQL, {actual.Count} in SQLite.");

        foreach (var (id, src) in expected)
        {
            Assert.True(actual.TryGetValue(id, out var dst), $"{name} {id} is missing in SQLite.");
            foreach (var prop in props)
            {
                var a = prop.GetValue(src);
                var b = prop.GetValue(dst);
                Assert.True(ValuesEqual(a, b), $"{name} {id}.{prop.Name}: '{a}' in PostgreSQL, '{b}' in SQLite.");
            }
        }
    }

    private static string KeyOf(object entity, IEnumerable<PropertyInfo> key)
    {
        return string.Join("|", key.Select(x => x.GetValue(entity)?.ToString()));
    }

    private static bool ValuesEqual(object a, object b)
    {
        return (a, b) switch
        {
            (DateTimeOffset x, DateTimeOffset y) => x.UtcTicks == y.UtcTicks,
            (DateTime x, DateTime y) => x.Ticks == y.Ticks,
            _ => Equals(a, b)
        };
    }

    private static IEnumerable<string> GetTables(AppDbContext db)
    {
        return db.Model.GetEntityTypes()
                 .Where(x => x.GetTableName() != null && x.FindPrimaryKey() != null && !x.IsOwned())
                 .Select(x => x.GetTableName()!)
                 .Distinct()
                 .Order(StringComparer.Ordinal)
                 .ToList();
    }

    private static async Task<long> CountRowsAsync(AppDbContext db, string table)
    {
        var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        await using DbCommand cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    #endregion
}
