using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Core.Scoring;

/// <summary>
/// The sum. A hundred points are divided among the requirements, a must weighing three times a nice. Each requirement
/// earns its points times a few factors that can be looked up: where the proof stands, how long ago it was, how many
/// years. The parsed CV has no name, nationality, age or gender in the places where this class looks.
/// </summary>
public sealed class Scorer(SkillGraph graph)
{
    public const double RelatedFactor = 0.4;
    private const int MustWeight = 3, NiceWeight = 1;

    public static Scorer Default { get; } = new(SkillGraph.Default);

    public Score Score(Cv cv, ReadDocument document, IReadOnlyList<Requirement> requirements)
    {
        var available = Divide([.. requirements.Select(r => r.Need == Need.Must ? MustWeight : NiceWeight)]);
        var lines = requirements.Select((r, i) => Line(cv, document, r, available[i])).ToList();
        var musts = lines.Where(l => l.Requirement.Need == Need.Must).ToList();
        return new Score
        {
            Lines = lines,
            Total = lines.Sum(l => l.Earned),
            Musts = musts.Count,
            MustsProven = musts.Count(l => l.Strength == Strength.Proven),
            MustsMissing = musts.Count(l => l.Strength == Strength.Missing),
        };
    }

    /// <summary>Divides 100.0 points by weight so that the parts add up exactly (largest remainder).</summary>
    public static int[] Divide(IReadOnlyList<int> weights)
    {
        var sum = weights.Sum();
        if (sum == 0) return [];
        var parts = weights.Select(w => Scoring.Score.Full * w / sum).ToArray();
        var order = Enumerable.Range(0, weights.Count).OrderByDescending(i => Scoring.Score.Full * weights[i] % sum).ThenBy(i => i);
        foreach (var i in order.Take(Scoring.Score.Full - parts.Sum())) parts[i]++;
        return parts;
    }

    private ScoreLine Line(Cv cv, ReadDocument document, Requirement r, int available)
    {
        var (evidence, factors, others, months) = r.Kind switch
        {
            RequirementKind.Skill => Skill(cv, document, r),
            RequirementKind.Experience => Experience(cv, r),
            RequirementKind.Language => Language(cv, r),
            RequirementKind.Degree => Degree(cv, r),
            RequirementKind.Visa => Visa(cv),
            _ => cv.LicenceAt is { } at ? Whole(at) : None(),
        };
        var share = evidence is null ? 0 : factors.Aggregate(1.0, (product, f) => product * f.Value);
        var earned = (int)Math.Round(available * share, MidpointRounding.AwayFromZero);
        return new ScoreLine
        {
            Requirement = r,
            Available = available,
            Earned = earned,
            Strength = earned == 0 ? Strength.Missing : share > 0.95 ? Strength.Proven : Strength.Partly,
            Evidence = evidence,
            Factors = factors,
            Others = others,
            MonthsFound = months,
            Behind = evidence is null || share < 0.95 ? HomeOf(cv, document, r) : null,
        };
    }

    private static (Evidence?, List<Factor>, List<Evidence>, int?) None() => (null, [], [], null);

    private static (Evidence?, List<Factor>, List<Evidence>, int?) Whole(Mark at) =>
        (new Evidence([at], MatchKind.Same, null, null, null), [new Factor("stated", 1)], [], null);

    // ---- Skills ---------------------------------------------------------------------------------------------------

    private (Evidence?, List<Factor>, List<Evidence>, int?) Skill(Cv cv, ReadDocument document, Requirement r)
    {
        var uses = cv.Skills.Select(u => (Use: u, Match: Match(u.Skill, r.Skills))).Where(u => u.Match is not null)
            .Select(u => (u.Use, Match: u.Match!.Value)).Concat(TermUses(cv, document, r.Terms)).ToList();
        if (uses.Count == 0) return None();
        var months = Period.Union(uses.Where(u => u.Match != MatchKind.Related && u.Use.Job is not null)
            .Select(u => cv.Jobs[u.Use.Job!.Value].Period).OfType<Period>());
        var ranked = uses.Select(u => (u.Use, u.Match, Factors: Factors(cv, r, u.Use, u.Match, months)))
            .OrderByDescending(u => u.Factors.Aggregate(1.0, (p, f) => p * f.Value))
            .ThenBy(u => u.Match).ThenByDescending(u => End(cv, u.Use)).ThenBy(u => u.Use.At[0].Line).ToList();
        var others = ranked.Skip(1).Where(u => u.Match <= ranked[0].Match || u.Match != MatchKind.Related)
            .DistinctBy(u => u.Use.At[0].Line).Where(u => u.Use.At[0].Line != ranked[0].Use.At[0].Line).Take(4).Select(ToEvidence).ToList();
        return (ToEvidence(ranked[0]), ranked[0].Factors, others, months > 0 ? months : null);

        Evidence ToEvidence((SkillUse Use, MatchKind Match, List<Factor> Factors) u) =>
            new(u.Use.At, u.Match, u.Use.Skill.Length > 0 ? u.Use.Skill : null, u.Use.Place, u.Use.Job);
    }

