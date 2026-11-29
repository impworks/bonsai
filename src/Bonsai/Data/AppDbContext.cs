using System;
using System.Linq;
using Bonsai.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using OpenIddict.EntityFrameworkCore.Models;

namespace Bonsai.Data;

/// <summary>
/// Main data context of the application.
/// </summary>
public class AppDbContext : IdentityDbContext<AppUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {

    }

    public virtual DbSet<DynamicConfigWrapper> DynamicConfig => Set<DynamicConfigWrapper>();
    public virtual DbSet<OAuthKey> OAuthKeys => Set<OAuthKey>();
    public virtual DbSet<Changeset> Changes => Set<Changeset>();
    public virtual DbSet<ChangeEventGroup> ChangeEvents => Set<ChangeEventGroup>();
    public virtual DbSet<LivingBeingOverview> LivingBeingOverviews => Set<LivingBeingOverview>();
    public virtual DbSet<Media> Media => Set<Media>();
    public virtual DbSet<MediaTag> MediaTags => Set<MediaTag>();

    public virtual DbSet<JobState> JobStates => Set<JobState>();
    public virtual DbSet<Page> Pages => Set<Page>();
    public virtual DbSet<PageAlias> PageAliases => Set<PageAlias>();
    public virtual DbSet<PageScored> PagesScored => Set<PageScored>();
    public virtual DbSet<Relation> Relations => Set<Relation>();
    public virtual DbSet<PageDraft> PageDrafts => Set<PageDraft>();
    public virtual DbSet<PageReference> PageReferences => Set<PageReference>();
    public virtual DbSet<TreeLayout> TreeLayouts => Set<TreeLayout>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.ConfigureWarnings(x => x.Ignore(RelationalEventId.PendingModelChangesWarning));

        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Configure OpenIddict entities for OAuth 2.0/2.1 support
        builder.UseOpenIddict();

        builder.Entity<AppUser>().HasMany(x => x.Changes).WithOne(x => x.Author).HasForeignKey(x => x.AuthorId);
        builder.Entity<AppUser>().HasOne(x => x.Page).WithMany().IsRequired(false).HasForeignKey(x => x.PageId);

        builder.Entity<Changeset>().HasOne(x => x.Author).WithMany();

        builder.Entity<Page>().HasIndex(x => x.Key).IsUnique(true);
        builder.Entity<Page>().HasIndex(x => x.IsDeleted).IsUnique(false);
        builder.Entity<Page>().HasMany(x => x.Aliases).WithOne(x => x.Page).HasForeignKey(x => x.PageId).IsRequired();
        builder.Entity<Page>().HasOne(x => x.MainPhoto).WithMany().IsRequired(false).HasForeignKey(x => x.MainPhotoId);
        builder.Entity<Page>().HasOne(x => x.TreeLayout).WithMany().IsRequired(false).HasForeignKey(x => x.TreeLayoutId);
        builder.Entity<Page>().HasOne(x => x.LivingBeingOverview).WithOne().HasForeignKey<LivingBeingOverview>(x => x.PageId).IsRequired(false);

        builder.Entity<PageAlias>().HasIndex(x => x.Key).IsUnique(true);

        builder.Entity<PageDraft>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).IsRequired(true);
        builder.Entity<PageDraft>().HasIndex(x => x.PageId).IsUnique(false);

        builder.Entity<Relation>().HasOne(x => x.Source).WithMany(x => x.Relations).HasForeignKey(x => x.SourceId);
        builder.Entity<Relation>().HasOne(x => x.Destination).WithMany().HasForeignKey(x => x.DestinationId);
        builder.Entity<Relation>().HasOne(x => x.Event).WithMany().HasForeignKey(x => x.EventId);
        builder.Entity<Relation>().HasIndex(x => x.IsComplementary).IsUnique(false);
        builder.Entity<Relation>().HasIndex(x => x.IsDeleted).IsUnique(false);

        builder.Entity<Media>().HasOne(x => x.Uploader).WithMany().IsRequired(false);
        builder.Entity<Media>().HasIndex(x => x.Key).IsUnique(true);
        builder.Entity<Media>().HasIndex(x => x.IsDeleted).IsUnique(false);

        builder.Entity<MediaTag>().HasOne(x => x.Media).WithMany(x => x.Tags).HasForeignKey(x => x.MediaId);
        builder.Entity<MediaTag>().HasOne(x => x.Object).WithMany(x => x.MediaTags).HasForeignKey(x => x.ObjectId);

        builder.Entity<PageScored>().ToView("PagesScored");
        builder.Entity<PageScored>().HasOne(x => x.MainPhoto).WithMany().IsRequired(false).HasForeignKey(x => x.MainPhotoId);

        builder.Entity<ChangeEventGroup>().ToView("ChangesGrouped");

        builder.Entity<PageReference>().HasOne(x => x.Source).WithMany().HasForeignKey(x => x.SourceId);
        builder.Entity<PageReference>().HasOne(x => x.Destination).WithMany(x => x.References).HasForeignKey(x => x.DestinationId);

        builder.Entity<TreeLayout>().HasOne(x => x.Page).WithMany().IsRequired(false).HasForeignKey(x => x.PageId);

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            ApplyDataTimeOffsetConverter(builder);

        if (Database.IsNpgsql())
            ApplyLegacyDateTimeColumnTypes(builder);

        builder.Entity<IdentityPasskeyData>().HasNoKey();
    }

    /// <summary>
    /// Pins the PostgreSQL column types of DateTime properties to the existing schema, so that the model
    /// does not depend on the Npgsql.EnableLegacyTimestampBehavior switch (set at runtime, but not at design time).
    /// </summary>
    private static void ApplyLegacyDateTimeColumnTypes(ModelBuilder builder)
    {
        const string WithoutTimeZone = "timestamp without time zone";
        const string WithTimeZone = "timestamp with time zone";

        builder.Entity<JobState>().Property(x => x.StartDate).HasColumnType(WithoutTimeZone);
        builder.Entity<JobState>().Property(x => x.FinishDate).HasColumnType(WithoutTimeZone);

        builder.Entity<OpenIddictEntityFrameworkCoreAuthorization>().Property(x => x.CreationDate).HasColumnType(WithTimeZone);
        builder.Entity<OpenIddictEntityFrameworkCoreToken>().Property(x => x.CreationDate).HasColumnType(WithTimeZone);
        builder.Entity<OpenIddictEntityFrameworkCoreToken>().Property(x => x.ExpirationDate).HasColumnType(WithTimeZone);
        builder.Entity<OpenIddictEntityFrameworkCoreToken>().Property(x => x.RedemptionDate).HasColumnType(WithTimeZone);
    }

    private void ApplyDataTimeOffsetConverter(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            var properties = entityType.ClrType
                                       .GetProperties()
                                       .Where(p => p.PropertyType == typeof(DateTimeOffset)
                                                   || p.PropertyType == typeof(DateTimeOffset?));

            foreach (var property in properties)
            {
                builder.Entity(entityType.Name)
                       .Property(property.Name)
                       .HasConversion(new DateTimeOffsetToStringConverter());
            }
        }
    }
}