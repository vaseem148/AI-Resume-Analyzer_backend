using Sira.Core.Parsing;
using Sira.Core.Scoring;
using Sira.Samples;

namespace Sira.Tests.Core;

public class JobAdTests
{
    private static JobReading Read(string text) => JobAdReader.Default.Read(text);

    [Fact]
    public void Must_and_nice_years_and_alternatives_are_told_apart()
    {
        var ad = Read("""
            Backend Developer

            Requirements
            - 5+ years of experience with C#
            - PostgreSQL or MySQL
            - Docker is required, Kubernetes is a plus
            - Fluent English, Arabic is an advantage
            - Valid UAE driving licence
            Nice to have
            - React
            """);
        Assert.Equal("Backend Developer", ad.Title);
        Requirement One(Func<Requirement, bool> which) => Assert.Single(ad.Requirements, r => which(r));
        Assert.Equal((Need.Must, 5), (One(r => r.Skills.Contains("csharp")).Need, One(r => r.Skills.Contains("csharp")).Years));
        Assert.Equal(["postgresql", "mysql"], One(r => r.Skills.Contains("mysql")).Skills);
        Assert.Equal(Need.Must, One(r => r.Skills.Contains("docker")).Need);
        Assert.Equal(Need.Nice, One(r => r.Skills.Contains("kubernetes")).Need);
        Assert.Equal((Need.Must, LanguageLevel.Fluent), (One(r => r.Language == "en").Need, One(r => r.Language == "en").Level));
        Assert.Equal(Need.Nice, One(r => r.Language == "ar").Need);
        Assert.Equal(Need.Must, One(r => r.Kind == RequirementKind.Licence).Need);
        Assert.Equal(Need.Nice, One(r => r.Skills.Contains("react")).Need);
    }

    [Theory]
    [InlineData("Male candidates only", "gender")]
    [InlineData("Age between 25 and 35 years", "age")]
    [InlineData("Arab nationals preferred", "nationality")]
    [InlineData("للمواطنين الإماراتيين فقط", "nationality")]
    [InlineData("Please attach a recent photo", "looks")]
    public void Demands_about_the_person_are_left_out_and_shown(string line, string kind)
    {
        var ad = Read($"Requirements\n- Very good Excel\n- {line}");
        Assert.Contains(ad.LeftOut, l => l.Kind == kind && l.Quote == line);
        Assert.Equal(["excel"], ad.Requirements.SelectMany(r => r.Skills));
    }

    [Fact]
    public void Every_requirement_quotes_the_advertisement()
    {
        foreach (var ad in Catalogue.Ads)
        {
            var read = Read(ad.Text);
            Assert.InRange(read.Requirements.Count, 6, 25);
            Assert.All(read.Requirements, r => Assert.Contains(r.Quote, ad.Text, StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n---\n•\n")]
    [InlineData("0000 years years years or or or, , , / / ( ( (")]
    [InlineData("requirements:")]
    public void Nonsense_is_survived(string text) => Assert.Empty(Read(text).Requirements);
}
