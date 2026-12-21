using System.Net;
using System.Net.Sockets;
using Npgsql;
using Sira.Api;
using Sira.Api.Data;
using Sira.Tests.Support;

[assembly: AssemblyFixture(typeof(Postgres))]

namespace Sira.Tests.Support;

/// <summary>
/// A real PostgreSQL for all tests: the one in TEST_DATABASE_URL, or one that is started for this run on a free port and
/// thrown away afterwards. Every group of tests gets a database of its own.
/// </summary>
public sealed class Postgres : IAsyncLifetime
{
    private LocalPostgres? _local;
    private string _connection = "";

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("TEST_DATABASE_URL") is { Length: > 0 } url)
        {
            _connection = Settings.Connection(url);
            return;
        }
        _local = await LocalPostgres.StartAsync(Path.Combine(Commands.ProjectFolder(), ".pgdata"), FreePort(), keep: false);
        _connection = _local.Connection;
    }

    public async Task<string> CreateDatabaseAsync()
    {
        var name = "sira_test_" + Guid.NewGuid().ToString("N");
        await using var source = NpgsqlDataSource.Create(_connection);
        await using var command = source.CreateCommand($"CREATE DATABASE {name}");
        await command.ExecuteNonQueryAsync();
        // A usual server has a hundred connections for everybody, so what a finished test leaves open is closed soon.
        return new NpgsqlConnectionStringBuilder(_connection) { Database = name, MaxPoolSize = 25, ConnectionIdleLifetime = 5, ConnectionPruningInterval = 2 }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (_local is not null) await _local.DisposeAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