    private MatchKind? Match(string found, IReadOnlyList<string> asked)
    {
        if (asked.Contains(found)) return MatchKind.Same;
        if (asked.Any(a => graph.Proves(found).Contains(a))) return MatchKind.Implied;
        return asked.Any(a => graph.AreRelated(found, a)) ? MatchKind.Related : null;
    }

    private static int End(Cv cv, SkillUse use) => use.Job is { } job && cv.Jobs[job].Period is { } p ? p.End : 0;

    private List<Factor> Factors(Cv cv, Requirement r, SkillUse use, MatchKind match, int months)
    {
        var factors = new List<Factor>();
        if (match == MatchKind.Related) factors.Add(new Factor("match.related", RelatedFactor));
        // A certificate is proved by standing in the list of certificates; there is no job in which it was "used".
        var certificate = r.Skills.Count > 0 && r.Skills.All(s => graph[s].IsCertificate);
        if (certificate)
        {
            factors.Add(new Factor("place.certificate", 1));
            return factors;
        }
        factors.Add(use.Place switch
        {
            Place.Job => new Factor("place.job", 1),
            Place.Project => new Factor("place.project", 0.8),
            Place.Certificate => new Factor("place.certificate", 0.7),
            Place.Education => new Factor("place.education", 0.7),
            Place.Summary => new Factor("place.summary", 0.5),
            _ => new Factor("place.list", 0.5),
        });
        if (use.Place == Place.Job)
        {
            var end = End(cv, use);
            var ago = cv.Now - end;
            factors.Add(end == 0 ? new Factor("recency.unknown", 0.7) : ago <= 24 ? new Factor("recency.now", 1)
                : ago <= 60 ? new Factor("recency.years", 0.85) : new Factor("recency.old", 0.7));
        }
        if (r.Years is { } years && match != MatchKind.Related) factors.Add(YearsFactor(months, years, 0.4));
        return factors;
    }

    /// <summary>The share of the years asked for that the dates prove. Two months less than asked is still enough.</summary>
    private static Factor YearsFactor(int months, int years, double unproven) =>
        months == 0 ? new Factor("years.unproven", unproven)
        : months + 2 >= years * 12 ? new Factor("years.enough", 1)
        : new Factor("years.short", Math.Round(Math.Max(0.25, months / (years * 12.0)), 2));

