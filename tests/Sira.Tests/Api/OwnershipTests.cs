using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sira.Api;
using Sira.Api.Data;
using Sira.Api.Features;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

/// <summary>What belongs to somebody else looks the same as what does not exist.</summary>
[Collection(typeof(ApiCollection))]
public class OwnershipTests(SharedHost shared)
{
    private readonly Host _app = shared.App;

    /// <summary>
    /// Every address of the API, also those that are added later. The 401 matters: it is what makes the web app fetch a
    /// new token when the old one has run out.
    /// </summary>
    [Fact]
    public async Task Without_a_session_every_address_but_the_samples_answers_401()
    {
        var gone = await _app.SignUpAsync(Role.Recruiter);
        Assert.Equal(HttpStatusCode.NoContent, (await gone.PostAsync("/api/auth/logout")).StatusCode);
        var paths = JsonDocument.Parse(await Commands.OpenApiTextAsync(_app.Services)).RootElement.GetProperty("paths");
        var asked = 0;
        foreach (var path in paths.EnumerateObject().Where(p => !p.Name.StartsWith("/api/auth/", StringComparison.Ordinal) && p.Name is not ("/api/samples" or "/api/skills")))
        {
            var address = Regex.Replace(path.Name, @"\{\w+\}", Guid.NewGuid().ToString());
            foreach (var method in path.Value.EnumerateObject().Select(m => m.Name))
            {
                foreach (var visitor in new[] { _app.Visitor(), gone })
                {
                    var answer = method == "post" && address.EndsWith("/cvs", StringComparison.Ordinal)
                        ? await visitor.UploadAsync([1, 2, 3], path: address)
                        : await visitor.SendAsync(new HttpMethod(method), address, method is "post" or "put" or "patch" ? JsonContent.Create(new { }) : null);
                    Assert.True(answer.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path.Name} answered {(int)answer.StatusCode}");
                    asked++;
                }
            }
        }
        Assert.True(asked > 40, $"Only {asked} were asked.");
    }

