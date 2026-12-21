using MysticMind.PostgresEmbed;
using Npgsql;

namespace Sira.Api.Data;

/// <summary>A PostgreSQL of its own in the folder ".pgdata", downloaded on the first start. For development and tests.</summary>
public sealed class LocalPostgres : IAsyncDisposable
{
    private const string Version = "16.4.0";
    private readonly PgServer _server;

    private LocalPostgres(PgServer server, int port)
    {
        _server = server;
        Connection = $"Host=127.0.0.1;Port={port};Username=postgres;Password=local;Database=postgres;Maximum Pool Size=40";
    }

    public string Connection { get; }

    public static async Task<LocalPostgres> StartAsync(string folder, int port, bool keep)
    {
        Directory.CreateDirectory(folder);
        var server = new PgServer(new PgServerOptions
        {
            PgVersion = Version,
            DbDir = folder,
            InstanceId = keep ? new Guid("51aa0000-0000-4000-8000-000000055314") : Guid.NewGuid(),
            Port = port,
            ServerParams = new Dictionary<string, string>
            {
                ["shared_buffers"] = "32MB",
                ["max_connections"] = keep ? "60" : "200",
                ["listen_addresses"] = "127.0.0.1",
                // What tests write may be lost with the power.
                ["fsync"] = keep ? "on" : "off",
            },
            ClearInstanceDirOnStop = !keep,
            StartupTimeout = TimeSpan.FromMinutes(2),
        });
        await server.StartAsync();
        return new LocalPostgres(server, port);
    }

    /// <summary>A new, empty database on this server.</summary>
    public async Task<string> CreateDatabaseAsync(string name)
    {
        await using var source = NpgsqlDataSource.Create(Connection);
        await using var command = source.CreateCommand($"CREATE DATABASE \"{name}\"");
        await command.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(Connection) { Database = name }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await _server.DisposeAsync();
    }
}