    /// <summary>A skill that the graph does not know is looked for word by word.</summary>
    private static IEnumerable<(SkillUse Use, MatchKind Match)> TermUses(Cv cv, ReadDocument document, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) yield break;
        var wanted = terms.Select(t => Tokenizer.Tokenize(t).Select(x => x.Text).ToArray()).Where(t => t.Length > 0).ToList();
        foreach (var line in document.Lines)
        {
            if (line.Hidden is not null || !cv.Sections.TryGetValue(line.Id, out var section) || cv.HeadingLines.Contains(line.Id)) continue;
            var tokens = Tokenizer.Tokenize([.. line.Words.Select(w => w.Text)]);
            foreach (var term in wanted)
            {
                for (var i = 0; i + term.Length <= tokens.Count; i++)
                {
                    if (!tokens.Skip(i).Take(term.Length).Select(t => t.Text).SequenceEqual(term)) continue;
                    var mark = new Mark(line.Id, tokens[i].Word, tokens[i + term.Length - 1].Word);
                    if (cv.Contact.At.Concat(cv.Personal.Select(p => p.At)).Any(m => m.Line == line.Id && m.From <= mark.To && m.To >= mark.From)) continue;
                    var job = section == Section.Experience ? cv.Jobs.FirstOrDefault(j => line.Id >= j.FirstLine && line.Id <= j.LastLine) : null;
                    var place = section switch
                    {
                        Section.Experience when job is not null => Place.Job,
                        Section.Projects => Place.Project,
                        Section.Certificates => Place.Certificate,
                        Section.Education => Place.Education,
                        Section.Skills => Place.List,
                        _ => Place.Summary,
                    };
                    yield return (new SkillUse("", place, job?.Index, [mark]), MatchKind.Same);
                    i += term.Length - 1;
                }
            }
        }
    }

    // ---- Everything else --------------------------------------------------------------------------------------------

    private static (Evidence?, List<Factor>, List<Evidence>, int?) Experience(Cv cv, Requirement r)
    {
        var dated = cv.Jobs.Where(j => j.DatesAt is not null).ToList();
        if (cv.Months == 0 || dated.Count == 0) return None();
        return (new Evidence([.. dated.Select(j => j.DatesAt!.Value)], MatchKind.Same, null, null, null),
            [YearsFactor(cv.Months, r.Years ?? 1, 0.4)], [], cv.Months);
    }

    private static (Evidence?, List<Factor>, List<Evidence>, int?) Language(Cv cv, Requirement r)
    {
        if (cv.Languages.FirstOrDefault(l => l.Language == r.Language) is not { } spoken) return None();
        var wanted = r.Level == LanguageLevel.Unknown ? LanguageLevel.Good : r.Level;
        var factor = spoken.Level == LanguageLevel.Unknown ? new Factor("level.unknown", 0.6)
            : spoken.Level >= wanted ? new Factor("level.enough", 1)
            : wanted - spoken.Level == 1 ? new Factor("level.lower", 0.6) : new Factor("level.low", 0.3);
        return (new Evidence([spoken.At], MatchKind.Same, null, null, null), [factor], [], null);
    }

    private static (Evidence?, List<Factor>, List<Evidence>, int?) Degree(Cv cv, Requirement r)
    {
        var best = cv.Education.Select(s => (Study: s, Factor: Fit(s))).Where(s => s.Factor.Value > 0).OrderByDescending(s => s.Factor.Value).FirstOrDefault();
        return best.Study is null ? None() : (new Evidence([best.Study.At], MatchKind.Same, null, Place.Education, null), [best.Factor], [], null);

        Factor Fit(Study s) =>
            s.Level < r.Degree ? r.Degree - s.Level == 1 && s.Level >= DegreeLevel.Diploma ? new Factor("degree.lower", 0.4) : new Factor("degree.none", 0)
            : r.Fields.Count == 0 || s.Fields.Any(r.Fields.Contains) ? new Factor("degree.enough", 1) : new Factor("degree.field", 0.5);
    }

    private static (Evidence?, List<Factor>, List<Evidence>, int?) Visa(Cv cv) =>
        cv.VisaAt is not { } at ? None()
        : cv.Visa == VisaKind.Visit ? (new Evidence([at], MatchKind.Same, null, null, null), [new Factor("visa.visit", 0)], [], null) : Whole(at);

    /// <summary>The line of the CV behind which a new one about this requirement belongs.</summary>
    private static int? HomeOf(Cv cv, ReadDocument document, Requirement r)
    {
        int? Last(Section section) => cv.Sections.Where(s => s.Value == section).Select(s => (int?)s.Key).DefaultIfEmpty(null).Max();
        var job = cv.Jobs.Where(j => j.Period is not null).OrderByDescending(j => j.Period!.Value.End).ThenBy(j => j.Index).FirstOrDefault() ?? (cv.Jobs.Count > 0 ? cv.Jobs[0] : null);
        var end = document.Lines.LastOrDefault(l => l.Hidden is null)?.Id;
        return r.Kind switch
        {
            RequirementKind.Language => Last(Section.Languages) ?? Last(Section.Skills) ?? end,
            RequirementKind.Degree => Last(Section.Education) ?? end,
            RequirementKind.Visa or RequirementKind.Licence => Last(Section.Personal) ?? cv.Contact.At.Select(m => (int?)m.Line).DefaultIfEmpty(null).Max() ?? end,
            RequirementKind.Experience => job?.HeadLine ?? end,
            _ => job?.LastLine ?? Last(Section.Skills) ?? end,
        };
    }
}
