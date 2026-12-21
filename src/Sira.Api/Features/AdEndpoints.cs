using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Ai;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Web;
using Sira.Api.Work;
using Sira.Core.Parsing;
using Sira.Core.Scoring;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Api.Features;

public sealed record AdRequest([property: Required(ErrorMessage = "required"), PlainText, StringLength(20_000, MinimumLength = 30, ErrorMessage = "ad.length")] string Text);

public sealed record RequirementsRequest([property: Required(ErrorMessage = "required")] IReadOnlyList<Requirement> Requirements);

public static class AdEndpoints
{
    public const int MaxAds = 60;

    public static void MapAds(this IEndpointRouteBuilder app)
    {
        var ads = app.MapGroup("/api/ads").WithTags("Jobs").RequireAuthorization();

        ads.MapPost("/", async Task<Results<Ok<AdView>, ProblemHttpResult, ValidationProblem>> (AdRequest body, CurrentUser me, Db db, AdService service, CancellationToken stop) =>
            await CreateAsync(body.Text, false, me, db, service, stop) is { } ad ? TypedResults.Ok(AdView.Of(ad)) : Problems.Of(409, "quota.ads"))
            .RequireRateLimiting(Limits.Writing).WithSummary("Reads a job advertisement: what it asks for, and what Sira leaves out");

        ads.MapGet("/{id:guid}", async Task<Results<Ok<AdView>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
            await db.JobAds.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && a.OwnerId == me.Id) is { } ad ? TypedResults.Ok(AdView.Of(ad)) : Problems.NotFound());

        ads.MapPut("/{id:guid}/requirements", async Task<Results<Ok<AdView>, ProblemHttpResult, ValidationProblem>> (Guid id, RequirementsRequest body, CurrentUser me, Db db, WorkQueue queue) =>
        {
            if (body.Requirements.Count is 0 or > JobReading.MaxRequirements) return Problems.Field("requirements", "requirements.count");
            if (!body.Requirements.All(r => r is not null && IsValid(r))) return Problems.Field("requirements", "requirements.invalid");
            await using var tx = await db.Database.BeginTransactionAsync();
            var ad = await db.JobAds.FromSql($"SELECT * FROM job_ads WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(a => a.OwnerId == me.Id);
            if (ad is null) return Problems.NotFound();
            if (ad.Shared) return Problems.Of(403, "shared.readOnly");
            ad.Requirements = JobReading.Tidy(body.Requirements);
            await db.SaveChangesAsync();
            // Every score that was made with the old list is made again before anybody trusts it.
            await queue.AddAsync(WorkKind.ScoreHiring, ad.Id);
            await tx.CommitAsync();
            WorkQueue.Ring();
            return TypedResults.Ok(AdView.Of(ad));
        }).WithSummary("Corrects the list: must or nice, years, what is missing or wrong");
    }

    /// <returns>Null when there is no room for another one.</returns>
    public static async Task<JobAd?> CreateAsync(string text, bool hiring, CurrentUser me, Db db, AdService service, CancellationToken stop)
    {
        if (await db.JobAds.CountAsync(a => a.OwnerId == me.Id, stop) >= MaxAds) return null;
        var (reading, by) = await service.ReadAsync(text, stop);
        var ad = new JobAd
        {
            OwnerId = me.Id,
            Title = reading.Title.Length > 0 ? reading.Title : "–",
            Text = text,
            Requirements = reading.Requirements,
            LeftOut = reading.LeftOut,
            ReadBy = by,
            IsHiring = hiring,
            DeleteAt = Privacy.DeleteAt(30, me.ExpiresAt),
        };
        db.JobAds.Add(ad);
        await db.SaveChangesAsync(stop);
        return ad;
    }

    private static bool IsValid(Requirement r) =>
        Enum.IsDefined(r.Kind) && Enum.IsDefined(r.Need) && (r.Years is null or (>= 1 and <= 25))
        && r.Terms.Append(r.Quote).Concat(r.Fields).Concat(r.Skills).All(t => t is not null && PlainTextAttribute.Allows(t))
        && r.Quote.Length <= 400 && r.Skills.Count <= 12 && r.Skills.All(s => SkillGraph.Default.Find(s) is not null)
        && r.Terms.Count <= 8 && r.Terms.All(t => t.Length is >= 2 and <= 60 && Tokenizer.Tokenize(t).Count > 0)
        && r.Fields.Count <= 6 && r.Fields.All(f => f.Length <= 40)
        && r.Kind switch
        {
            RequirementKind.Skill => r.Skills.Count + r.Terms.Count > 0,
            RequirementKind.Language => r.Language is { } l && Words.LanguageCodes.Contains(l) && Enum.IsDefined(r.Level),
            RequirementKind.Degree => Enum.IsDefined(r.Degree),
            RequirementKind.Experience => r.Years is not null,
            _ => true,
        };
}
