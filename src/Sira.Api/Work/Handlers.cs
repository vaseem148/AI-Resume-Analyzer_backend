using Microsoft.EntityFrameworkCore;
using Sira.Api.Data;
using Sira.Core.Reading;
using Sira.Core.Scoring;

namespace Sira.Api.Work;

/// <summary>What the workers do.</summary>
public sealed class Handlers(Db db, WorkQueue queue, IFileReader reader, ILogger<Handlers> log)
{
    /// <returns>False when there was nothing to do.</returns>
    public async Task<bool> RunOneAsync(CancellationToken stop, TimeSpan? lease = null)
    {
        if (await queue.ClaimAsync(lease) is not { } item) return false;
        try
        {
            await RunAsync(item, stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            // Only the type: messages of a parser can quote the text that it was reading.
            log.LogError("Work item {Id} ({Kind}) failed in attempt {Attempt}: {Error}", item.Id, item.Kind, item.Attempts, e.GetType().Name);
            await queue.ReturnAsync(item);
        }
        return true;
    }

    public Task RunAsync(WorkItem item, CancellationToken stop) => item.Kind switch
    {
        WorkKind.ReadCv => ReadCvAsync(item, stop),
        WorkKind.ScoreHiring => ScoreHiringAsync(item),
        _ => throw new InvalidOperationException($"Unknown work {item.Kind}."),
    };

    private async Task ReadCvAsync(WorkItem item, CancellationToken stop)
    {
        var bytes = await db.CvFiles.Where(f => f.CvId == item.SubjectId).Select(f => f.Original).SingleOrDefaultAsync(stop);
        // A file that has brought down its reader twice is not tried for ever.
        var result = bytes is null ? null : item.Attempts > WorkQueue.MaxAttempts ? new FileResult(null, null, "file.heavy") : await reader.ReadAsync(bytes, stop);

        await using var tx = await db.Database.BeginTransactionAsync(stop);
        if (!await queue.CompleteAsync(item)) return;
        // Deleted while it was read: there is nothing to keep.
        if (result is not null && await db.Cvs.SingleOrDefaultAsync(c => c.Id == item.SubjectId, stop) is { Status: CvStatus.Queued } cv)
        {
            await StoreAsync(cv, result);
        }
        await db.SaveChangesAsync(stop);
        await tx.CommitAsync(stop);
    }

    private async Task StoreAsync(CvRow cv, FileResult result)
    {
        if (result.Document is not { } document)
        {
            cv.Status = CvStatus.Failed;
            cv.Error = result.Error ?? "file.damaged";
            return;
        }
        cv.Status = CvStatus.Ready;
        cv.Kind = document.Kind;
        db.CvReadings.Add(new CvReading { CvId = cv.Id, Document = document });
        if (result.View is { } view) await db.CvFiles.Where(f => f.CvId == cv.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.View, view));
        if (cv.HiringId is not { } hiring) return;
        // Held until the commit: requirements that change meanwhile wait, and then score this one again.
        var ad = await db.JobAds.FromSql($"SELECT * FROM job_ads WHERE id = {hiring} FOR SHARE").SingleAsync();
        db.Matches.Add(Matching.NewMatch(cv, document, ad));
    }

    private async Task ScoreHiringAsync(WorkItem item)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!await queue.CompleteAsync(item)) return;
        // The requirements stay as they are until this is stored, and so do the changes that people make to their CVs.
        if (await db.JobAds.FromSql($"SELECT * FROM job_ads WHERE id = {item.SubjectId} FOR SHARE").SingleOrDefaultAsync() is { } ad)
        {
            var ids = await db.Database.SqlQuery<Guid>($"SELECT id AS \"Value\" FROM matches WHERE job_ad_id = {ad.Id} ORDER BY id FOR UPDATE").ToListAsync();
            foreach (var chunk in ids.Chunk(10))
            {
                foreach (var match in await db.Matches.Include(m => m.Edits).Include(m => m.Cv!.Reading).Where(m => chunk.Contains(m.Id)).ToListAsync())
                {
                    Matching.Rescore(match, match.Cv!, match.Cv!.Reading!.Document, ad);
                    match.FirstTotal = match.Total;
                }
                await db.SaveChangesAsync();
            }
        }
        await tx.CommitAsync();
    }
}

public static class Matching
{
    public static Analysis Analyse(CvRow cv, ReadDocument document, JobAd ad, IEnumerable<MatchEdit> edits) =>
        Analysis.Run(document, [.. edits.OrderBy(e => e.CreatedAt).Select(e => e.ToEdit())], ad.Requirements, cv.AsOf);

    public static Match NewMatch(CvRow cv, ReadDocument document, JobAd ad)
    {
        var match = new Match { CvId = cv.Id, JobAdId = ad.Id };
        Rescore(match, cv, document, ad);
        match.FirstTotal = match.Total;
        return match;
    }

    public static Analysis Rescore(Match match, CvRow cv, ReadDocument document, JobAd ad)
    {
        var analysis = Analyse(cv, document, ad, match.Edits);
        match.Total = analysis.Score.Total;
        match.Bill = [.. analysis.Score.Lines.Select(l => new BillLine(l.Requirement.Id, l.Earned, l.Available, l.Strength))];
        return analysis;
    }
}
