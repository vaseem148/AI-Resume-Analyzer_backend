using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sira.Api;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Features;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

[Collection(typeof(ApiCollection))]
public class AuthTests(SharedHost shared)
{
    private readonly Host _app = shared.App;

    public static TheoryData<string, bool> PasswordLengths => new()
    {
        { "1234567", false }, { "12345678", true },
        { new string('x', 128), true }, { new string('x', 129), false },
        // 128 letters with 256 bytes, and 8 pictures with 32: characters count, not bytes.
        { new string('ك', 128), true }, { new string('ك', 129), false },
        { string.Concat(Enumerable.Repeat("🔑", 8)), true }, { string.Concat(Enumerable.Repeat("🔑", 7)), false },
        { string.Concat(Enumerable.Repeat("🔑", 128)), true },
        // Seven letters, one of them written as two code points.
        { "abcdefe\u0301", false },
    };

    [Theory]
    [MemberData(nameof(PasswordLengths))]
    public async Task The_same_passwords_are_allowed_when_signing_up_and_signing_in(string password, bool allowed)
    {
        var visitor = _app.Visitor();
        var email = $"{Guid.NewGuid():N}@example.com";
        var up = await visitor.PostAsync("/api/auth/register", new { name = "Test Person", email, password, role = "candidate" });
        var @in = await visitor.LogInAsync(email, password);
        if (allowed)
        {
            await Answers.OkAsync<SignedIn>(up);
            await Answers.OkAsync<SignedIn>(@in);
        }
        else
        {
            foreach (var answer in new[] { up, @in })
            {
                var problem = await Answers.ProblemAsync(answer, HttpStatusCode.BadRequest, "request.invalid");
                Assert.Contains("password.length", problem.GetProperty("errors").ToString());
            }
        }
    }

    [Fact]
    public async Task One_password_typed_on_two_keyboards_is_the_same()
    {
        var visitor = _app.Visitor();
        var email = $"{Guid.NewGuid():N}@example.com";
        await Answers.OkAsync<SignedIn>(await visitor.PostAsync("/api/auth/register", new { name = "Test Person", email, password = "caf\u00e9 olé 12", role = "candidate" }));
        await Answers.OkAsync<SignedIn>(await visitor.LogInAsync(email, "cafe\u0301 ole\u0301 12"));
    }

