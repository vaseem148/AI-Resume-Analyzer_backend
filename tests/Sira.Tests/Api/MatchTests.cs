using System.Net;
using System.Text;
using Sira.Api.Features;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

[Collection(typeof(ApiCollection))]
public class MatchTests(SharedHost shared)
{
    private readonly Host _app = shared.App;

    private static object Wording(MatchView view, string text, string source, params string[] confirmed) =>
        new { line = view.Document.Lines.First(l => l.Bullet).Id, kind = "replace", text, source, confirmed };

    [Fact]
    public async Task The_total_is_the_sum_of_the_bill()
    {
        var owner = await _app.SignUpAsync();
        foreach (var sample in new[] { "backend", "accountant", "nurse" })
        {
            var match = await owner.SampleMatchAsync(sample);
            var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
            Assert.Equal(Score.Full, view.Score.Lines.Sum(l => l.Available));
            Assert.Equal(view.Score.Total, view.Score.Lines.Sum(l => l.Earned));
            Assert.Equal(match.Total, view.Score.Total);
            Assert.All(view.Score.Lines, l => Assert.Equal(l.Earned > 0, l.Evidence is not null));
            Assert.All(await owner.ReadAsync<List<FairnessRow>>($"/api/matches/{match.Id}/fairness"), r => Assert.True(r.Same));
        }
    }

