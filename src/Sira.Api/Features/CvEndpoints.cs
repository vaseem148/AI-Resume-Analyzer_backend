using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Web;
using Sira.Api.Work;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Skills;
using Sira.Samples;

namespace Sira.Api.Features;

public sealed record SampleRequest([property: Required(ErrorMessage = "required"), PlainText, StringLength(40, ErrorMessage = "sample.unknown")] string Sample);

/// <param name="Days">1, 7 or 30.</param>
public sealed record KeepRequest(int Days);

public static class CvEndpoints
{
    public const int MaxCvs = 20;

    public static void MapCvs(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/samples", () => Catalogue.Cvs.Select(c =>
        {
            var ad = Catalogue.Ads.First(a => a.Id == c.Ad);
            return new SampleView(c.Id, c.Name, c.Headline, c.Trait, c.Kind, c.Arabic, ad.Title, ad.Text);
        }).ToList()).WithTags("Samples").WithSummary("The sample CVs, each with a job that it can be compared with");

        app.MapGet("/api/skills", (string? q) =>
        {
            var wanted = (q ?? "").Trim();
            if (wanted.Length is 0 or > 60) return new Dictionary<string, SkillName>();
            return SkillGraph.Default.All
                .Where(s => s.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase) || s.Arabic.Contains(wanted, StringComparison.Ordinal) || SkillGraph.Default.Lookup(wanted)?.Id == s.Id)
                .OrderBy(s => !s.Name.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)).ThenBy(s => s.Name.Length).Take(8)
                .ToDictionary(s => s.Id, s => new SkillName(s.Name, s.Arabic, s.Category));
        }).WithTags("Samples").WithSummary("Looks up skills by name, in both languages");

        var cvs = app.MapGroup("/api/cvs").WithTags("CVs").RequireAuthorization();

        cvs.MapGet("/", async (CurrentUser me, Db db) =>
        {
            var rows = await db.Cvs.AsNoTracking().Include(c => c.Reading).Where(c => c.OwnerId == me.Id && c.HiringId == null).OrderByDescending(c => c.CreatedAt).ToListAsync();
            var matches = await SummariesAsync(db, m => m.Cv!.OwnerId == me.Id && m.Cv.HiringId == null);
            return rows.Select(c =>
            {
                var parsed = c.Reading is null ? null : CvParser.Default.Parse(c.Reading.Document, c.AsOf);
                return new CvListItem(CvSummary.Of(c), parsed?.Contact.Name, parsed is null ? null : Views.Headline(parsed), [.. matches[c.Id]]);
            }).ToList();
        });

        cvs.MapPost("/", async Task<Results<Ok<CvSummary>, ProblemHttpResult, ValidationProblem>> (IFormFile file, CurrentUser me, Db db, WorkQueue queue) =>
        {
            if (me.Kind == UserKind.Guest) return Problems.Of(403, "guest.upload");
            var (bytes, kind, error) = await Uploads.TakeAsync(file);
            if (error is not null) return Problems.Field("file", error);
            await using var tx = await db.Database.BeginTransactionAsync();
            if (!await HasRoomAsync(db, me.Id)) return Problems.Of(409, "quota.cvs");
            var cv = Uploads.Row(me, file.FileName, bytes, kind, null, 0);
            db.Cvs.Add(cv);
            await db.SaveChangesAsync();
            await queue.AddAsync(WorkKind.ReadCv, cv.Id);
            await tx.CommitAsync();
            WorkQueue.Ring();
            return TypedResults.Ok(CvSummary.Of(cv));
        }).DisableAntiforgery().RequireRateLimiting(Limits.Upload).WithSummary("Uploads a PDF or DOCX of at most 4 MB; reading happens in the background");

        cvs.MapPost("/sample", async Task<Results<Ok<CvSummary>, ProblemHttpResult, ValidationProblem>> (SampleRequest body, CurrentUser me, Db db) =>
        {
            if (Catalogue.Cvs.All(c => c.Id != body.Sample)) return Problems.Field("sample", "sample.unknown");
            await using var tx = await db.Database.BeginTransactionAsync();
            var room = await HasRoomAsync(db, me.Id);
            var old = await db.Cvs.AsNoTracking().Where(c => c.OwnerId == me.Id && c.SampleId == body.Sample && c.HiringId == null).OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync();
            if (old is not null) return TypedResults.Ok(CvSummary.Of(old));
            if (!room) return Problems.Of(409, "quota.cvs");
            var cv = Demo.NewSampleCv(await db.Users.SingleAsync(u => u.Id == me.Id), body.Sample);
            db.Add(cv);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return TypedResults.Ok(CvSummary.Of(cv));
        }).RequireRateLimiting(Limits.Upload).WithSummary("Puts one of the sample CVs on the desk");

        cvs.MapGet("/{id:guid}", async Task<Results<Ok<CvDetail>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
        {
            var cv = await db.Cvs.AsNoTracking().Include(c => c.Reading).SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == me.Id && c.HiringId == null);
            if (cv is null) return Problems.NotFound();
            if (cv.Reading is null) return TypedResults.Ok(new CvDetail(CvSummary.Of(cv), null, null, [], new Dictionary<string, SkillName>(), []));
            var document = cv.Reading.Document;
            var parsed = CvParser.Default.Parse(document, cv.AsOf);
            var findings = document.Findings.Concat(ContentFindings.Find(document, parsed)).OrderByDescending(f => f.Severity).ToList();
            return TypedResults.Ok(new CvDetail(CvSummary.Of(cv), document, parsed, findings, SkillNames.For([], parsed), [.. (await SummariesAsync(db, m => m.CvId == id))[id]]));
        }).WithSummary("What the machine sees: text, structure and findings, with positions");

        cvs.MapGet("/{id:guid}/page.pdf", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
        {
            var file = await db.CvFiles.AsNoTracking().SingleOrDefaultAsync(f => f.CvId == id && db.Cvs.Any(c => c.Id == id && c.OwnerId == me.Id && c.Status == CvStatus.Ready));
            return file is null ? Problems.NotFound() : TypedResults.File(file.View ?? file.Original, "application/pdf");
        }).WithSummary("The pages: a PDF as it was uploaded, a Word file as Sira set it");

        cvs.MapPatch("/{id:guid}", async Task<Results<Ok<CvSummary>, ProblemHttpResult, ValidationProblem>> (Guid id, KeepRequest body, CurrentUser me, Db db) =>
        {
            if (!Privacy.Choices.Contains(body.Days)) return Problems.Field("days", "days.choice");
            var cv = await db.Cvs.SingleOrDefaultAsync(c => c.Id == id && c.OwnerId == me.Id && c.DeleteAt != null);
            if (cv is null) return Problems.NotFound();
            cv.DeleteAt = Privacy.DeleteAt(body.Days, me.ExpiresAt);
            await db.SaveChangesAsync();
            return TypedResults.Ok(CvSummary.Of(cv));
        }).WithSummary("Changes the day on which the file is deleted");

        cvs.MapDelete("/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
            await db.Cvs.Where(c => c.Id == id && c.OwnerId == me.Id && c.DeleteAt != null).ExecuteDeleteAsync() == 1
                ? TypedResults.NoContent() : Problems.NotFound()).WithSummary("Deletes the file, the text and all results at once");
    }

    /// <summary>The lock on the owner makes uploads that arrive together count one after the other.</summary>
    private static async Task<bool> HasRoomAsync(Db db, Guid owner)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {owner} FOR UPDATE");
        return await db.Cvs.CountAsync(c => c.OwnerId == owner && c.HiringId == null) < MaxCvs;
    }

    private static async Task<ILookup<Guid, MatchSummary>> SummariesAsync(Db db, System.Linq.Expressions.Expression<Func<Match, bool>> which) =>
        (await db.Matches.AsNoTracking().Where(which).OrderByDescending(m => m.CreatedAt)
            .Select(m => new { m.CvId, Summary = new MatchSummary(m.Id, m.JobAdId, m.JobAd!.Title, m.Total, m.FirstTotal, m.CreatedAt) }).ToListAsync())
        .ToLookup(m => m.CvId, m => m.Summary);
}

