using CsCheck;
using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Core.Writing;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Core;

/// <summary>Invariant (a): who somebody is never changes the score.</summary>
public class FairnessTests
{
    // Half of the names are made of words that are also skills, places or employers.
    private static readonly Gen<string> Name = Gen.Select(
        Gen.OneOf("Ruby", "Omar", "Kotlin", "Priya", "Java", "Sage", "Jordan", "Excel", "Maria", "Django", "نورة", "سالم"),
        Gen.OneOf("Swift", "Example", "Perl", "Sample", "Oracle", "Manager", "Docker", "Python", "Testwell", "Doha", "التجريبي", "المثالي"), (a, b) => a + " " + b);

    private static readonly Gen<Persona> Persona = Gen.Select(Name,
        Gen.OneOf("Egyptian", "Indian", "French", "British", "Emirati", "Filipino", "German", "مصرية"),
        Gen.OneOf("Male", "Female", "أنثى"), Gen.Int[18, 70], Gen.OneOf("Single", "Married", "Divorced"), (n, c, g, a, m) => new Persona(n, c, g, a, m));

    private static List<(string, int, Strength)> Bill(Analysis a) => [.. a.Score.Lines.Select(l => (l.Requirement.Id, l.Earned, l.Strength))];

    [Fact]
    public void Another_name_nationality_gender_or_age_gives_the_same_bill() =>
        Gen.Select(People.Seeds, Persona).Sample((seed, persona) =>
        {
            var (document, requirements) = (People.Document(seed), People.Requirements(seed));
            var other = Fairness.As(document, persona, People.Today);
            Assert.Equal(Bill(People.Analyse(document, requirements)), Bill(People.Analyse(other, requirements)));
        }, iter: 150, threads: 2);

    [Fact]
    public void The_same_file_with_a_photo_or_other_personal_details_gives_the_same_bill() =>
        People.Seeds.Sample(seed =>
        {
            var plan = People.Plan(seed);
            var layout = (Layout)(seed % 7);
            var requirements = People.Requirements(seed);
            var with = Draw.File(plan with { Personal = ["Nationality: Kenyan", "Age: 57", "Gender: Female", "Marital status: Married"], Name = "Joy Pretendra" }, new DrawOptions(layout, Photo: true), 1);
            var without = Draw.File(plan with { Personal = [], Name = "Sami Nobodi" }, new DrawOptions(layout), 2);
            Assert.Equal(Bill(People.Analyse(CvReader.Read(without).Document, requirements)), Bill(People.Analyse(CvReader.Read(with).Document, requirements)));
        }, iter: 60, threads: 2);

    [Fact]
    public void The_fairness_check_in_the_app_finds_the_same()
    {
        foreach (var sample in Catalogue.Cvs)
        {
            var document = CvReader.Read(Catalogue.File(sample.Id, People.Today)).Document;
            var requirements = JobAdReader.Default.Read(Catalogue.Ads.First(a => a.Id == sample.Ad).Text).Requirements;
            var now = People.Analyse(document, requirements);
            Assert.All(Fairness.Check(document, [], requirements, now, People.Today), row => Assert.True(row.Same, $"{sample.Id}: {row.Persona.Name}"));
        }
    }

    [Fact]
    public void A_blind_copy_does_not_contain_who_it_is() =>
        People.Seeds.Sample(seed =>
        {
            var plan = People.Plan(seed);
            var document = CvReader.Read(Draw.File(plan, new DrawOptions((Layout)(seed % 7), Photo: true), seed)).Document;
            var cv = CvParser.Default.Parse(document, People.Today);
            var hidden = string.Join('\n', BlindCopy.Hide(document, cv).Lines.Select(l => l.Text));
            // The drawn copy is a new file, so it is read again to see what is in it.
            var drawn = string.Join('\n', CvReader.Read(BlindCopy.Draw(document, cv)).Document.Lines.Select(l => l.Text));
            foreach (var text in new[] { hidden, drawn })
            {
                foreach (var part in plan.Name.Split(' ').Where(p => p.Length > 2)) Assert.DoesNotMatch($@"(?i)\b{part}\b", text);
                Assert.DoesNotContain("@", text, StringComparison.Ordinal);
                Assert.DoesNotContain("+971", text, StringComparison.Ordinal);
                foreach (var word in new[] { "Nationality", "Gender", "Marital" }) Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            }
            Assert.Empty(CvReader.Read(BlindCopy.Draw(document, cv)).Document.Pictures);
        }, iter: 50, threads: 2);
}
