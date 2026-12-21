using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sira.Api.Data;
using Sira.Api.Web;

namespace Sira.Api.Auth;

public sealed record RegisterRequest(
    [property: Required(ErrorMessage = "required"), PlainText, StringLength(80, MinimumLength = 2, ErrorMessage = "name.length")] string Name,
    [property: Required(ErrorMessage = "required"), PlainText, StringLength(254, ErrorMessage = "email.invalid"), EmailAddress(ErrorMessage = "email.invalid")] string Email,
    [property: Required(ErrorMessage = "required"), PlainText, PasswordLength] string Password,
    Role Role);

public sealed record LoginRequest(
    [property: Required(ErrorMessage = "required"), PlainText, StringLength(254, ErrorMessage = "email.invalid"), EmailAddress(ErrorMessage = "email.invalid")] string Email,
    [property: Required(ErrorMessage = "required"), PlainText, PasswordLength] string Password);

public static class AuthEndpoints
{
    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapPost("/register", async Task<IResult> (RegisterRequest body, Db db, Sessions sessions, HttpContext http) =>
        {
            var email = body.Email.Trim().ToLowerInvariant();
            if (email.EndsWith(Demo.Domain, StringComparison.Ordinal)) return Problems.Field("email", "email.taken");
            var user = new User { Name = body.Name.Trim(), Email = email, Role = body.Role, PasswordHash = await Passwords.HashAsync(body.Password) };
            db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Problems.Field("email", "email.taken");
            }
            return Results.Ok(await sessions.StartAsync(user, http));
        }).RequireRateLimiting(Limits.Account).Produces<SignedIn>().ProducesValidationProblem();

        auth.MapPost("/login", async Task<IResult> (LoginRequest body, Db db, LoginGate gate, Sessions sessions, Demo demo, HttpContext http) =>
        {
            var email = body.Email.Trim().ToLowerInvariant();
            var address = http.Connection.RemoteIpAddress;
            if (await gate.TakeAsync(email, address) is { } wait)
            {
                http.Response.Headers.RetryAfter = wait.ToString();
                return Problems.Of(StatusCodes.Status429TooManyRequests, "auth.tooMany");
            }
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email);
            if (!await Passwords.VerifyAsync(body.Password, user?.PasswordHash)) return Problems.Of(StatusCodes.Status401Unauthorized, "auth.wrong");
            await gate.GiveBackAsync(email, address);
            if (user!.DisabledAt is not null) return Problems.Of(StatusCodes.Status403Forbidden, "auth.disabled");
            if (user.Kind == UserKind.Demo) user = await demo.VisitAsync(user);
            return Results.Ok(await sessions.StartAsync(user, http));
        }).RequireRateLimiting(Limits.Account).Produces<SignedIn>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403).ProducesProblem(429);

        auth.MapPost("/guest", async (Demo demo, Sessions sessions, HttpContext http) =>
            Results.Ok(await sessions.StartAsync(await demo.GuestAsync(), http)))
            .RequireRateLimiting(Limits.Guest).Produces<SignedIn>().ProducesProblem(429)
            .WithSummary("Starts a visit without an account, for the sample CVs");

        auth.MapPost("/refresh", async Task<IResult> (Sessions sessions, HttpContext http) =>
            await sessions.RefreshAsync(http) is { } signedIn ? Results.Ok(signedIn) : Problems.Of(StatusCodes.Status401Unauthorized, "auth.ended"))
            .RequireRateLimiting(Limits.Refresh).Produces<SignedIn>().ProducesProblem(401);

        auth.MapPost("/logout", async (Sessions sessions, HttpContext http) =>
        {
            await sessions.EndAsync(http);
            return Results.NoContent();
        }).Produces(204);

        app.MapDelete("/api/me", async (CurrentUser me, Db db, Sessions sessions, HttpContext http) =>
        {
            await sessions.EndAsync(http);
            await db.Users.Where(u => u.Id == me.Id).ExecuteDeleteAsync();
            return Results.NoContent();
        }).RequireAuthorization().WithTags("Auth").Produces(204).WithSummary("Deletes the account with all files, texts and results");
    }
}
