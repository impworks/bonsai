using Bonsai.Tests.Common;
using Bonsai.Tests.Integration.Infrastructure;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace Bonsai.Tests.Integration.Infrastructure;

/// <summary>
/// One PostgreSQL container (postgres:16-alpine) per test assembly, started lazily by the first test
/// that needs it, so tests without Docker never pay for it (and are not affected when Docker is missing).
/// Every test gets its own database via <see cref="CreateDatabaseAsync"/>.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    public const string Image = "postgres:16-alpine";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private PostgreSqlContainer _container;

    /// <summary>
    /// Ensures Docker is available (fails in CI / skips locally otherwise), starts the container if needed,
    /// creates a new empty database and returns its connection string.
    /// </summary>
    public async Task<string> CreateDatabaseAsync(CancellationToken token = default)
    {
        ExternalTools.RequireDocker();

        var container = await GetContainerAsync(token);
        var name = "bonsai_" + Guid.NewGuid().ToString("N")[..16];

        await using (var conn = new NpgsqlConnection(container.GetConnectionString()))
        {
            await conn.OpenAsync(token);
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
            await cmd.ExecuteNonQueryAsync(token);
        }

        var builder = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Database = name,
            // the replicator and the tests open many short-lived contexts
            Pooling = false
        };
        return builder.ConnectionString;
    }

    private async Task<PostgreSqlContainer> GetContainerAsync(CancellationToken token)
    {
        if (_container != null)
            return _container;

        await _lock.WaitAsync(token);
        try
        {
            if (_container != null)
                return _container;

            var container = new PostgreSqlBuilder(Image).Build();
            await container.StartAsync(token);
            _container = container;
            return container;
        }
        finally
        {
            _lock.Release();
        }
    }

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_container != null)
            await _container.DisposeAsync();
    }
}
