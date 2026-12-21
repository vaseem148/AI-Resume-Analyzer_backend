using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Core.Skills;
using Sira.Core.Text;

namespace Sira.Samples;

public sealed record Quality(int Right, int Wrong, int Missed)
{
    public double Precision => Right + Wrong == 0 ? 1 : (double)Right / (Right + Wrong);
    public double Recall => Right + Missed == 0 ? 1 : (double)Right / (Right + Missed);
    public double F1 => Precision + Recall == 0 ? 0 : 2 * Precision * Recall / (Precision + Recall);

    public static Quality operator +(Quality a, Quality b) => new(a.Right + b.Right, a.Wrong + b.Wrong, a.Missed + b.Missed);
}

/// <param name="Pairs">Pairs of applicants of whom one is clearly the better one.</param>
public sealed record RankingQuality(int Jobs, int Pairs, double Sira, double Keywords, double SiraTop, double KeywordsTop);

public sealed record Measurements(int Cvs, Quality Skills, Quality Dates, int Ads, Quality Requirements, double NeedRight, double YearsRight, RankingQuality Ranking)
{
    public List<string> Misses { get; init; } = [];
}

/// <summary>
/// Compares what the engine reads with what the generator wrote. The rules were tuned with seeds below 1000; the
/// published numbers come from seeds that start at 700000. The set is made up, so it says how well the engine reads
/// documents of this kind, and nothing about real CVs.
/// </summary>
public static class Measure
{
    public const int PublishedSeed = 700_000;

