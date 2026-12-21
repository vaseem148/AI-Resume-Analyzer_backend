using Sira.Api.Ai;
using Sira.Api.Data;
using Sira.Api.Work;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Rewriting;
using Sira.Core.Scoring;
using Sira.Core.Skills;

namespace Sira.Api.Features;

/// <param name="FileName">Null in blind mode: people name files after themselves.</param>
/// <param name="DeleteAt">When the file and everything read from it is deleted. Null for the shared example.</param>
public sealed record CvSummary(Guid Id, string? FileName, FileKind Kind, CvStatus Status, string? Error, string? SampleId, int Number, DateTime CreatedAt, DateTime? DeleteAt)
{
    public static CvSummary Of(CvRow c, bool blind = false) =>
        new(c.Id, blind ? null : c.FileName, c.Kind, c.Status, c.Error, c.SampleId, c.Number, c.CreatedAt, c.DeleteAt);
}

public sealed record CvListItem(CvSummary Cv, string? Name, string? Headline, IReadOnlyList<MatchSummary> Matches);

public sealed record MatchSummary(Guid Id, Guid AdId, string Title, int Total, int FirstTotal, DateTime CreatedAt);

/// <summary>Names of the skills that a response mentions, in both languages.</summary>
public sealed record SkillName(string En, string Ar, string Category);

public sealed record CvDetail(CvSummary Cv, ReadDocument? Document, Cv? Parsed, IReadOnlyList<Finding> Findings, IReadOnlyDictionary<string, SkillName> Skills, IReadOnlyList<MatchSummary> Matches);

public sealed record AdView(Guid Id, string Title, string Text, IReadOnlyList<Requirement> Requirements, IReadOnlyList<LeftOut> LeftOut, string ReadBy, IReadOnlyDictionary<string, SkillName> Skills)
{
    public static AdView Of(JobAd ad) => new(ad.Id, ad.Title, ad.Text, ad.Requirements, ad.LeftOut, ad.ReadBy, SkillNames.For(ad.Requirements));
}

public sealed record EditView(Guid Id, int Line, EditKind Kind, string Text, bool Bullet, EditSource Source, IReadOnlyList<string> Confirmed, IReadOnlyList<int> NewLines);

/// <param name="Facts">What the first wording claims and the CV does not say. The person has to confirm it.</param>
public sealed record FixView(string Code, string Requirement, int Gain, Edit? Edit, IReadOnlyList<NewFact> Facts);

/// <param name="Document">The CV with the changes in it; lines are numbered as in <paramref name="Parsed"/> and the score.</param>
/// <param name="Origin">For each line, the line of the file that it was or stands behind.</param>
/// <param name="ClaudeIsOn">Whether a rewrite will be asked of Claude or of the rules.</param>
public sealed record MatchView(Guid Id, CvSummary Cv, AdView Ad, ReadDocument Document, IReadOnlyList<int> Origin, Cv Parsed, Score Score, int FirstTotal,
    IReadOnlyList<FixView> Fixes, IReadOnlyList<EditView> Edits, IReadOnlyDictionary<string, SkillName> Skills, bool ClaudeIsOn, bool Blind);

/// <param name="Facts">Empty for a wording that may be used as it is.</param>
/// <param name="Gain">Points that the new wording brings or costs, in tenths.</param>
public sealed record CheckedWording(string Text, IReadOnlyList<NewFact> Facts, int Gain);

/// <param name="By">"claude" or "rules".</param>
public sealed record Suggestions(string Line, string By, NoAnswer? Reason, IReadOnlyList<CheckedWording> Wordings, IReadOnlyList<Tip> Tips);

public sealed record HiringSummary(Guid Id, string Title, bool Shared, int Cvs, int Waiting, int Failed, int BestTotal, DateTime CreatedAt, DateTime? DeleteAt);

public sealed record HiringView(HiringSummary Hiring, AdView Ad);

/// <param name="Label">The name, or null in blind mode, where the number stands for the person.</param>
public sealed record RankingRow(Guid MatchId, int Rank, CvSummary Cv, string? Label, string? Headline, int Months, int Total, IReadOnlyList<BillLine> Bill);

public sealed record Ranking(bool Blind, IReadOnlyList<RankingRow> Rows, IReadOnlyList<CvSummary> Others);

public sealed record SampleView(string Id, string Name, string Headline, string Trait, FileKind Kind, bool Arabic, string AdTitle, string AdText);

public static class SkillNames
{
    public static IReadOnlyDictionary<string, SkillName> For(IEnumerable<Requirement> requirements, Cv? cv = null) =>
        requirements.SelectMany(r => r.Skills).Concat(cv?.Skills.Select(s => s.Skill) ?? []).Distinct()
            .Select(SkillGraph.Default.Find).OfType<Skill>().ToDictionary(s => s.Id, s => new SkillName(s.Name, s.Arabic, s.Category));
}

public static class Views
{
    public static MatchView Of(Match match, bool blind, bool claudeIsOn, bool withFixes)
    {
        var (cv, ad, document) = (match.Cv!, match.JobAd!, match.Cv!.Reading!.Document);
        var edits = match.Edits.OrderBy(e => e.CreatedAt).ToList();
        var plain = edits.Select(e => e.ToEdit()).ToList();
        var now = Matching.Analyse(cv, document, ad, edits);
        var fixes = new List<FixView>();
        if (withFixes)
        {
            var original = edits.Count == 0 ? now.Cv : CvParser.Default.Parse(document, cv.AsOf);
            fixes.AddRange(Fixes.Find(document, plain, ad.Requirements, now, cv.AsOf)
                .Select(f => new FixView(f.Code, f.Requirement, f.Gain, f.Edit, f.Edit is null ? [] : FactChecker.For(document, original, f.Edit.Line).Check(f.Edit.Text))));
        }
        var shown = now.Edited.Document;
        var parsed = now.Cv;
        if (blind) (shown, parsed) = Hide(shown, parsed);
        return new MatchView(match.Id, CvSummary.Of(cv, blind), AdView.Of(ad), shown, now.Edited.Origin, parsed, now.Score, match.FirstTotal, fixes,
            [.. edits.Select((e, i) => new EditView(e.Id, e.Line, e.Kind, e.Text, e.Bullet, e.Source, e.Confirmed, [.. now.Edited.Changed.Where(c => c.Value == i).Select(c => c.Key)]))],
            SkillNames.For(ad.Requirements, now.Cv), claudeIsOn, blind);
    }

    /// <summary>What a blind page gets does not contain who it is about, wherever one looks in the response.</summary>
    public static (ReadDocument, Cv) Hide(ReadDocument document, Cv cv) =>
        (Core.Writing.BlindCopy.Hide(document, cv), Core.Writing.BlindCopy.Hide(cv));

    /// <summary>The latest title, which is what a person is called when the name is hidden.</summary>
    public static string? Headline(Cv cv) => cv.Jobs.OrderByDescending(j => j.Period?.End ?? 0).Select(j => j.Title).FirstOrDefault(t => t.Length > 0);
}
