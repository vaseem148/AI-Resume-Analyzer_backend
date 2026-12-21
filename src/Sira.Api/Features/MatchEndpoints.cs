using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Ai;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Web;
using Sira.Api.Work;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Rewriting;
using Sira.Core.Scoring;
using Sira.Core.Writing;

namespace Sira.Api.Features;

public sealed record MatchRequest(Guid CvId, Guid AdId);

/// <param name="Line">A line of the file, as in <see cref="MatchView.Origin"/>.</param>
public sealed record LineRequest(int Line);

public sealed record WordingRequest(int Line, EditKind Kind,
    [property: Required(ErrorMessage = "required"), PlainText, StringLength(400, MinimumLength = 2, ErrorMessage = "text.length")] string Text, bool Bullet = false);

/// <param name="Confirmed">The new facts, word for word as the check named them, that the owner of the CV says are true.</param>
public sealed record EditRequest(int Line, EditKind Kind,
    [property: Required(ErrorMessage = "required"), PlainText, StringLength(400, MinimumLength = 2, ErrorMessage = "text.length")] string Text,
    EditSource Source, bool Bullet = false, IReadOnlyList<string>? Confirmed = null);

public static class MatchEndpoints
{
    public const int MaxEdits = 40;

    public static void MapMatches(this IEndpointRouteBuilder app)
    {
        var matches = app.MapGroup("/api/matches").WithTags("Matches").RequireAuthorization();

        matches.MapPost("/", async Task<Results<Ok<MatchSummary>, ProblemHttpResult>> (MatchRequest body, CurrentUser me, Db db) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            // Locked, so that two clicks make one match and nobody changes the requirements in between.
            var ad = await db.JobAds.FromSql($"SELECT * FROM job_ads WHERE id = {body.AdId} FOR UPDATE").SingleOrDefaultAsync(a => a.OwnerId == me.Id && !a.IsHiring);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM cvs WHERE id = {body.CvId} FOR SHARE");
            var cv = await db.Cvs.Include(c => c.Reading).SingleOrDefaultAsync(c => c.Id == body.CvId && c.OwnerId == me.Id && c.HiringId == null);
            if (cv is null || ad is null) return Problems.NotFound();
            if (cv.Reading is null) return Problems.Of(409, "cv.notReady");
            if (ad.Requirements.Count == 0) return Problems.Of(409, "ad.nothing");
            if (await db.Matches.AsNoTracking().SingleOrDefaultAsync(m => m.CvId == cv.Id && m.JobAdId == ad.Id) is { } old) return TypedResults.Ok(Summary(old, ad));
            var match = Matching.NewMatch(cv, cv.Reading.Document, ad);
            db.Matches.Add(match);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return TypedResults.Ok(Summary(match, ad));
        }).WithSummary("Compares a CV with a job");

