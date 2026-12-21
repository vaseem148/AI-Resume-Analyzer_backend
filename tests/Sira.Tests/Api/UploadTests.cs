using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sira.Api.Data;
using Sira.Api.Features;
using Sira.Api.Work;
using Sira.Core.Reading;
using Sira.Core.Writing;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

[Collection(typeof(ApiCollection))]
public class UploadTests(SharedHost shared)
{
    private readonly Host _app = shared.App;

    [Theory]
    [InlineData("backend", FileKind.Pdf)]
    [InlineData("accountant", FileKind.Docx)]
    public async Task A_file_is_read_in_the_background_and_shown_as_pages(string sample, FileKind kind)
    {
        var owner = await _app.SignUpAsync();
        var cv = await owner.UploadAndWaitAsync(Catalogue.File(sample, People.Today), "../../folder\\my\u202e cv.any");
        Assert.Equal((CvStatus.Ready, kind, "my cv.any"), (cv.Cv.Status, cv.Cv.Kind, cv.Cv.FileName));
        Assert.Equal(Catalogue.Cvs.First(c => c.Id == sample).Name, cv.Parsed!.Contact.Name);
        Assert.NotEmpty(cv.Findings);
        var page = await owner.GetAsync($"/api/cvs/{cv.Cv.Id}/page.pdf");
        Assert.Equal("application/pdf", page.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString((await page.Content.ReadAsByteArrayAsync())[..5]));
    }