    public static Measurements Run(int seed, int cvs = 300, int ads = 200, int jobs = 40)
    {
        var today = new DateOnly(2026, 12, 1);
        var misses = new List<string>();
        Quality skills = new(0, 0, 0), dates = new(0, 0, 0), requirements = new(0, 0, 0);
        for (var i = 0; i < cvs; i++)
        {
            var arabic = i % 4 == 3;
            var professions = arabic ? Data.Arabic : Data.English;
            var plan = new Planner(seed + i, today, noise: true).Person(professions[i / 4 % professions.Length].Id, arabic, personal: i % 3 == 0, gap: i % 5 == 0, missingDates: i % 7 == 0);
            var layout = (Layout)(i % 7);
            var read = CvReader.Read(Draw.File(plan, new DrawOptions(layout, Photo: i % 6 == 0, Serif: i % 5 == 1), i));
            var cv = CvParser.Default.Parse(read.Document, today);
            // "Senior Accountant" and "BSc in Statistics" name a skill too, but the generator does not note them.
            var titles = plan.Jobs.Select(j => j.Title).Concat(plan.Education).Append(plan.Headline).Append("driving licence").Append("رخصة قيادة")
                .SelectMany(t => SkillGraph.Default.FindIn(Tokenizer.Tokenize(t))).Select(h => h.Skill).ToHashSet();
            var found = cv.Skills.Select(s => s.Skill).Where(s => plan.Skills.Contains(s) || !titles.Contains(s)).ToHashSet();
            var name = $"cv {seed + i} {layout}{(arabic ? " ar" : "")}";
            skills += Compare(plan.Skills, found, name + " skill", misses);
            dates += Compare(plan.Jobs.Where(j => j.Dates is not null).Select(j => Show(j.Period)), cv.Jobs.Where(j => j.Period is not null).Select(j => Show(j.Period!.Value)), name + " dates", misses);
        }
        int needs = 0, needsRight = 0, years = 0, yearsRight = 0;
        for (var i = 0; i < ads; i++)
        {
            var ad = new AdWriter(seed + i).Write(Data.English[i % Data.English.Length].Id);
            var found = JobAdReader.Default.Read(ad.Text).Requirements.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.First());
            requirements += Compare(ad.Asked.Select(a => a.Key), found.Keys, $"ad {seed + i}", misses);
            foreach (var asked in ad.Asked.Where(a => found.ContainsKey(a.Key)))
            {
                needs++;
                if (found[asked.Key].Need == asked.Need) needsRight++;
                else misses.Add($"ad {seed + i} need {asked.Key} is {found[asked.Key].Need}");
                if (asked.Years is null && found[asked.Key].Years is null) continue;
                years++;
                if (asked.Years == found[asked.Key].Years) yearsRight++;
                else misses.Add($"ad {seed + i} years {asked.Key} {found[asked.Key].Years} for {asked.Years}");
            }
        }
        return new Measurements(cvs, skills, dates, ads, requirements, (double)needsRight / needs, (double)yearsRight / years, Rank(seed, jobs, today)) { Misses = misses };
    }

    private static string Show(Period p) => $"{Period.Show(p.Start)}..{(p.Present ? "now" : Period.Show(p.End))}";

    private static string KeyOf(Requirement r) => r.Kind switch
    {
        RequirementKind.Skill => "s:" + string.Join('|', r.Skills.Order()) + "/",
        RequirementKind.Language => "l:" + r.Language,
        _ => r.Kind.ToString(),
    };

    private static Quality Compare(IEnumerable<string> truth, IEnumerable<string> found, string where, List<string> misses)
    {
        var (t, f) = (truth.ToHashSet(), found.ToHashSet());
        foreach (var x in t.Except(f)) misses.Add($"{where} missed {x}");
        foreach (var x in f.Except(t)) misses.Add($"{where} wrong {x}");
        return new Quality(t.Count(f.Contains), f.Count(x => !t.Contains(x)), t.Count(x => !f.Contains(x)));
    }

    /// <summary>
    /// The generator knows what each made up applicant has done: worked with it lately (1), long ago (0.7), only
    /// listed it (0.3) or not at all. Ordered by that, how often is a pair of applicants in the right order?
    /// </summary>
    private static RankingQuality Rank(int seed, int jobs, DateOnly today)
    {
        const int people = 20;
        long pairs = 0, sira = 0, plain = 0;
        double siraTop = 0, plainTop = 0;
        for (var j = 0; j < jobs; j++)
        {
            var random = new Random(seed + 5000 + j);
            var profession = Data.English[j % Data.English.Length].Id;
            var ad = new AdWriter(seed + 5000 + j).Write(profession);
            var requirements = JobAdReader.Default.Read(ad.Text).Requirements;
            var asked = ad.Asked.Where(a => a.Key.StartsWith("s:", StringComparison.Ordinal)).Select(a => (Skills: a.Key[2..^1].Split('|'), Weight: a.Need == Need.Must ? 3 : 1)).ToList();
            var rows = new List<(double Truth, double Sira, double Plain)>();
            for (var i = 0; i < people; i++)
            {
                var fit = random.NextDouble();
                var stuffed = i % 7 == 3;
                var knows = Planner.SkillsOf(profession, false).ToDictionary(s => s, _ => stuffed ? Knows.Listed
                    : random.NextDouble() < fit ? random.NextDouble() < 0.7 ? Knows.Now : Knows.Old : random.NextDouble() < 0.4 ? Knows.Listed : Knows.Not);
                var plan = new Planner(seed + 90_000 + j * 100 + i, today).Person(profession, knows: knows, years: 8);
                var document = CvReader.Read(Draw.File(plan, new DrawOptions((Layout)(i % 7)), i)).Document;
                var truth = asked.Sum(a => a.Weight * a.Skills.Max(s => knows.GetValueOrDefault(s) switch { Knows.Now => 1.0, Knows.Old => 0.7, Knows.Listed => 0.3, _ => 0 })) / asked.Sum(a => a.Weight);
                rows.Add((truth, Analysis.Run(document, [], requirements, today).Score.Total, KeywordShare(ad.Text, document)));
            }
            for (var a = 0; a < people; a++)
            {
                for (var b = 0; b < people; b++)
                {
                    if (rows[a].Truth - rows[b].Truth < 0.1) continue;
                    pairs++;
                    if (rows[a].Sira > rows[b].Sira) sira++;
                    if (rows[a].Plain > rows[b].Plain) plain++;
                }
            }
            var best = rows.OrderByDescending(r => r.Truth).Take(5).ToList();
            siraTop += rows.OrderByDescending(r => r.Sira).Take(5).Count(best.Contains) / 5.0;
            plainTop += rows.OrderByDescending(r => r.Plain).Take(5).Count(best.Contains) / 5.0;
        }
        return new RankingQuality(jobs, (int)pairs, (double)sira / pairs, (double)plain / pairs, siraTop / jobs, plainTop / jobs);
    }

    private static readonly HashSet<string> Common =
        [.. "and the for with you our are your have has that this from will who not but all can out was were they their of in on at to is it as an or be we by about plus nice good solid very years year experience knowledge requirements".Split(' ')];

    /// <summary>What simple filters do: which share of the words of the advertisement stands in the CV?</summary>
    public static double KeywordShare(string ad, ReadDocument document)
    {
        var wanted = Tokenizer.Tokenize(ad).Select(t => t.Text).Where(t => t.Length > 1 && !Common.Contains(t)).ToHashSet();
        var cv = document.Lines.SelectMany(l => Tokenizer.Tokenize(l.Text)).Select(t => t.Text).ToHashSet();
        return wanted.Count == 0 ? 0 : (double)wanted.Count(cv.Contains) / wanted.Count;
    }
}
