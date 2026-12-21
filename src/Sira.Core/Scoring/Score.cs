using Sira.Core.Parsing;

namespace Sira.Core.Scoring;

public enum Strength { Proven, Partly, Missing }

/// <summary>How the words found relate to what is asked: the same skill, one that includes it, or a similar one.</summary>
public enum MatchKind { Same, Implied, Related }

/// <param name="Code">"place.job", "recency.old", "years" and so on; the web app has a sentence for each.</param>
/// <param name="Value">The points of a line are the available points times all of its factors.</param>
public sealed record Factor(string Code, double Value);

/// <param name="Skill">The skill found, which can be another one than the skill asked for.</param>
public sealed record Evidence(IReadOnlyList<Mark> At, MatchKind Match, string? Skill, Place? Place, int? Job);

public sealed record ScoreLine
{
    public required Requirement Requirement { get; init; }
    /// <summary>In tenths of a point, so that sums are exact.</summary>
    public required int Available { get; init; }
    public required int Earned { get; init; }
    public required Strength Strength { get; init; }
    public Evidence? Evidence { get; init; }
    public IReadOnlyList<Evidence> Others { get; init; } = [];
    public IReadOnlyList<Factor> Factors { get; init; } = [];
    public int? MonthsFound { get; init; }
    /// <summary>Where a line about it would belong: behind this line of the CV.</summary>
    public int? Behind { get; init; }
}

public sealed record Score
{
    /// <summary>What a CV can reach, in tenths: 100.0 points.</summary>
    public const int Full = 1000;

    public required IReadOnlyList<ScoreLine> Lines { get; init; }
    public required int Total { get; init; }
    public int Musts { get; init; }
    public int MustsProven { get; init; }
    public int MustsMissing { get; init; }
}