    [Fact]
    public async Task Fifty_guesses_at_the_same_moment_count_as_fifty()
    {
        var owner = await _app.SignUpAsync();
        var thief = _app.Visitor();
        // Each from another address, so that only the limit of the account can stop them.
        var answers = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => thief.LogInAsync(owner.Email, $"wrong password {i}", Host.NewAddress())));
        Assert.Equal(LoginGate.PerAccount, answers.Count(a => a.StatusCode == HttpStatusCode.Unauthorized));
        Assert.Equal(50 - LoginGate.PerAccount, answers.Count(a => a.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.All(answers.Where(a => a.StatusCode == HttpStatusCode.TooManyRequests), a => Assert.True(a.Headers.RetryAfter?.Delta?.TotalSeconds is > 0 and <= 900));
        // The right one comes too late as well, otherwise the answer would tell which guess was right.
        await Answers.ProblemAsync(await thief.LogInAsync(owner.Email), HttpStatusCode.TooManyRequests, "auth.tooMany");
    }

    [Fact]
    public async Task One_address_cannot_try_many_accounts()
    {
        var thief = _app.Visitor();
        var answers = await Task.WhenAll(Enumerable.Range(0, 80).Select(i => thief.LogInAsync($"nobody{i}-{Guid.NewGuid():N}@example.com", "wrong password")));
        Assert.Equal(LoginGate.PerAddress, answers.Count(a => a.StatusCode == HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task A_right_password_costs_no_attempt()
    {
        var owner = await _app.SignUpAsync();
        for (var i = 0; i < LoginGate.PerAccount - 1; i++) await Answers.ProblemAsync(await owner.LogInAsync(password: "wrong password"), HttpStatusCode.Unauthorized, "auth.wrong");
        for (var i = 0; i < 5; i++) await Answers.OkAsync<SignedIn>(await owner.LogInAsync());
        await Answers.ProblemAsync(await owner.LogInAsync(password: "wrong password"), HttpStatusCode.Unauthorized, "auth.wrong");
        await Answers.ProblemAsync(await owner.LogInAsync(), HttpStatusCode.TooManyRequests, "auth.tooMany");
    }

    [Fact]
    public async Task Tabs_that_load_at_the_same_moment_all_stay_signed_in()
    {
        var owner = await _app.SignUpAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => owner.PostAsync("/api/auth/refresh")));
        foreach (var answer in answers)
        {
            var tab = _app.Visitor();
            await tab.SignedInAsync(answer);
            Assert.Equal(HttpStatusCode.OK, (await tab.GetAsync("/api/cvs")).StatusCode);
            await tab.SignedInAsync(await tab.PostAsync("/api/auth/refresh"));
        }
        Assert.Equal(8, answers.Select(Visitor.CookieOf).Distinct().Count());
    }

    [Fact]
    public async Task An_old_refresh_token_ends_the_session_for_both()
    {
        var owner = await _app.SignUpAsync();
        var thief = _app.Visitor();
        thief.Cookie = owner.Cookie;
        await owner.SignedInAsync(await owner.PostAsync("/api/auth/refresh"));
        await _app.WithDbAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE refresh_tokens SET used_at = used_at - interval '31 seconds' WHERE used_at IS NOT NULL AND session_id IN (SELECT s.id FROM sessions s JOIN users u ON u.id = s.user_id WHERE u.email = {owner.Email})"));
        await Answers.ProblemAsync(await thief.PostAsync("/api/auth/refresh"), HttpStatusCode.Unauthorized, "auth.ended");
        await Answers.ProblemAsync(await owner.PostAsync("/api/auth/refresh"), HttpStatusCode.Unauthorized, "auth.ended");
        await Answers.ProblemAsync(await owner.GetAsync("/api/cvs"), HttpStatusCode.Unauthorized, "auth.ended");
    }

    [Fact]
    public async Task Signing_out_ends_the_access_token_too_but_no_other_device()
    {
        var laptop = await _app.SignUpAsync();
        var phone = _app.Visitor();
        await phone.SignedInAsync(await phone.LogInAsync(laptop.Email));
        Assert.Equal(HttpStatusCode.NoContent, (await laptop.PostAsync("/api/auth/logout")).StatusCode);
        await Answers.ProblemAsync(await laptop.GetAsync("/api/cvs"), HttpStatusCode.Unauthorized, "auth.ended");
        await Answers.ProblemAsync(await laptop.PostAsync("/api/auth/refresh"), HttpStatusCode.Unauthorized, "auth.ended");
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/api/cvs")).StatusCode);
    }

    [Fact]
    public async Task Switching_an_account_off_ends_everything_at_once()
    {
        var owner = await _app.SignUpAsync();
        Assert.Equal(0, await _app.WithDbAsync(db => Commands.DisableAsync(db, owner.Email)));
        await Answers.ProblemAsync(await owner.GetAsync("/api/cvs"), HttpStatusCode.Unauthorized, "auth.ended");
        await Answers.ProblemAsync(await owner.PostAsync("/api/auth/refresh"), HttpStatusCode.Unauthorized, "auth.ended");
        await Answers.ProblemAsync(await owner.LogInAsync(), HttpStatusCode.Forbidden, "auth.disabled");
    }

    [Fact]
    public async Task The_cookie_is_out_of_reach_for_scripts_and_other_sites()
    {
        var owner = await _app.SignUpAsync();
        var cookie = (await owner.PostAsync("/api/auth/refresh")).Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/api/auth", cookie);
        // The secret itself is not in the database.
        Assert.Equal(0, await _app.WithDbAsync(db => db.RefreshTokens.CountAsync(t => t.Hash == System.Text.Encoding.UTF8.GetBytes(owner.Cookie!))));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not.a.token")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIiwic2lkIjoiMSIsImlzcyI6InNpcmEiLCJhdWQiOiJzaXJhIn0.")]
    public async Task Other_tokens_are_refused(string token)
    {
        var visitor = _app.Visitor();
        visitor.Token = token;
        await Answers.ProblemAsync(await visitor.GetAsync("/api/cvs"), HttpStatusCode.Unauthorized, "auth.ended");
    }

    [Fact]
    public async Task Everybody_who_uses_a_demo_account_has_a_desk_of_their_own()
    {
        var (a, b) = (_app.Visitor(), _app.Visitor());
        await a.SignedInAsync(await a.LogInAsync(Demo.Candidate, Demo.Password));
        await b.SignedInAsync(await b.LogInAsync(Demo.Candidate, Demo.Password));
        var mine = await a.ReadAsync<List<CvListItem>>("/api/cvs");
        Assert.Equal(2, mine.Count);
        Assert.All(mine, c => Assert.Single(c.Matches));
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync($"/api/cvs/{mine[0].Cv.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await a.DeleteAsync($"/api/cvs/{mine[0].Cv.Id}")).StatusCode);
        Assert.Equal(2, (await b.ReadAsync<List<CvListItem>>("/api/cvs")).Count);
    }

    [Fact]
    public async Task Addresses_are_taken_once_whatever_their_case()
    {
        var owner = await _app.SignUpAsync();
        var second = await _app.Visitor().PostAsync("/api/auth/register", new { name = "Test Person", email = owner.Email.ToUpperInvariant(), password = Visitor.Password, role = "candidate" });
        await Answers.ProblemAsync(second, HttpStatusCode.BadRequest, "request.invalid");
        var parallel = $"{Guid.NewGuid():N}@example.com";
        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => _app.Visitor().PostAsync("/api/auth/register", new { name = "Test Person", email = parallel, password = Visitor.Password, role = "candidate" })));
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
        Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Deleting_the_account_leaves_nothing_behind()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/me")).StatusCode);
        await Answers.ProblemAsync(await owner.GetAsync($"/api/matches/{match.Id}"), HttpStatusCode.Unauthorized, "auth.ended");
        Assert.Equal((0, 0, 0), await _app.WithDbAsync(async db => (await db.Users.CountAsync(u => u.Email == owner.Email), await db.Matches.CountAsync(m => m.Id == match.Id), await db.JobAds.CountAsync(a => a.Id == match.AdId))));
    }

    [Theory]
    [InlineData("""{"email":"a@example.com"}""")]
    [InlineData("""{"email":null,"password":null}""")]
    [InlineData("""{"email":"a\u0000@example.com","password":"12345678"}""")]
    [InlineData("""{"email":["a"],"password":{}}""")]
    [InlineData("""{"email":""")]
    [InlineData("null")]
    [InlineData("")]
    public async Task A_broken_request_is_a_400(string body)
    {
        var answer = await _app.Visitor().SendAsync(HttpMethod.Post, "/api/auth/login", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        await Answers.ProblemAsync(answer, HttpStatusCode.BadRequest, "request.invalid");
    }

    [Fact]
    public async Task Every_answer_carries_the_security_headers()
    {
        foreach (var path in new[] { "/api/health", "/api/cvs", "/nowhere" })
        {
            var headers = (await _app.Visitor().GetAsync(path)).Headers;
            Assert.Equal("nosniff", headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", headers.GetValues("X-Frame-Options").Single());
            Assert.Contains("default-src 'none'", headers.GetValues("Content-Security-Policy").Single());
        }
        await Answers.ProblemAsync(await _app.Visitor().GetAsync("/nowhere"), HttpStatusCode.NotFound, "notFound");
    }
}
