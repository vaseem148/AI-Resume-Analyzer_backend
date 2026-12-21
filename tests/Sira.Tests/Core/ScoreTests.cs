using CsCheck;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Core.Skills;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Core;

public class ScoreTests
{
    [Fact]
    public void The_parts_of_a_hundred_points_always_add_up() =>
        Gen.OneOf(1, 3).List[1, 30].Sample(weights =>
        {
            var parts = Scorer.Divide(weights);
            return parts.Sum() == Score.Full && parts.All(p => p > 0) && parts.Zip(weights).DistinctBy(x => x.Second).Count() <= 2
                && parts.Zip(weights).GroupBy(x => x.Second).All(g => g.Max(x => x.First) - g.Min(x => x.First) <= 1);
        });

    [Fact]
    public void The_total_is_the_sum_of_the_lines_and_every_line_is_its_factors() =>
        People.Seeds.Sample(seed =>
        {
            var score = People.Analyse(People.Document(seed), People.Requirements(seed)).Score;
            Assert.Equal(score.Total, score.Lines.Sum(l => l.Earned));
            Assert.Equal(Score.Full, score.Lines.Sum(l => l.Available));
            foreach (var line in score.Lines)
            {
                var share = line.Evidence is null ? 0 : line.Factors.Aggregate(1.0, (p, f) => p * f.Value);
                Assert.Equal((int)Math.Round(line.Available * share, MidpointRounding.AwayFromZero), line.Earned);
                Assert.True(line.Evidence is not null || line.Earned == 0, "Points without a proof");
            }
        }, iter: 60, threads: 2);

    [Fact]
    public void Every_proof_points_to_words_that_are_visible_and_are_not_personal() =>
        People.Seeds.Sample(seed =>
        {
            var a = People.Analyse(People.Document(seed), People.Requirements(seed));
            var personal = a.Cv.Personal.Select(p => p.At).Concat(a.Cv.Contact.At).ToList();
            foreach (var mark in a.Score.Lines.SelectMany(l => l.Evidence?.At ?? []))
            {
                var line = a.Edited.Document.Lines[mark.Line];
                Assert.Null(line.Hidden);
                Assert.InRange(mark.To, mark.From, line.Words.Count - 1);
                Assert.DoesNotContain(personal, p => p.Line == mark.Line && p.From <= mark.To && p.To >= mark.From);
            }
        }, iter: 60, threads: 2);

    [Fact]
    public void A_fix_brings_exactly_the_points_that_it_promises() =>
        People.Seeds.Sample(seed =>
        {
            var (document, requirements) = (People.Document(seed), People.Requirements(seed));
            var now = People.Analyse(document, requirements);
            foreach (var fix in Fixes.Find(document, [], requirements, now, People.Today).Where(f => f.Edit is not null).Take(4))
            {
                Assert.True(fix.Gain > 0);
                Assert.Equal(now.Score.Total + fix.Gain, People.Analyse(document, requirements, fix.Edit!).Score.Total);
            }
        }, iter: 40, threads: 2);

    [Fact]
    public void Work_last_year_counts_more_than_old_work_and_that_more_than_a_word_in_a_list()
    {
        var kubernetes = new[] { new Requirement { Id = "r1", Kind = RequirementKind.Skill, Need = Need.Must, Skills = ["kubernetes"] } };
        string[] Cv(string recent, string old, string list) =>
            ["Test Person", "Experience", "Engineer, Example LLC, Jan 2024 - Present", "- " + recent, "Engineer, Sample LLC, Jan 2015 - Dec 2018", "- " + old, "Skills", list];
        int Points(params string[] cv) => People.Analyse(People.Lines(cv), kubernetes).Score.Total;

        Assert.Equal(1000, Points(Cv("Moved services to k8s", "Wrote code", "Git")));
        Assert.Equal(700, Points(Cv("Wrote code", "Moved services to k8s", "Git")));
        Assert.Equal(500, Points(Cv("Wrote code", "Wrote more code", "Git, Kubernetes")));
        Assert.Equal(0, Points(Cv("Wrote code", "Wrote more code", "Git")));
    }

    [Theory]
    [InlineData("k8s", "kubernetes")]
    [InlineData("EF Core", "orm")]
    [InlineData("ASP.NET Core", "csharp")]
    [InlineData("محاسبة", "accounting")]
    [InlineData("أوتوكاد", "autocad")]
    [InlineData("إكسل", "excel")]
    public void The_graph_knows_other_names_and_what_follows_from_them(string written, string proves) =>
        Assert.Contains(SkillGraph.Default.FindIn(Sira.Core.Text.Tokenizer.Tokenize(written), true), h => SkillGraph.Default.Proves(h.Skill).Contains(proves));

    [Fact]
    public void The_graph_is_large_and_has_no_loose_ends()
    {
        var graph = SkillGraph.Default;
        Assert.InRange(graph.All.Count, 250, 1000);
        foreach (var skill in graph.All)
        {
            Assert.All(skill.Implies.Concat(skill.Related), id => Assert.NotNull(graph.Find(id)));
            Assert.True(skill.Arabic.Length > 0);
        }
    }

    [Theory]
    [InlineData("Known for a swift response in the spring, always ready to go and to react")]
    [InlineData("Sent an express parcel and took the rust off the gate")]
    public void Everyday_words_are_not_skills(string sentence) =>
        Assert.Empty(SkillGraph.Default.FindIn(Sira.Core.Text.Tokenizer.Tokenize(sentence)));

    [Fact]
    public void Gaps_overlaps_and_years_come_from_the_dates()
    {
        var cv = CvParser.Default.Parse(People.Lines("Test Person", "Experience",
            "Cook, Example Hotel, 05/2024 - Present", "- Cooked",
            "Cook, Sample Hotel, 01/2021 - 06/2023", "- Cooked",
            "Waiter, Mock Cafe, 01/2023 - 12/2023", "- Served"), People.Today);
        Assert.Equal(3, cv.Jobs.Count);
        Assert.Equal("2023-01..2023-06", string.Join(',', cv.Overlaps.Select(o => $"{Period.Show(o.Start)}..{Period.Show(o.End)}")));
        Assert.Contains(cv.Gaps, g => Period.Show(g.Start) == "2024-01" && g.Months == 4);
        Assert.Equal(36 + 32, cv.Months);
    }

    [Fact]
    public void What_was_measured_does_not_get_worse_unnoticed()
    {
        var m = Measure.Run(500_000, cvs: 70, ads: 60, jobs: 7);
        Assert.True(m.Skills.F1 > 0.95, $"Skills {m.Skills.F1:P1}");
        Assert.True(m.Dates.F1 > 0.95, $"Dates {m.Dates.F1:P1}");
        Assert.True(m.Requirements.F1 > 0.95, $"Requirements {m.Requirements.F1:P1}");
        Assert.True(m.Ranking.Sira > m.Ranking.Keywords + 0.1, $"Ranking {m.Ranking.Sira:P1} and {m.Ranking.Keywords:P1}");
    }
}