    [Fact]
    public async Task Only_the_owner_can_vouch_for_a_new_fact()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        var path = $"/api/matches/{match.Id}/edits";
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        const string text = "Built 47 services with Kubernetes at Fabrikam";
        // Not from a machine, not even when the request says that it was confirmed.
        foreach (var source in new[] { "claude", "rules" })
        {
            var refused = await Answers.ProblemAsync(await owner.PostAsync(path, Wording(view, text, source, "47", "Kubernetes", "Fabrikam")), HttpStatusCode.UnprocessableEntity, "edit.newFacts");
            Assert.Contains("Fabrikam", refused.GetProperty("facts").ToString());
        }
        var open = await Answers.ProblemAsync(await owner.PostAsync(path, Wording(view, text, "own")), HttpStatusCode.UnprocessableEntity, "edit.newFacts");
        var facts = open.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("text").GetString()!).ToArray();
        Assert.Superset(new HashSet<string> { "47", "Fabrikam" }, facts.ToHashSet());
        await Answers.ProblemAsync(await owner.PostAsync(path, Wording(view, text, "own", facts[1..])), HttpStatusCode.UnprocessableEntity, "edit.newFacts");
        var after = await Answers.OkAsync<MatchView>(await owner.PostAsync(path, Wording(view, text, "own", facts)));
        Assert.Contains(after.Document.Lines, l => l.Text == text);
        Assert.Equal(facts, after.Edits.Single().Confirmed);
        var back = await Answers.OkAsync<MatchView>(await owner.DeleteAsync($"{path}/{after.Edits[0].Id}"));
        Assert.Equal((view.Score.Total, view.Document.Lines.Count), (back.Score.Total, back.Document.Lines.Count));
    }

    [Fact]
    public async Task The_points_that_a_fix_promises_are_the_points_that_it_brings()
    {
        var owner = await _app.SignUpAsync();
        foreach (var sample in new[] { "backend", "marketer", "accountant" })
        {
            var match = await owner.SampleMatchAsync(sample);
            var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
            Assert.Equal(view.Fixes.OrderByDescending(f => f.Gain).Select(f => f.Gain), view.Fixes.Select(f => f.Gain));
            foreach (var fix in view.Fixes.Where(f => f.Edit is not null && !f.Edit.Text.Contains('…')))
            {
                var after = await Answers.OkAsync<MatchView>(await owner.PostAsync($"/api/matches/{match.Id}/edits",
                    new { line = fix.Edit!.Line, kind = fix.Edit.Kind, text = fix.Edit.Text, bullet = fix.Edit.Bullet, source = "fix", confirmed = fix.Facts.Select(f => f.Text) }));
                Assert.Equal(view.Score.Total + fix.Gain, after.Score.Total);
                await Answers.OkAsync<MatchView>(await owner.DeleteAsync($"/api/matches/{match.Id}/edits/{after.Edits[0].Id}"));
            }
        }
    }

    [Fact]
    public async Task Changes_at_the_same_moment_all_count()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        var lines = view.Document.Lines.Where(l => l.Bullet).Select(l => l.Id).Take(6).ToList();
        var answers = await Task.WhenAll(lines.Select(line => owner.PostAsync($"/api/matches/{match.Id}/edits", new { line, kind = "replace", text = "Kept records", source = "own" })));
        foreach (var answer in answers) await Answers.OkAsync<MatchView>(answer);
        var after = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        Assert.Equal(lines.Count, after.Edits.Count);
        // The stored total is the one that all changes together give.
        Assert.Equal(after.Score.Total, (await owner.ReadAsync<List<CvListItem>>("/api/cvs")).Single().Matches.Single().Total);
        // The same line twice at once is one change and no crash.
        var same = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => owner.PostAsync($"/api/matches/{match.Id}/edits", new { line = lines[0], kind = "replace", text = "Kept all records", source = "own" })));
        Assert.All(same, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal(lines.Count, (await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}")).Edits.Count);
    }

    [Fact]
    public async Task Two_clicks_make_one_match()
    {
        var owner = await _app.SignUpAsync();
        var first = await owner.SampleMatchAsync();
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{first.Id}");
        await owner.DeleteAsync($"/api/matches/{first.Id}");
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => owner.PostAsync("/api/matches", new { cvId = view.Cv.Id, adId = view.Ad.Id })));
        var ids = new HashSet<Guid>();
        foreach (var answer in answers) ids.Add((await Answers.OkAsync<MatchSummary>(answer)).Id);
        Assert.Single(ids);
    }

    [Fact]
    public async Task The_word_file_contains_the_changes_and_no_personal_details()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync("accountant");
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        await Answers.OkAsync<MatchView>(await owner.PostAsync($"/api/matches/{match.Id}/edits", Wording(view, "Kept the records in order", "own")));
        var file = await (await owner.GetAsync($"/api/matches/{match.Id}/cv.docx")).Content.ReadAsByteArrayAsync();
        var read = CvReader.Read(file).Document;
        Assert.Equal(FileKind.Docx, read.Kind);
        Assert.Contains(read.Lines, l => l.Text == "Kept the records in order");
        Assert.Contains(read.Lines, l => l.Text.Contains(view.Parsed.Contact.Name, StringComparison.Ordinal));
        Assert.DoesNotContain(read.Lines, l => l.Text.Contains("Nationality", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Corrected_requirements_change_the_score()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        var view = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        var proven = view.Score.Lines.First(l => l.Strength == Strength.Proven).Requirement;
        await Answers.OkAsync<AdView>(await owner.PutAsync($"/api/ads/{match.AdId}/requirements", new { requirements = new[] { proven } }));
        var after = await Answers.UntilAsync(async () => (await owner.ReadAsync<List<CvListItem>>("/api/cvs")).Single().Matches.Single(), m => m.Total != match.Total);
        var now = await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}");
        Assert.Equal((now.Score.Total, now.Score.Total), (after.Total, after.FirstTotal));
        Assert.Single(now.Score.Lines);
    }

    [Theory]
    [InlineData("""{"requirements":[]}""")]
    [InlineData("""{"requirements":null}""")]
    [InlineData("""{"requirements":[null]}""")]
    [InlineData("""{"requirements":[{"kind":"skill","need":"must","skills":null}]}""")]
    [InlineData("""{"requirements":[{"kind":"skill","need":"must","skills":[null]}]}""")]
    [InlineData("""{"requirements":[{"kind":"skill","need":"must","skills":["no-such-skill"]}]}""")]
    [InlineData("""{"requirements":[{"kind":"skill","need":"must","terms":["a\u0000b"]}]}""")]
    [InlineData("""{"requirements":[{"kind":"skill","need":"must"}]}""")]
    [InlineData("""{"requirements":[{"kind":"magic","need":"must"}]}""")]
    [InlineData("""{"requirements":[{"kind":7,"need":1}]}""")]
    [InlineData("""{"requirements":[{"kind":"language","need":"must","language":"xx"}]}""")]
    [InlineData("""{"requirements":[{"kind":"experience","need":"must","years":999}]}""")]
    public async Task Broken_requirements_are_a_400(string body)
    {
        var owner = await _app.SignUpAsync();
        var ad = await Answers.OkAsync<AdView>(await owner.PostAsync("/api/ads", new { text = "Cook\nRequirements\n- 3 years of experience in cooking" }));
        var answer = await owner.SendAsync(HttpMethod.Put, $"/api/ads/{ad.Id}/requirements", new StringContent(body, Encoding.UTF8, "application/json"));
        await Answers.ProblemAsync(answer, HttpStatusCode.BadRequest, "request.invalid");
    }

    [Fact]
    public async Task Texts_have_limits()
    {
        var owner = await _app.SignUpAsync();
        foreach (var text in new[] { "", "short", new string('x', 20_001), "a job with \0 in the middle of its text" })
        {
            await Answers.ProblemAsync(await owner.PostAsync("/api/ads", new { text }), HttpStatusCode.BadRequest, "request.invalid");
        }
        var match = await owner.SampleMatchAsync();
        foreach (var line in new[] { -1, 100_000 })
        {
            await Answers.ProblemAsync(await owner.PostAsync($"/api/matches/{match.Id}/suggest", new { line }), HttpStatusCode.BadRequest, "request.invalid");
            await Answers.ProblemAsync(await owner.PostAsync($"/api/matches/{match.Id}/edits", new { line, kind = "insert", text = "Kept records", source = "own" }), HttpStatusCode.BadRequest, "request.invalid");
        }
    }
}
