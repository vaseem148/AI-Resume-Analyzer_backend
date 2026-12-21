using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Sira.Api.Auth;

namespace Sira.Api.Web;

/// <summary>Limits per address or per user. Wrong passwords are counted apart, in the database (<see cref="LoginGate"/>).</summary>
public static class Limits
{
    public const string Account = "account", Guest = "guest", Refresh = "refresh", Upload = "upload", Writing = "writing";

    public static void Add(IServiceCollection services) => services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = async (context, stop) =>
        {
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)) context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString();
            await Problems.Of(StatusCodes.Status429TooManyRequests, "request.tooMany").ExecuteAsync(context.HttpContext);
        };
        ByAddress(options, Account, 120);
        ByAddress(options, Guest, 30);
        ByAddress(options, Refresh, 240);
        ByUser(options, Upload, 90);
        ByUser(options, Writing, 60);
    });

    private static void ByAddress(RateLimiterOptions options, string name, int perMinute) => options.AddPolicy(name, http =>
        RateLimitPartition.GetTokenBucketLimiter($"{name}:{http.Connection.RemoteIpAddress}", _ => Bucket(perMinute)));

    private static void ByUser(RateLimiterOptions options, string name, int perMinute) => options.AddPolicy(name, http =>
        RateLimitPartition.GetTokenBucketLimiter($"{name}:{http.User.FindFirst("sub")?.Value ?? http.Connection.RemoteIpAddress?.ToString()}", _ => Bucket(perMinute)));

    private static TokenBucketRateLimiterOptions Bucket(int perMinute) =>
        new() { TokenLimit = perMinute, TokensPerPeriod = Math.Max(1, perMinute / 6), ReplenishmentPeriod = TimeSpan.FromSeconds(10), QueueLimit = 0 };
}
