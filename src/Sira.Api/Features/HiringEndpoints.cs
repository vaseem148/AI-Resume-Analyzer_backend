using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Ai;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Web;
using Sira.Api.Work;
using Sira.Core.Parsing;
using Sira.Core.Writing;

namespace Sira.Api.Features;

public static class HiringEndpoints
{
    public const int MaxApplicants = 100, MaxHirings = 10;

    public static void MapHirings(this IEndpointRouteBuilder app)
    {
        var hirings = app.MapGroup("/api/hirings").WithTags("Hiring").RequireAuthorization(Policies.Recruiter);

        hirings.MapGet("/", async (CurrentUser me, Db db) => await Summaries(db, Visible(db, me)).ToListAsync());

        hirings.MapPost("/", async Task<Results<Ok<HiringView>, ProblemHttpResult, ValidationProblem>> (AdRequest body, CurrentUser me, Db db, AdService service, CancellationToken stop) =>
        {
            if (await db.JobAds.CountAsync(a => a.OwnerId == me.Id && a.IsHiring, stop) >= MaxHirings) return Problems.Of(409, "quota.ads");
            var ad = await AdEndpoints.CreateAsync(body.Text, true, me, db, service, stop);
            return ad is null ? Problems.Of(409, "quota.ads") : TypedResults.Ok(new HiringView(await Summaries(db, db.JobAds.Where(a => a.Id == ad.Id)).SingleAsync(stop), AdView.Of(ad)));
        }).RequireRateLimiting(Limits.Writing);

        hirings.MapGet("/{id:guid}", async Task<Results<Ok<HiringView>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
        {
            var ad = await Visible(db, me).AsNoTracking().SingleOrDefaultAsync(a => a.Id == id);
            return ad is null ? Problems.NotFound() : TypedResults.Ok(new HiringView(await Summaries(db, Visible(db, me).Where(a => a.Id == id)).SingleAsync(), AdView.Of(ad)));
        });

        hirings.MapDelete("/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
            await Own(db, me).Where(a => a.Id == id).ExecuteDeleteAsync() == 1 ? TypedResults.NoContent() : Problems.NotFound())
            .WithSummary("Deletes the job with all CVs at once");

        hirings.MapPost("/{id:guid}/cvs", async Task<Results<Ok<CvSummary>, ProblemHttpResult, ValidationProblem>> (Guid id, IFormFile file, CurrentUser me, Db db, WorkQueue queue) =>
        {
            var (bytes, kind, error) = await Uploads.TakeAsync(file);
            if (error is not null) return Problems.Field("file", error);
            await using var tx = await db.Database.BeginTransactionAsync();
            // The lock on the job makes the numbers follow each other, also when ten files arrive together.
            if (await LockAsync(db, me, id) is not { } next) return Problems.NotFound();
            if (next > MaxApplicants) return Problems.Of(409, "quota.cvs");
            var cv = Uploads.Row(me, file.FileName, bytes, kind, id, next);
            db.Cvs.Add(cv);
            await db.SaveChangesAsync();
            await queue.AddAsync(WorkKind.ReadCv, cv.Id);
            await tx.CommitAsync();
            WorkQueue.Ring();
            return TypedResults.Ok(CvSummary.Of(cv));
        }).DisableAntiforgery().RequireRateLimiting(Limits.Upload);

        hirings.MapPost("/{id:guid}/samples", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, CurrentUser me, Db db, Demo demo) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            if (await LockAsync(db, me, id) is not { } next) return Problems.NotFound();
            if (next + Demo.Applicants - 1 > MaxApplicants) return Problems.Of(409, "quota.cvs");
            var ad = await db.JobAds.SingleAsync(a => a.Id == id);
            await demo.AddApplicantsAsync(ad, Privacy.DeleteAt((int)Privacy.DefaultLife.TotalDays, me.ExpiresAt), next - 1);
            await tx.CommitAsync();
            return TypedResults.NoContent();
        }).RequireRateLimiting(Limits.Writing).WithSummary("Adds forty made up applicants");

        hirings.MapGet("/{id:guid}/ranking", async Task<Results<Ok<Ranking>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db, bool blind = true) =>
        {
            if (!await Visible(db, me).AnyAsync(a => a.Id == id)) return Problems.NotFound();
            var matches = await db.Matches.AsNoTracking().Include(m => m.Cv!.Reading).Where(m => m.JobAdId == id && m.Cv!.HiringId == id)
                .OrderByDescending(m => m.Total).ThenBy(m => m.Cv!.Number).ToListAsync();
            var others = await db.Cvs.AsNoTracking().Where(c => c.HiringId == id && c.Status != CvStatus.Ready).OrderBy(c => c.Number).ToListAsync();
            var rows = new List<RankingRow>();
            foreach (var match in matches)
            {
                var parsed = CvParser.Default.Parse(match.Cv!.Reading!.Document, match.Cv.AsOf);
                // People with the same total share a rank.
                var rank = rows.Count > 0 && rows[^1].Total == match.Total ? rows[^1].Rank : rows.Count + 1;
                rows.Add(new RankingRow(match.Id, rank, CvSummary.Of(match.Cv, blind), blind ? null : parsed.Contact.Name, Views.Headline(parsed), parsed.Months, match.Total, match.Bill));
            }
            return TypedResults.Ok(new Ranking(blind, rows, [.. others.Select(c => CvSummary.Of(c, blind))]));
        }).WithSummary("Everybody in order of points. Blind unless one asks otherwise: names are then not in the response");

        hirings.MapGet("/{id:guid}/candidates/{match:guid}", async Task<Results<Ok<MatchView>, ProblemHttpResult>> (Guid id, Guid match, CurrentUser me, Db db, Claude claude, bool blind = true) =>
            await FindAsync(db, me, id, match) is { } found ? TypedResults.Ok(Views.Of(found, blind, claude.IsOn, false)) : Problems.NotFound());

        hirings.MapGet("/{id:guid}/candidates/{match:guid}/page.pdf", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, Guid match, CurrentUser me, Db db, bool blind = true) =>
        {
            if (await FindAsync(db, me, id, match) is not { } found) return Problems.NotFound();
            if (blind)
            {
                var document = found.Cv!.Reading!.Document;
                return TypedResults.File(BlindCopy.Draw(document, CvParser.Default.Parse(document, found.Cv.AsOf)), "application/pdf");
            }
            var file = await db.CvFiles.AsNoTracking().SingleAsync(f => f.CvId == found.CvId);
            return TypedResults.File(file.View ?? file.Original, "application/pdf");
        }).WithSummary("The pages; blind ones are set again without the words and pictures that say who it is");

        hirings.MapDelete("/{id:guid}/cvs/{cv:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, Guid cv, CurrentUser me, Db db) =>
            await db.Cvs.Where(c => c.Id == cv && c.HiringId == id && c.OwnerId == me.Id && c.DeleteAt != null).ExecuteDeleteAsync() == 1 ? TypedResults.NoContent() : Problems.NotFound());
    }

    /// <summary>The own ones, and the shared example.</summary>
    private static IQueryable<JobAd> Visible(Db db, CurrentUser me) => db.JobAds.Where(a => a.IsHiring && (a.OwnerId == me.Id || a.Shared));

    private static IQueryable<JobAd> Own(Db db, CurrentUser me) => db.JobAds.Where(a => a.IsHiring && a.OwnerId == me.Id && !a.Shared);

    private static IQueryable<HiringSummary> Summaries(Db db, IQueryable<JobAd> ads) => ads.AsNoTracking().OrderBy(a => a.Shared).ThenByDescending(a => a.CreatedAt)
        .Select(a => new HiringSummary(a.Id, a.Title, a.Shared, db.Cvs.Count(c => c.HiringId == a.Id), db.Cvs.Count(c => c.HiringId == a.Id && c.Status == CvStatus.Queued),
            db.Cvs.Count(c => c.HiringId == a.Id && c.Status == CvStatus.Failed), db.Matches.Where(m => m.JobAdId == a.Id).Max(m => (int?)m.Total) ?? 0, a.CreatedAt, a.DeleteAt));

    /// <returns>The next free number, or null when the job is not one's own.</returns>
    private static async Task<int?> LockAsync(Db db, CurrentUser me, Guid id)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM job_ads WHERE id = {id} FOR UPDATE");
        if (!await Own(db, me).AnyAsync(a => a.Id == id)) return null;
        return (await db.Cvs.Where(c => c.HiringId == id).MaxAsync(c => (int?)c.Number) ?? 0) + 1;
    }

    private static async Task<Match?> FindAsync(Db db, CurrentUser me, Guid hiring, Guid match)
    {
        if (!await Visible(db, me).AnyAsync(a => a.Id == hiring)) return null;
        return await db.Matches.AsNoTracking().Include(m => m.Edits).Include(m => m.JobAd).Include(m => m.Cv!.Reading)
            .SingleOrDefaultAsync(m => m.Id == match && m.JobAdId == hiring && m.Cv!.HiringId == hiring);
    }
}
