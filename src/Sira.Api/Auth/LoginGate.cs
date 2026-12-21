using System.Net;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Data;

namespace Sira.Api.Auth;

/// <summary>
/// Counts attempts to sign in. An attempt is paid for before the password is looked at and given back when it was
/// right. Counting afterwards would let a thousand guesses pass that arrive in the same moment.
/// </summary>
public sealed class LoginGate(Db db)
{
    public const int PerAccount = 10, PerAddress = 60;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <returns>Seconds to wait, or null when the attempt may go on.</returns>
    public async Task<int?> TakeAsync(string account, IPAddress? address)
    {
        foreach (var (key, limit) in Keys(account, address))
        {
            // One statement: the row is locked while it is counted, so parallel attempts get different numbers.
            var row = await db.LoginAttempts.FromSql(
                $"""
                INSERT INTO login_attempts (key, count, window_ends) VALUES ({key}, 1, now() + {Window})
                ON CONFLICT (key) DO UPDATE SET
                    count = CASE WHEN login_attempts.window_ends < now() THEN 1 ELSE login_attempts.count + 1 END,
                    window_ends = CASE WHEN login_attempts.window_ends < now() THEN now() + {Window} ELSE login_attempts.window_ends END
                RETURNING key, count, window_ends
                """).AsNoTracking().ToListAsync();
            if (row[0].Count > limit) return Math.Max(1, (int)(row[0].WindowEnds - DateTime.UtcNow).TotalSeconds);
        }
        return null;
    }

    public async Task GiveBackAsync(string account, IPAddress? address)
    {
        foreach (var (key, _) in Keys(account, address))
        {
            await db.LoginAttempts.Where(a => a.Key == key && a.Count > 0).ExecuteUpdateAsync(s => s.SetProperty(a => a.Count, a => a.Count - 1));
        }
    }

    /// <summary>
    /// The demo accounts have a password that everybody knows. Locking them for all because of one visitor would be the
    /// real attack, so they are counted per address only.
    /// </summary>
    private static IEnumerable<(string Key, int Limit)> Keys(string account, IPAddress? address)
    {
        yield return ($"ip:{address}", PerAddress);
        if (!account.EndsWith(Demo.Domain, StringComparison.Ordinal)) yield return ($"account:{account}", PerAccount);
    }
}
