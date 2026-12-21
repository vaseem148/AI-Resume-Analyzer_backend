using Sira.Core.Parsing;
using Sira.Core.Scoring;
using Sira.Core.Skills;

namespace Sira.Samples;

/// <param name="Key">"s:csharp", "s:react|vue", "l:en", "Degree", "Experience" and so on, as in <see cref="Requirement.Key"/>.</param>
public sealed record AskedFor(string Key, Need Need, int? Years = null);

public sealed record AdPlan(string Title, string Text, IReadOnlyList<AskedFor> Asked);

/// <summary>Invents job advertisements and remembers what they ask for.</summary>
public sealed class AdWriter(int seed)
{
    private readonly Random _random = new(seed);

    private static readonly string[] MustLines =
        ["{0}+ years of experience with {1}", "At least {0} years of hands-on work with {1}", "Minimum {0} years of experience in {1}", "{0}-{2} years of experience using {1}"];

    private static readonly string[] SkillLines =
        ["Solid knowledge of {1}", "Experience with {1}", "You have worked with {1} before", "Good command of {1}", "Confident with {1}", "Practical experience in {1}"];

    private static readonly string[] NiceLines =
        ["{1} is a plus", "Ideally some experience with {1}", "Knowledge of {1} is an advantage", "Preferably familiar with {1}", "{1}"];

    private static readonly string[] Noise =
        ["You are friendly and like to work in a team", "We value a good sense of humour", "The office is close to the metro", "You will report to the head of the department", "Working hours are Monday to Friday"];

    public AdPlan Write(string profession, bool messy = true)
    {
        var p = Planner.Find(profession, false);
        var skills = p.Lines.Keys.OrderBy(_ => _random.Next()).ToList();
        var must = new List<string>();
        var nice = new List<string>();
        var asked = new List<AskedFor>();
        var count = _random.Next(3, 7);
        for (var i = 0; i < count; i++)
        {
            var years = i < 2 ? _random.Next(2, 7) : (int?)null;
            if (i == 2 && Pair(skills[i]) is { } other && !skills.Take(count + 3).Contains(other))
            {
                must.Add($"Experience with {Name(skills[i])} or {Name(other)}");
                asked.Add(new AskedFor("s:" + string.Join('|', new[] { skills[i], other }.Order()) + "/", Need.Must));
                continue;
            }
            must.Add(string.Format(Pick(years is null ? SkillLines : MustLines), years, Name(skills[i]), years + 2));
            asked.Add(new AskedFor($"s:{skills[i]}/", Need.Must, years));
        }
        foreach (var skill in skills.Skip(count).Take(_random.Next(1, 4)))
        {
            nice.Add(string.Format(Pick(NiceLines), null, Name(skill)));
            asked.Add(new AskedFor($"s:{skill}/", Need.Nice));
        }
        must.Add(Pick(["Fluent English, written and spoken", "Very good English", "Good command of English"]));
        asked.Add(new AskedFor("l:en", Need.Must));
        if (_random.NextDouble() < 0.6)
        {
            nice.Add(Pick(["Arabic is a plus", "Arabic would be an advantage"]));
            asked.Add(new AskedFor("l:ar", Need.Nice));
        }
        if (_random.NextDouble() < 0.7)
        {
            must.Add(Pick([$"Bachelor's degree in {FieldName(p.Field)}", $"{p.Degree} or similar", $"University degree in {FieldName(p.Field)}"]));
            asked.Add(new AskedFor("Degree", Need.Must));
        }
        if (_random.NextDouble() < 0.4)
        {
            must.Add(Pick(["Valid UAE residence visa", "Transferable visa"]));
            asked.Add(new AskedFor("Visa", Need.Must));
        }
        if (_random.NextDouble() < 0.3)
        {
            (messy ? nice : must).Add("UAE driving licence" + (messy ? " preferred" : ""));
            asked.Add(new AskedFor("Licence", messy ? Need.Nice : Need.Must));
        }
        if (messy && _random.NextDouble() < 0.6) must.Insert(_random.Next(must.Count), Pick(Noise));
        if (messy && _random.NextDouble() < 0.3) must.Add(Pick(["Male candidates only", "Age between 25 and 35 years", "Arab nationals preferred"]));
        var title = Pick(p.SeniorTitles.Concat(p.Titles).ToArray());
        var company = Pick(p.Employers);
        var bullet = Pick(["• ", "- ", ""]);
        var text = $"{title}\n\nAbout us\n{company} is a made up company with offices in Dubai. We care about good tools and quiet meetings.\n\n" +
            $"{Pick(["Requirements", "What we are looking for", "Qualifications", "Must have"])}\n{string.Join('\n', must.Select(m => bullet + m))}\n\n" +
            $"{Pick(["Nice to have", "Preferred", "Bonus points"])}\n{string.Join('\n', nice.Select(m => bullet + m))}\n\nWhat we offer\nHealth insurance, 25 days of holiday and training in {Name(skills[^1])}.";
        return new AdPlan(title, text, asked);
    }

    private static string? Pair(string skill) => SkillGraph.Default[skill].Related.Count > 0 ? SkillGraph.Default[skill].Related[0] : null;

    private string Name(string skill) => Data.Spellings.TryGetValue(skill, out var s) ? Pick(s) : SkillGraph.Default[skill].Name;

    private static string FieldName(string field) => field switch
    {
        "computing" => "computer science",
        "civil" => "civil engineering",
        "data" => "statistics",
        "hospitality" => "hotel management",
        "hr" => "human resources",
        _ => field,
    };

    private string Pick(string[] items) => items[_random.Next(items.Length)];
}
