using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Bonsai.Code.Services.Config;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;

namespace Bonsai.Data.Utils;

public static class DatabaseReplicator
{
    /// <summary>
    /// Checks if there is data in the original database which needs to be replicated to the new embedded one.
    /// </summary>
    public static bool IsReplicationPending(ConnectionStringsConfig config)
    {
        if (config.UseEmbeddedDatabase == false || string.IsNullOrEmpty(config.EmbeddedDatabase))
            return false;

        var connStr = new SqliteConnectionStringBuilder(config.EmbeddedDatabase);
        var path = connStr.DataSource;
        if (string.IsNullOrEmpty(path) || path == ":memory:" || connStr.Mode == SqliteOpenMode.Memory || File.Exists(path))
            return false;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        return !string.IsNullOrEmpty(config.Database);
    }

    /// <summary>
    /// Replicates data from standalone to the separate database.
    /// </summary>
    public static async Task ReplicateAsync(ConnectionStringsConfig config)
    {
        var oldCtx = GetContext(false, config);
        await AppDbContextHelper.UpdateDatabaseAsync(oldCtx);

        var newCtx = GetContext(true, config);
        await AppDbContextHelper.EnsureDatabaseCreatedAsync(newCtx);

        // one connection for the whole copy, so that the pragma applies to every insert:
        // tables are saved one by one and the foreign keys may form cycles (user -> page -> photo -> uploader)
        await newCtx.Database.OpenConnectionAsync();
        await newCtx.Database.ExecuteSqlAsync($"PRAGMA foreign_keys = 0");
        await using var transaction = await newCtx.Database.BeginTransactionAsync();

        await ReplicateEntriesAsync(x => x.Changes);
        await ReplicateEntriesAsync(x => x.DynamicConfig);
        await ReplicateEntriesAsync(x => x.JobStates);
        await ReplicateEntriesAsync(x => x.LivingBeingOverviews);
        await ReplicateEntriesAsync(x => x.Media);
        await ReplicateEntriesAsync(x => x.MediaTags);
        await ReplicateEntriesAsync(x => x.Pages);
        await ReplicateEntriesAsync(x => x.PageAliases);
        await ReplicateEntriesAsync(x => x.PageDrafts);
        await ReplicateEntriesAsync(x => x.PageReferences);
        await ReplicateEntriesAsync(x => x.Relations);
        await ReplicateEntriesAsync(x => x.Roles);
        await ReplicateEntriesAsync(x => x.RoleClaims);
        await ReplicateEntriesAsync(x => x.TreeLayouts);
        await ReplicateEntriesAsync(x => x.Users);
        await ReplicateEntriesAsync(x => x.UserClaims);
        await ReplicateEntriesAsync(x => x.UserLogins);
        await ReplicateEntriesAsync(x => x.UserRoles);
        await ReplicateEntriesAsync(x => x.UserTokens);
        await ReplicateEntriesAsync(x => x.OAuthKeys);
        await ReplicateEntriesAsync(x => x.Set<OpenIddictEntityFrameworkCoreApplication>());
        await ReplicateEntriesAsync(x => x.Set<OpenIddictEntityFrameworkCoreAuthorization>());
        await ReplicateEntriesAsync(x => x.Set<OpenIddictEntityFrameworkCoreScope>());
        await ReplicateEntriesAsync(x => x.Set<OpenIddictEntityFrameworkCoreToken>());

        await transaction.CommitAsync();
        await newCtx.Database.ExecuteSqlAsync($"PRAGMA foreign_keys = 1");
        await newCtx.Database.CloseConnectionAsync();

        async Task ReplicateEntriesAsync<T>(Func<AppDbContext, DbSet<T>> setGetter) where T: class
        {
            // tracked query + copying entry values preserves shadow foreign keys (e.g. Media.UploaderId, OpenIddict references)
            var items = await setGetter(oldCtx).ToListAsync();
            foreach (var item in items)
            {
                var oldEntry = oldCtx.Entry(item);
                var newEntry = newCtx.Add((T) oldEntry.CurrentValues.ToObject());
                foreach (var prop in newEntry.Metadata.GetProperties().Where(x => x.IsShadowProperty()))
                    newEntry.Property(prop.Name).CurrentValue = oldEntry.Property(prop.Name).CurrentValue;
            }

            await newCtx.SaveChangesAsync();
            newCtx.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Creates an instance of the context.
    /// </summary>
    private static AppDbContext GetContext(bool isEmbedded, ConnectionStringsConfig config)
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        if (isEmbedded)
            builder.UseSqlite(config.EmbeddedDatabase);
        else
            builder.UseNpgsql(config.Database);
        return new AppDbContext(builder.Options);
    }
}