        matches.MapGet("/{id:guid}", async Task<Results<Ok<MatchView>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db, Claude claude) =>
            await FindAsync(db, me, id) is { } match ? TypedResults.Ok(Views.Of(match, false, claude.IsOn, true)) : Problems.NotFound())
            .WithSummary("The bill: every requirement with its points and the words that prove it");

        matches.MapDelete("/{id:guid}", async Task<Results<NoContent, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
            await db.Matches.Where(m => m.Id == id && m.Cv!.OwnerId == me.Id && m.Cv.HiringId == null).ExecuteDeleteAsync() == 1 ? TypedResults.NoContent() : Problems.NotFound());

        matches.MapGet("/{id:guid}/fairness", async Task<Results<Ok<List<FairnessRow>>, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
        {
            if (await FindAsync(db, me, id) is not { } match) return Problems.NotFound();
            var (cv, ad, document) = (match.Cv!, match.JobAd!, match.Cv!.Reading!.Document);
            List<Edit> edits = [.. match.Edits.OrderBy(e => e.CreatedAt).Select(e => e.ToEdit())];
            var now = Analysis.Run(document, edits, ad.Requirements, cv.AsOf);
            return TypedResults.Ok(Fairness.Check(document, edits, ad.Requirements, now, cv.AsOf));
        }).WithSummary("The same CV with the name, nationality, gender and age of other people, read and scored again");

        matches.MapPost("/{id:guid}/suggest", async Task<Results<Ok<Suggestions>, ProblemHttpResult, ValidationProblem>> (Guid id, LineRequest body, CurrentUser me, Db db, RewriteService service, CancellationToken stop) =>
        {
            if (await FindAsync(db, me, id) is not { } match) return Problems.NotFound();
            var desk = new Desk(match);
            if (desk.Paragraph(body.Line) is not { } paragraph) return Problems.Field("line", "line.unknown");
            var text = string.Join(' ', paragraph.Select(l => l.Text));
            var job = desk.Cv.Jobs.FirstOrDefault(j => body.Line >= j.FirstLine && body.Line <= j.LastLine);
            var wordings = await service.SuggestAsync(text, job?.Title, stop);
            return TypedResults.Ok(new Suggestions(text, wordings.By, wordings.Reason,
                [.. wordings.Texts.Select(t => desk.Check(new Edit(paragraph[0].Id, EditKind.Replace, t, paragraph[0].Bullet)))], RuleRewriter.Tips(text)));
        }).RequireRateLimiting(Limits.Writing).WithSummary("Other wordings for a line, each compared with the CV; what claims something new comes back marked");

        matches.MapPost("/{id:guid}/check", async Task<Results<Ok<CheckedWording>, ProblemHttpResult, ValidationProblem>> (Guid id, WordingRequest body, CurrentUser me, Db db) =>
        {
            if (await FindAsync(db, me, id) is not { } match) return Problems.NotFound();
            var desk = new Desk(match);
            return desk.Edit(body.Line, body.Kind, body.Text, body.Bullet) is { } edit ? TypedResults.Ok(desk.Check(edit)) : Problems.Field("line", "line.unknown");
        }).WithSummary("What a wording claims that is not in the CV, and the points it brings");

        matches.MapPost("/{id:guid}/edits", async Task<Results<Ok<MatchView>, ProblemHttpResult, ValidationProblem>> (Guid id, EditRequest body, CurrentUser me, Db db, Claude claude) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await LockAsync(db, id);
            if (await FindAsync(db, me, id) is not { } match) return Problems.NotFound();
            if (match.Edits.Count >= MaxEdits) return Problems.Of(409, "edits.full");
            var desk = new Desk(match);
            if (desk.Edit(body.Line, body.Kind, body.Text, body.Bullet) is not { } edit) return Problems.Field("line", "line.unknown");
            var facts = desk.Facts(edit);
            var confirmed = body.Source is EditSource.Own or EditSource.Fix ? (body.Confirmed ?? []).ToHashSet() : [];
            var open = facts.Where(f => !confirmed.Contains(f.Text)).ToList();
            // Decided here and not in the browser. A machine can never confirm a fact, only the owner of the CV can.
            if (open.Count > 0) return Problems.Of(422, "edit.newFacts", new Dictionary<string, object?> { ["facts"] = open });
            if (edit.Kind == EditKind.Replace && match.Edits.Find(e => e.Kind == EditKind.Replace && e.Line == edit.Line) is { } old)
            {
                match.Edits.Remove(old);
                await db.MatchEdits.Where(e => e.Id == old.Id).ExecuteDeleteAsync();
                db.Entry(old).State = EntityState.Detached;
            }
            // Added to the set and not to the list of the match: with its key already there, EF would take it for an old row.
            db.MatchEdits.Add(new MatchEdit
            {
                MatchId = id,
                Line = edit.Line,
                Kind = edit.Kind,
                Text = edit.Text,
                Bullet = edit.Bullet,
                Source = body.Source,
                Confirmed = [.. facts.Select(f => f.Text)],
            });
            return await SaveAsync(db, match, tx, claude);
        }).WithSummary("Puts a new wording into the CV of this match; new facts have to be confirmed one by one");

        matches.MapDelete("/{id:guid}/edits/{edit:guid}", async Task<Results<Ok<MatchView>, ProblemHttpResult>> (Guid id, Guid edit, CurrentUser me, Db db, Claude claude) =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await LockAsync(db, id);
            if (await FindAsync(db, me, id) is not { } match || match.Edits.Find(e => e.Id == edit) is not { } row) return Problems.NotFound();
            match.Edits.Remove(row);
            return await SaveAsync(db, match, tx, claude);
        }).WithSummary("Takes a change back");

        matches.MapGet("/{id:guid}/cv.docx", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (Guid id, CurrentUser me, Db db) =>
        {
            if (await FindAsync(db, me, id) is not { } match) return Problems.NotFound();
            var now = Matching.Analyse(match.Cv!, match.Cv!.Reading!.Document, match.JobAd!, match.Edits);
            return TypedResults.File(DocxExport.Write(now.Edited.Document, now.Cv), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "cv.docx");
        }).WithSummary("The CV with its changes as a clean Word file in one column");
    }

    private static MatchSummary Summary(Match m, JobAd ad) => new(m.Id, ad.Id, ad.Title, m.Total, m.FirstTotal, m.CreatedAt);

    /// <summary>Two edits at the same moment would each compute a total without the other.</summary>
    private static Task<int> LockAsync(Db db, Guid id) => db.Database.ExecuteSqlAsync($"SELECT 1 FROM matches WHERE id = {id} FOR UPDATE");

    private static async Task<Ok<MatchView>> SaveAsync(Db db, Match match, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, Claude claude)
    {
        Matching.Rescore(match, match.Cv!, match.Cv!.Reading!.Document, match.JobAd!);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return TypedResults.Ok(Views.Of(match, false, claude.IsOn, true));
    }

    private static Task<Match?> FindAsync(Db db, CurrentUser me, Guid id) => db.Matches.Include(m => m.Edits).Include(m => m.JobAd).Include(m => m.Cv!.Reading)
        .SingleOrDefaultAsync(m => m.Id == id && m.Cv!.OwnerId == me.Id && m.Cv.HiringId == null);

    /// <summary>A match with its CV laid out for changes.</summary>
    private sealed class Desk
    {
        private readonly Match _match;
        private readonly ReadDocument _document;
        private readonly List<Edit> _edits;

        public Desk(Match match)
        {
            _match = match;
            _document = match.Cv!.Reading!.Document;
            Cv = CvParser.Default.Parse(_document, match.Cv.AsOf);
            _edits = [.. match.Edits.OrderBy(e => e.CreatedAt).Select(e => e.ToEdit())];
        }

        /// <summary>The CV as it was uploaded. New facts are measured against this one, not against earlier changes.</summary>
        public Cv Cv { get; }

        public List<Line>? Paragraph(int line)
        {
            if (line < 0 || line >= _document.Lines.Count || _document.Lines[line].Hidden is not null || Cv.HeadingLines.Contains(line)) return null;
            return [.. _document.Lines.Where(l => l.Para == _document.Lines[line].Para)];
        }

        public Edit? Edit(int line, EditKind kind, string text, bool bullet)
        {
            if (!Enum.IsDefined(kind) || line < 0 || line >= _document.Lines.Count || _document.Lines[line].Hidden is not null) return null;
            var clean = string.Join(' ', Core.Text.Normal.Clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (clean.Length < 2) return null;
            if (kind == EditKind.Insert) return new Edit(line, kind, clean, bullet);
            return Paragraph(line) is { } paragraph ? new Edit(paragraph[0].Id, kind, clean, paragraph[0].Bullet) : null;
        }

        public List<NewFact> Facts(Edit edit) => FactChecker.For(_document, Cv, edit.Line).Check(edit.Text);

        public CheckedWording Check(Edit edit)
        {
            var others = _edits.Where(e => edit.Kind != EditKind.Replace || e.Kind != EditKind.Replace || e.Line != edit.Line);
            var total = Analysis.Run(_document, [.. others, edit], _match.JobAd!.Requirements, _match.Cv!.AsOf).Score.Total;
            return new CheckedWording(edit.Text, Facts(edit), total - _match.Total);
        }
    }
}
