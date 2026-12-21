using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sira.Api.Data;
using Sira.Api.Features;
using Sira.Core.Reading;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

[Collection(typeof(ApiCollection))]
public class HiringTests(SharedHost shared)
{
    private readonly Host _app = shared.App;

    [Fact]
    public async Task A_blind_page_does_not_say_who_it_is_anywhere_in_the_answer()
    {
        var recruiter = await _app.SignUpAsync(Role.Recruiter);
        var id = (await recruiter.ReadAsync<List<HiringSummary>>("/api/hirings")).Single(h => h.Shared).Id;
        var open = await recruiter.ReadAsync<Ranking>($"/api/hirings/{id}/ranking?blind=false");
        var blind = await (await recruiter.GetAsync($"/api/hirings/{id}/ranking")).Content.ReadAsStringAsync();
        Assert.Equal(40, open.Rows.Count);
        Assert.All(open.Rows, r => Assert.DoesNotContain(r.Label!, blind));
        // The order is the same: blind or not, the score never knew the names.
        Assert.Equal(open.Rows.Select(r => r.MatchId), (await recruiter.ReadAsync<Ranking>($"/api/hirings/{id}/ranking")).Rows.Select(r => r.MatchId));
        foreach (var row in open.Rows)
        {
            var path = $"/api/hirings/{id}/candidates/{row.MatchId}";
            var seen = await recruiter.ReadAsync<MatchView>($"{path}?blind=false");
            var all = JsonDocument.Parse(await (await recruiter.GetAsync(path)).Content.ReadAsStringAsync()).RootElement;
            // The advertisement may well contain a word that is also somebody's name.
            var hidden = string.Concat(new[] { "cv", "document", "parsed", "edits", "fixes" }.Select(p => all.GetProperty(p).GetRawText()));
            var page = CvReader.Read(await (await recruiter.GetAsync($"{path}/page.pdf")).Content.ReadAsByteArrayAsync()).Document;
            Assert.Empty(page.Pictures);
            foreach (var text in new[] { hidden, string.Join('\n', page.Lines.Select(l => l.Text)) })
            {
                foreach (var part in row.Label!.Split(' ').Where(p => p.Length > 2)) Assert.DoesNotMatch($@"(?i)\b{Regex.Escape(part)}\b", text);
                Assert.DoesNotContain(seen.Parsed.Contact.Email!, text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(row.Cv.FileName!, text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotMatch(@"(?i)\bnationality:|\bmarital status\b|\bgender:|\+971", text);
            }
            Assert.Contains("\"personal\":[]", hidden);
        }
    }

    [Fact]
    public async Task Files_that_arrive_together_get_different_numbers_and_a_place_in_the_ranking()
    {
        var recruiter = await _app.SignUpAsync(Role.Recruiter);
        var id = (await Answers.OkAsync<HiringView>(await recruiter.PostAsync("/api/hirings", new { text = Catalogue.Ads.First(a => a.Id == "backend").Text }))).Hiring.Id;
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => recruiter.UploadAsync(People.File(300_020 + i), path: $"/api/hirings/{id}/cvs")));
        var numbers = new List<int>();
        foreach (var answer in answers) numbers.Add((await Answers.OkAsync<CvSummary>(answer)).Number);
        Assert.Equal(Enumerable.Range(1, 12), numbers.Order());
        var ranking = await Answers.UntilAsync(() => recruiter.ReadAsync<Ranking>($"/api/hirings/{id}/ranking"), r => r.Rows.Count == 12);
        Assert.Equal(ranking.Rows.OrderByDescending(r => r.Total).Select(r => r.Total), ranking.Rows.Select(r => r.Total));
        Assert.All(ranking.Rows, r => Assert.Equal(r.Total, r.Bill.Sum(b => b.Earned)));

        // Other requirements: every total is made again, and the bills fit to them.
        var ad = (await recruiter.ReadAsync<HiringView>($"/api/hirings/{id}")).Ad;
        await Answers.OkAsync<AdView>(await recruiter.PutAsync($"/api/ads/{id}/requirements", new { requirements = ad.Requirements.Skip(1) }));
        var again = await Answers.UntilAsync(() => recruiter.ReadAsync<Ranking>($"/api/hirings/{id}/ranking"), r => r.Rows.All(x => x.Bill.Count == ad.Requirements.Count - 1));
        Assert.All(again.Rows, r => Assert.Equal((r.Total, 1000), (r.Bill.Sum(b => b.Earned), r.Bill.Sum(b => b.Available))));

        Assert.Equal(HttpStatusCode.NoContent, (await recruiter.PostAsync($"/api/hirings/{id}/samples")).StatusCode);
        Assert.Equal(52, (await recruiter.ReadAsync<HiringView>($"/api/hirings/{id}")).Hiring.Cvs);
        Assert.Equal(HttpStatusCode.NoContent, (await recruiter.PostAsync($"/api/hirings/{id}/samples")).StatusCode);
        await Answers.ProblemAsync(await recruiter.PostAsync($"/api/hirings/{id}/samples"), HttpStatusCode.Conflict, "quota.cvs");
        Assert.Equal(HttpStatusCode.NoContent, (await recruiter.DeleteAsync($"/api/hirings/{id}")).StatusCode);
        await Answers.ProblemAsync(await recruiter.GetAsync($"/api/hirings/{id}/ranking"), HttpStatusCode.NotFound, "notFound");
    }
}