    [Fact]
    public async Task Nobody_reaches_the_things_of_another_candidate()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        var line = view.Document.Lines.First(l => l.Bullet).Id;
        var after = await Answers.OkAsync<MatchView>(await owner.PostAsync($"/api/matches/{match.Id}/edits", new { line, kind = "replace", text = view.Document.Lines[line].Text, source = "own", confirmed = Array.Empty<string>() }));
        var cv = view.Cv.Id;
        var requests = new (HttpMethod Method, string Path, object? Body)[]
        {
            (HttpMethod.Get, $"/api/cvs/{cv}", null), (HttpMethod.Get, $"/api/cvs/{cv}/page.pdf", null), (HttpMethod.Patch, $"/api/cvs/{cv}", new { days = 1 }),
            (HttpMethod.Delete, $"/api/cvs/{cv}", null), (HttpMethod.Get, $"/api/ads/{match.AdId}", null),
            (HttpMethod.Put, $"/api/ads/{match.AdId}/requirements", new { requirements = view.Ad.Requirements }),
            (HttpMethod.Post, "/api/matches", new { cvId = cv, adId = match.AdId }), (HttpMethod.Get, $"/api/matches/{match.Id}", null),
            (HttpMethod.Get, $"/api/matches/{match.Id}/fairness", null), (HttpMethod.Post, $"/api/matches/{match.Id}/suggest", new { line }),
            (HttpMethod.Post, $"/api/matches/{match.Id}/check", new { line, kind = "replace", text = "anything" }),
            (HttpMethod.Post, $"/api/matches/{match.Id}/edits", new { line, kind = "replace", text = "anything", source = "own" }),
            (HttpMethod.Delete, $"/api/matches/{match.Id}/edits/{after.Edits[0].Id}", null), (HttpMethod.Get, $"/api/matches/{match.Id}/cv.docx", null),
            (HttpMethod.Delete, $"/api/matches/{match.Id}", null),
        };
        var stranger = await _app.SignUpAsync();
        var nobody = _app.Visitor();
        foreach (var (method, path, body) in requests)
        {
            HttpContent? Content() => body is null ? null : System.Net.Http.Json.JsonContent.Create(body, options: Host.Json);
            await Answers.ProblemAsync(await stranger.SendAsync(method, path, Content()), HttpStatusCode.NotFound, "notFound");
            await Answers.ProblemAsync(await nobody.SendAsync(method, path, Content()), HttpStatusCode.Unauthorized, "auth.ended");
        }
        Assert.Equal(after.Score.Total, (await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}")).Score.Total);
        // An own CV with the job of somebody else does not work either.
        var own = await stranger.SampleMatchAsync("nurse");
        var ownCv = (await stranger.ReadAsync<MatchView>($"/api/matches/{own.Id}")).Cv.Id;
        await Answers.ProblemAsync(await stranger.PostAsync("/api/matches", new { cvId = ownCv, adId = match.AdId }), HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task Nobody_reaches_the_applicants_of_another_recruiter()
    {
        var owner = await _app.SignUpAsync(Role.Recruiter);
        var hiring = await Answers.OkAsync<HiringView>(await owner.PostAsync("/api/hirings", new { text = Catalogue.Ads[0].Text }));
        var id = hiring.Hiring.Id;
        var cv = await Answers.OkAsync<CvSummary>(await owner.UploadAsync(People.File(300_001), path: $"/api/hirings/{id}/cvs"));
        var ranking = await Answers.UntilAsync(() => owner.ReadAsync<Ranking>($"/api/hirings/{id}/ranking"), r => r.Rows.Count == 1);
        var match = ranking.Rows[0].MatchId;
        var stranger = await _app.SignUpAsync(Role.Recruiter);
        var candidate = await _app.SignUpAsync();
        foreach (var path in new[] { $"/api/hirings/{id}", $"/api/hirings/{id}/ranking?blind=false", $"/api/hirings/{id}/candidates/{match}?blind=false", $"/api/hirings/{id}/candidates/{match}/page.pdf?blind=false", $"/api/cvs/{cv.Id}", $"/api/matches/{match}", $"/api/ads/{id}" })
        {
            await Answers.ProblemAsync(await stranger.GetAsync(path), HttpStatusCode.NotFound, "notFound");
            if (path.StartsWith("/api/hirings", StringComparison.Ordinal)) await Answers.ProblemAsync(await candidate.GetAsync(path), HttpStatusCode.Forbidden, "auth.role");
        }
        await Answers.ProblemAsync(await stranger.UploadAsync(People.File(300_001), path: $"/api/hirings/{id}/cvs"), HttpStatusCode.NotFound, "notFound");
        await Answers.ProblemAsync(await stranger.PostAsync($"/api/hirings/{id}/samples"), HttpStatusCode.NotFound, "notFound");
        await Answers.ProblemAsync(await stranger.DeleteAsync($"/api/hirings/{id}/cvs/{cv.Id}"), HttpStatusCode.NotFound, "notFound");
        await Answers.ProblemAsync(await stranger.DeleteAsync($"/api/hirings/{id}"), HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task The_shared_example_can_be_seen_and_not_changed()
    {
        var recruiter = await _app.SignUpAsync(Role.Recruiter);
        var example = (await recruiter.ReadAsync<List<HiringSummary>>("/api/hirings")).Single(h => h.Shared);
        Assert.Equal(40, example.Cvs);
        var ranking = await recruiter.ReadAsync<Ranking>($"/api/hirings/{example.Id}/ranking");
        Assert.Equal(40, ranking.Rows.Count);
        await Answers.ProblemAsync(await recruiter.DeleteAsync($"/api/hirings/{example.Id}"), HttpStatusCode.NotFound, "notFound");
        await Answers.ProblemAsync(await recruiter.DeleteAsync($"/api/hirings/{example.Id}/cvs/{ranking.Rows[0].Cv.Id}"), HttpStatusCode.NotFound, "notFound");
        await Answers.ProblemAsync(await recruiter.PostAsync($"/api/hirings/{example.Id}/samples"), HttpStatusCode.NotFound, "notFound");
        var ad = (await recruiter.ReadAsync<HiringView>($"/api/hirings/{example.Id}")).Ad;
        await Answers.ProblemAsync(await recruiter.PutAsync($"/api/ads/{example.Id}/requirements", new { requirements = ad.Requirements.Take(1) }), HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task A_guest_can_try_the_samples_and_nothing_else()
    {
        var guest = _app.Visitor();
        await guest.SignedInAsync(await guest.PostAsync("/api/auth/guest"));
        var match = await guest.SampleMatchAsync("nurse");
        Assert.InRange(match.Total, 1, 1000);
        await Answers.ProblemAsync(await guest.UploadAsync(People.File(300_001)), HttpStatusCode.Forbidden, "guest.upload");
        await Answers.ProblemAsync(await guest.GetAsync("/api/hirings"), HttpStatusCode.Forbidden, "auth.role");
    }
}
