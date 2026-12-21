using System.Text.Json.Serialization;
using Sira.Core.Parsing;

namespace Sira.Core.Scoring;

public enum RequirementKind { Skill, Experience, Language, Degree, Visa, Licence }

public enum Need { Must, Nice }

/// <summary>One thing that a job asks for, with the words of the advertisement that say so.</summary>
public sealed record Requirement
{
    public string Id { get; init; } = "";
    public required RequirementKind Kind { get; init; }
    public required Need Need { get; init; }
    /// <summary>Any of these skills will do.</summary>
    public IReadOnlyList<string> Skills { get; init; } = [];
    /// <summary>Words to look for literally, for a skill that is not in the graph.</summary>
    public IReadOnlyList<string> Terms { get; init; } = [];
    public int? Years { get; init; }
    public string? Language { get; init; }
    public LanguageLevel Level { get; init; }
    public DegreeLevel Degree { get; init; }
    public IReadOnlyList<string> Fields { get; init; } = [];
    public string Quote { get; init; } = "";

    /// <summary>Two sentences that ask for the same thing have the same key.</summary>
    [JsonIgnore]
    public string Key => Kind switch
    {
        RequirementKind.Skill => "s:" + string.Join('|', Skills.Order()) + "/" + string.Join('|', Terms.Order()),
        RequirementKind.Language => "l:" + Language,
        _ => Kind.ToString(),
    };
}

/// <summary>Something that an advertisement asks for and Sira does not count: nationality, gender, age, "team player".</summary>
public sealed record LeftOut(string Kind, string Quote);

public sealed record JobReading(string Title, IReadOnlyList<Requirement> Requirements, IReadOnlyList<LeftOut> LeftOut)
{
    public const int MaxRequirements = 30;

    /// <summary>Joins what is asked twice, a must winning over a nice, and numbers the rest.</summary>
    public static IReadOnlyList<Requirement> Tidy(IEnumerable<Requirement> requirements)
    {
        var result = new List<Requirement>();
        foreach (var r in requirements)
        {
            var i = result.FindIndex(o => o.Key == r.Key);
            if (i < 0)
            {
                result.Add(r);
                continue;
            }
            var (a, b) = r.Need < result[i].Need ? (r, result[i]) : (result[i], r);
            result[i] = a with
            {
                Years = a.Years is null ? b.Years : b.Years is null ? a.Years : Math.Max(a.Years.Value, b.Years.Value),
                Level = a.Level > b.Level ? a.Level : b.Level,
                Fields = a.Fields.Count > 0 ? a.Fields : b.Fields,
            };
        }
        // "SQL" says nothing new beside "PostgreSQL", but both can be asked for, so both stay.
        return [.. result.OrderBy(r => r.Need).Take(MaxRequirements).Select((r, i) => r with { Id = $"r{i + 1}" })];
    }
}
