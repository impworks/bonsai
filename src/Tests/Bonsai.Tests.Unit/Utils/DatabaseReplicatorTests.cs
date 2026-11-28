using Bonsai.Code.Services.Config;
using Bonsai.Data.Utils;
using Bonsai.Tests.Common;

namespace Bonsai.Tests.Unit.Utils;

/// <summary>
/// Decision logic of <see cref="DatabaseReplicator.IsReplicationPending"/> (the replication itself is an integration test).
/// </summary>
public class DatabaseReplicatorTests
{
    private const string PostgresConnection = "Server=localhost;Database=bonsai;User Id=x;Password=y";

    [Fact]
    public void Not_pending_when_embedded_database_is_disabled()
    {
        using var dir = new TempDirectory("replicator");
        var config = Config(false, $"Data Source={dir.Combine("new.db")}", PostgresConnection);

        Assert.False(DatabaseReplicator.IsReplicationPending(config));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Not_pending_without_embedded_connection_string(string embedded)
    {
        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, embedded, PostgresConnection)));
    }

    [Fact]
    public void Not_pending_when_connection_string_has_no_data_source()
    {
        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, "Mode=Memory", PostgresConnection)));
    }

    [Fact]
    public void Not_pending_for_in_memory_database()
    {
        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, "Data Source=:memory:", PostgresConnection)));
    }

    [Fact]
    public void Not_pending_when_embedded_file_already_exists()
    {
        using var dir = new TempDirectory("replicator");
        var path = dir.Combine("existing.db");
        File.WriteAllBytes(path, []);

        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, $"Data Source={path}", PostgresConnection)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Not_pending_without_source_database_but_creates_the_folder(string source)
    {
        using var dir = new TempDirectory("replicator");
        var folder = dir.Combine("App_Data");
        var config = Config(true, $"Data Source={Path.Combine(folder, "bonsai.db")}", source);

        Assert.False(DatabaseReplicator.IsReplicationPending(config));
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void Pending_when_file_is_missing_and_source_database_is_configured()
    {
        using var dir = new TempDirectory("replicator");
        var folder = dir.Combine("nested", "App_Data");
        var config = Config(true, $"Data Source={Path.Combine(folder, "bonsai.db")}", PostgresConnection);

        Assert.True(DatabaseReplicator.IsReplicationPending(config));
        Assert.True(Directory.Exists(folder));
        Assert.False(File.Exists(Path.Combine(folder, "bonsai.db")));
    }

    [Fact]
    public void Data_source_keyword_is_case_insensitive()
    {
        using var dir = new TempDirectory("replicator");
        var path = dir.Combine("existing.db");
        File.WriteAllBytes(path, []);

        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, $"data source={path}", PostgresConnection)));
    }

    [Fact(Skip = "BUG: the greedy 'Data Source=(?<path>.+)(;|$)' regex in DatabaseReplicator.cs:22 captures the following options, so an existing file followed by ';Cache=Shared' is not found and replication is reported as pending")]
    public void Options_after_the_data_source_are_ignored()
    {
        using var dir = new TempDirectory("replicator");
        var path = dir.Combine("existing.db");
        File.WriteAllBytes(path, []);

        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, $"Data Source={path};Cache=Shared", PostgresConnection)));
    }

    [Fact(Skip = "BUG: the greedy 'Data Source=' regex in DatabaseReplicator.cs:22 captures ';Pooling=False' too, so ':memory:' is not recognized and Directory.CreateDirectory(\"\") throws")]
    public void In_memory_database_with_options_is_not_pending()
    {
        Assert.False(DatabaseReplicator.IsReplicationPending(Config(true, "Data Source=:memory:;Pooling=False", PostgresConnection)));
    }

    private static ConnectionStringsConfig Config(bool useEmbedded, string embedded, string database)
    {
        return new ConnectionStringsConfig
        {
            UseEmbeddedDatabase = useEmbedded,
            EmbeddedDatabase = embedded,
            Database = database
        };
    }
}
