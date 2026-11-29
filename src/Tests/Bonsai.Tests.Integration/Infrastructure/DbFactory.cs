using Bonsai.Data;
using Bonsai.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bonsai.Tests.Integration.Infrastructure;

/// <summary>
/// Creates AppDbContext instances and a minimal Identity service graph for a raw connection string,
/// configured the same way as Startup.ConfigureDatabaseServices.
/// </summary>
public static class DbFactory
{
    public static AppDbContext CreatePostgres(string connectionString)
    {
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);
    }

    public static AppDbContext CreateSqlite(string connectionString)
    {
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connectionString).Options);
    }

    /// <summary>
    /// A service provider with AppDbContext and ASP.NET Identity (UserManager) on the given database.
    /// </summary>
    /// <param name="configureDb">Selects the provider, e.g. o => o.UseNpgsql(conn).</param>
    public static ServiceProvider CreateIdentityServices(Action<DbContextOptionsBuilder> configureDb)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<AppDbContext>(configureDb);
        services.AddIdentityCore<AppUser>(o =>
                {
                    o.Password.RequireDigit = false;
                    o.Password.RequireLowercase = false;
                    o.Password.RequireUppercase = false;
                    o.Password.RequireNonAlphanumeric = false;
                    o.Password.RequiredLength = 6;
                    o.Password.RequiredUniqueChars = 1;
                })
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<AppDbContext>()
                .AddDefaultTokenProviders();

        return services.BuildServiceProvider();
    }
}
