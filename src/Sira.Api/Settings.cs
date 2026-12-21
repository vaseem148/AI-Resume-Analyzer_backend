using System.Security.Cryptography;
using Npgsql;

namespace Sira.Api;

/// <summary>Everything that comes from the environment, read once at the start.</summary>
public sealed record Settings
{
    /// <summary>Null when Sira runs its own PostgreSQL for development.</summary>
    public string? Database { get; init; }
    public required byte[] JwtSecret { get; init; }
    public string? AnthropicKey { get; init; }
    public bool SecureCookies { get; init; } = true;
    public bool SeedDemo { get; init; }
    public int Workers { get; init; } = 2;
    /// <summary>Files are read in a process of their own, which can be stopped. Off only inside tests that need speed.</summary>
    public bool Sandbox { get; init; } = true;
    /// <summary>How many proxies stand in front, to know the address of a caller.</summary>
    public int ProxyHops { get; init; }

    public const int LocalPort = 55314;

    public static Settings From(IConfiguration c, IHostEnvironment env)
    {
        var secret = c["JWT_SECRET"];
        if (secret is null && env.IsProduction()) throw new InvalidOperationException("JWT_SECRET is missing. It needs at least 32 characters.");
        if (secret is { Length: < 32 }) throw new InvalidOperationException("JWT_SECRET is too short. It needs at least 32 characters.");
        var database = c["DATABASE_URL"];
        if (database is null && env.IsProduction()) throw new InvalidOperationException("DATABASE_URL is missing.");
        return new Settings
        {
            Database = string.IsNullOrWhiteSpace(database) ? null : Connection(database),
            // Without a secret every start signs everybody out, which is fine on a laptop.
            JwtSecret = secret is null ? RandomNumberGenerator.GetBytes(48) : System.Text.Encoding.UTF8.GetBytes(secret),
            AnthropicKey = string.IsNullOrWhiteSpace(c["ANTHROPIC_API_KEY"]) ? null : c["ANTHROPIC_API_KEY"],
            SecureCookies = c.GetValue("COOKIE_SECURE", env.IsProduction()),
            SeedDemo = c.GetValue("SEED_DEMO", env.IsDevelopment()),
            Workers = Math.Clamp(c.GetValue("WORKERS", 2), 0, 8),
            Sandbox = c.GetValue("SANDBOX", true),
            ProxyHops = Math.Clamp(c.GetValue("PROXY_HOPS", 0), 0, 5),
        };
    }

    /// <summary>"postgres://user:password@host/db?sslmode=require", as hosts hand it out, or an Npgsql string as it is.</summary>
    public static string Connection(string url)
    {
        if (!url.StartsWith("postgres://", StringComparison.Ordinal) && !url.StartsWith("postgresql://", StringComparison.Ordinal)) return url;
        var uri = new Uri(url);
        var user = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : "",
            MaxPoolSize = 20,
        };
        if (System.Web.HttpUtility.ParseQueryString(uri.Query)["sslmode"] is { } mode && Enum.TryParse<SslMode>(mode.Replace("-", ""), true, out var ssl)) builder.SslMode = ssl;
        return builder.ConnectionString;
    }
}