public static class Uploads
{
    /// <summary>The cheap checks, before anything is stored: the size, and the kind by content and not by name.</summary>
    public static async Task<(byte[] Bytes, FileKind Kind, string? Error)> TakeAsync(IFormFile file)
    {
        if (file.Length > FileCheck.MaxBytes) return ([], default, "file.size");
        using var memory = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memory);
        var bytes = memory.ToArray();
        try
        {
            return (bytes, FileCheck.Detect(bytes), null);
        }
        catch (UnreadableFileException e)
        {
            return ([], default, e.Code);
        }
    }

    public static CvRow Row(CurrentUser me, string name, byte[] bytes, FileKind kind, Guid? hiring, int number)
    {
        var id = Guid.CreateVersion7();
        return new CvRow
        {
            Id = id,
            OwnerId = me.Id,
            HiringId = hiring,
            Number = number,
            FileName = SafeName(name),
            Kind = kind,
            DeleteAt = Privacy.DeleteAt((int)Privacy.DefaultLife.TotalDays, me.ExpiresAt),
            File = new CvFile { CvId = id, Original = bytes },
        };
    }

    private static string SafeName(string name)
    {
        var last = name.Split('/', '\\')[^1];
        var clean = new string([.. last.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)]).Trim();
        return clean.Length switch { 0 => "CV", > 120 => clean[..60] + "…" + clean[^40..], _ => clean };
    }
}