    [Fact]
    public async Task What_is_no_cv_is_refused_with_a_reason()
    {
        var owner = await _app.SignUpAsync();
        async Task RefusedAsync(byte[] file, string name, string code)
        {
            var problem = await Answers.ProblemAsync(await owner.UploadAsync(file, name), HttpStatusCode.BadRequest, "request.invalid");
            Assert.Equal(code, problem.GetProperty("errors").GetProperty("file")[0].GetString());
        }

        await RefusedAsync(Encoding.UTF8.GetBytes("<html><script>alert(1)</script>"), "cv.pdf", "file.type");
        await RefusedAsync([0x4D, 0x5A, 0x90, 0], "cv.docx", "file.type");
        await RefusedAsync([], "cv.pdf", "file.empty");
        await RefusedAsync([.. "%PDF-1.7"u8, .. new byte[FileCheck.MaxBytes]], "cv.pdf", "file.size");
        var huge = await owner.UploadAsync(new byte[FileCheck.MaxBytes * 2]);
        Assert.True(huge.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge, huge.StatusCode.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsync("/api/cvs/sample", new { sample = "nobody" })).StatusCode);
    }

    /// <summary>Two hundred damaged files through the whole way: upload, table, worker, page.</summary>
    [Fact]
    public async Task Damaged_files_get_a_clear_answer_and_never_a_500()
    {
        var random = new Random(4);
        var originals = Catalogue.Cvs.Select(c => Catalogue.File(c.Id, People.Today)).ToList();
        var ready = 0;
        for (var round = 0; round < 4; round++)
        {
            var owner = await _app.SignUpAsync(Role.Recruiter);
            var hiring = (await Answers.OkAsync<HiringView>(await owner.PostAsync("/api/hirings", new { text = Catalogue.Ads[0].Text }))).Hiring.Id;
            for (var i = 0; i < 50; i++)
            {
                var answer = await owner.UploadAsync(Damage.Mutate(originals[i % originals.Count], random), path: $"/api/hirings/{hiring}/cvs");
                Assert.True(answer.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest, $"{answer.StatusCode} for file {i}");
            }
            var ranking = await Answers.UntilAsync(() => owner.ReadAsync<Ranking>($"/api/hirings/{hiring}/ranking"), r => r.Others.All(c => c.Status == CvStatus.Failed));
            Assert.All(ranking.Others, c => Assert.StartsWith("file.", c.Error));
            ready += ranking.Rows.Count;
        }
        Assert.InRange(ready, 20, 199);
    }

    [Fact]
    public async Task The_desk_is_full_at_twenty_also_when_thirty_come_at_once()
    {
        var owner = await _app.SignUpAsync();
        var file = People.File(300_003);
        var answers = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => owner.UploadAsync(file)));
        Assert.Equal(CvEndpoints.MaxCvs, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        await Answers.ProblemAsync(answers.First(a => a.StatusCode != HttpStatusCode.OK), HttpStatusCode.Conflict, "quota.cvs");
        Assert.Equal(CvEndpoints.MaxCvs, (await owner.ReadAsync<List<CvListItem>>("/api/cvs")).Count);
    }

    [Fact]
    public async Task A_deleted_cv_is_gone_with_its_file_text_and_results()
    {
        var owner = await _app.SignUpAsync();
        var match = await owner.SampleMatchAsync();
        var cv = (await owner.ReadAsync<MatchView>($"/api/matches/{match.Id}")).Cv.Id;
        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync($"/api/cvs/{cv}")).StatusCode);
        Assert.Equal((0, 0, 0, 0), await LeftAsync(cv));
        await Answers.ProblemAsync(await owner.GetAsync($"/api/cvs/{cv}"), HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task On_its_day_a_cv_disappears_by_itself()
    {
        var owner = await _app.SignUpAsync();
        var cv = (await owner.UploadAndWaitAsync(People.File(300_004))).Cv;
        Assert.InRange((cv.DeleteAt!.Value - DateTime.UtcNow).TotalDays, 6.9, 7.1);
        var changed = await Answers.OkAsync<CvSummary>(await owner.PatchAsync($"/api/cvs/{cv.Id}", new { days = 1 }));
        Assert.InRange((changed.DeleteAt!.Value - DateTime.UtcNow).TotalDays, 0.9, 1.1);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PatchAsync($"/api/cvs/{cv.Id}", new { days = 3650 })).StatusCode);
        await _app.WithDbAsync(db => db.Cvs.Where(c => c.Id == cv.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.DeleteAt, DateTime.UtcNow.AddSeconds(-1))));
        await _app.WithDbAsync(Cleaner.CleanAsync);
        Assert.Equal((0, 0, 0, 0), await LeftAsync(cv.Id));
    }

    [Fact]
    public async Task Nothing_of_a_cv_is_ever_logged()
    {
        var canvas = new PdfCanvas(Typeface.Sans);
        canvas.Text("Xanthippe Canaryword", 50, 60, 20, true, Rgb.Black);
        canvas.Text("canaryword@example.com", 50, 80, 10, false, Rgb.Black);
        canvas.Text("Experience", 50, 110, 14, true, Rgb.Black);
        canvas.Text("Cook, Canaryword Hotel, Jan 2020 - Present", 50, 130, 10, false, Rgb.Black);
        canvas.Text("Cooked canaryword for 20 guests", 50, 145, 10, false, Rgb.Black);
        var file = canvas.Build();
        var owner = await _app.SignUpAsync();
        var cv = await owner.UploadAndWaitAsync(file, "canaryword.pdf");
        Assert.Equal("Xanthippe Canaryword", cv.Parsed!.Contact.Name);
        var ad = await Answers.OkAsync<AdView>(await owner.PostAsync("/api/ads", new { text = "Canaryword cook\nRequirements\n- 3 years of experience in cooking\n- Fluent English" }));
        var match = await Answers.OkAsync<MatchSummary>(await owner.PostAsync("/api/matches", new { cvId = cv.Cv.Id, adId = ad.Id }));
        var line = cv.Document!.Lines[^1].Id;
        await owner.PostAsync($"/api/matches/{match.Id}/suggest", new { line });
        await owner.PostAsync($"/api/matches/{match.Id}/edits", new { line, kind = "replace", text = "Canaryword cooked for 90 guests", source = "own" });
        for (var i = 0; i < 20; i++) await owner.UploadAsync(Damage.Mutate(file, new Random(i)), "canaryword.pdf");
        await owner.LogInAsync(password: "canaryword password");
        await Task.Delay(500);
        Assert.NotEmpty(_app.Log.Lines);
        Assert.DoesNotContain(_app.Log.Lines, l => l.Contains("canaryword", StringComparison.OrdinalIgnoreCase));
    }

    private Task<(int, int, int, int)> LeftAsync(Guid cv) => _app.WithDbAsync(async db => (await db.Cvs.CountAsync(c => c.Id == cv),
        await db.CvFiles.CountAsync(f => f.CvId == cv), await db.CvReadings.CountAsync(r => r.CvId == cv), await db.Matches.CountAsync(m => m.CvId == cv)));
}
