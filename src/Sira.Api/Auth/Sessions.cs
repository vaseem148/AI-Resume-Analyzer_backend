using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Sira.Api.Data;

namespace Sira.Api.Auth;

public sealed record SignedIn(string AccessToken, int ExpiresIn, Person User);

public sealed record Person(Guid Id, string Name, Role Role, UserKind Kind, DateTime? ExpiresAt);

/// <summary>Access tokens for ten minutes in the memory of the page, refresh tokens in a cookie that scripts cannot read.</summary>
public sealed class Sessions(Db db, Settings settings, TimeProvider time)
{
    public const string Cookie = "sira_refresh";
    public static readonly TimeSpan AccessLife = TimeSpan.FromMinutes(10), RefreshLife = TimeSpan.FromDays(14);

    /// <summary>
    /// Two tabs that load at the same moment send the same refresh token twice. For this long that is not a theft.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<SignedIn> StartAsync(User user, HttpContext http)
    {
        var session = new Session { UserId = user.Id };
        db.Sessions.Add(session);
        var token = Issue(session.Id, user);
        await db.SaveChangesAsync();
        SetCookie(http, token);
        return Access(user, session.Id);
    }

    /// <returns>Null when the token is unknown, out of date, or used by two different people.</returns>
    public async Task<SignedIn?> RefreshAsync(HttpContext http)
    {
        if (http.Request.Cookies[Cookie] is not { Length: > 20 and < 200 } value) return null;
        var hash = Hash(value);
        await using var tx = await db.Database.BeginTransactionAsync();
        var token = await db.RefreshTokens.FromSql($"SELECT * FROM refresh_tokens WHERE hash = {hash} FOR UPDATE").SingleOrDefaultAsync();
        var session = token is null ? null : await db.Sessions.Include(s => s.User).SingleAsync(s => s.Id == token.SessionId);
        if (token is null || session is null || token.ExpiresAt < Now || !IsOpen(session))
        {
            http.Response.Cookies.Delete(Cookie, Options(null));
            return null;
        }
        if (token.UsedAt is { } used && Now - used > Grace)
        {
            // Somebody holds a copy. Nobody can say who is the thief, so both have to sign in again.
            session.EndedAt = Now;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            http.Response.Cookies.Delete(Cookie, Options(null));
            return null;
        }
        token.UsedAt ??= Now;
        var next = Issue(session.Id, session.User!);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        SetCookie(http, next);
        return Access(session.User!, session.Id);
    }

    public async Task EndAsync(HttpContext http)
    {
        if (http.Request.Cookies[Cookie] is { Length: > 20 and < 200 } value)
        {
            var hash = Hash(value);
            await db.Sessions.Where(s => s.EndedAt == null && db.RefreshTokens.Any(t => t.Hash == hash && t.SessionId == s.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedAt, Now));
        }
        if (http.User.FindFirstValue("sid") is { } sid && Guid.TryParse(sid, out var id))
        {
            await db.Sessions.Where(s => s.Id == id && s.EndedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedAt, Now));
        }
        http.Response.Cookies.Delete(Cookie, Options(null));
    }

    /// <summary>
    /// Asked for every request. A token that is still good for some minutes stops working the moment somebody signs out
    /// or an account is switched off.
    /// </summary>
    public async Task<User?> FindAsync(ClaimsPrincipal principal)
    {
        if (!Guid.TryParse(principal.FindFirstValue("sid"), out var id)) return null;
        var session = await db.Sessions.AsNoTracking().Include(s => s.User).SingleOrDefaultAsync(s => s.Id == id);
        return session is not null && IsOpen(session) ? session.User : null;
    }

    private bool IsOpen(Session session) =>
        session.EndedAt is null && session.User is { DisabledAt: null } user && (user.ExpiresAt is null || user.ExpiresAt > Now);

    private string Issue(Guid session, User user)
    {
        var value = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        var ends = Now + RefreshLife;
        if (user.ExpiresAt < ends) ends = user.ExpiresAt.Value;
        db.RefreshTokens.Add(new RefreshToken { Hash = Hash(value), SessionId = session, ExpiresAt = ends });
        return value;
    }

    private SignedIn Access(User user, Guid session)
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Issuer,
            Subject = new ClaimsIdentity([new Claim("sub", user.Id.ToString()), new Claim("sid", session.ToString())]),
            IssuedAt = Now,
            NotBefore = Now,
            Expires = Now + AccessLife,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(settings.JwtSecret), SecurityAlgorithms.HmacSha256),
        });
        return new SignedIn(token, (int)AccessLife.TotalSeconds, new Person(user.Id, user.Name, user.Role, user.Kind, user.ExpiresAt));
    }

    public const string Issuer = "sira";

    private static byte[] Hash(string value) => SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value));

    private void SetCookie(HttpContext http, string value) => http.Response.Cookies.Append(Cookie, value, Options(Now + RefreshLife));

    private CookieOptions Options(DateTime? expires) => new()
    {
        HttpOnly = true,
        Secure = settings.SecureCookies,
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        Expires = expires,
    };
}
