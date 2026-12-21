using System.Text.Json.Serialization;

namespace Sira.Core.Parsing;

/// <summary>Words of a line: what a marker strokes over.</summary>
public readonly record struct Mark(int Line, int From, int To);

/// <summary>Where a skill stands, from the strongest proof to the weakest.</summary>
public enum Place { Job, Project, Certificate, Education, Summary, List }

public sealed record Job
{
    public required int Index { get; init; }
    public string Title { get; init; } = "";
    public string Employer { get; init; } = "";
    public string? Location { get; init; }
    public Period? Period { get; init; }
    public Mark? DatesAt { get; init; }
    public int FirstLine { get; init; }
    /// <summary>Last line of the names and dates; the description follows.</summary>
    public int HeadLine { get; init; }
    public int LastLine { get; init; }
}

public sealed record Study(string Text, DegreeLevel Level, IReadOnlyList<string> Fields, Period? Period, int? Year, Mark At);

public sealed record Spoken(string Language, LanguageLevel Level, Mark At);

public sealed record SkillUse(string Skill, Place Place, int? Job, IReadOnlyList<Mark> At);

/// <summary>Nationality, age, gender and the like: known only so that nothing else looks at them.</summary>
public sealed record PersonalDetail(string Kind, Mark At);

public sealed record Notice(string Text, Mark At);

public sealed record Contact
{
    public string Name { get; init; } = "";
    public Mark? NameAt { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Location { get; init; }
    public IReadOnlyList<string> Links { get; init; } = [];
    public IReadOnlyList<Mark> At { get; init; } = [];
}

/// <summary>Months between two jobs, or months in two jobs at once.</summary>
public sealed record Stretch(int Start, int End, int Before, int After)
{
    public int Months => End - Start + 1;
}

public sealed record Cv
{
    public required DateOnly AsOf { get; init; }
    public bool Arabic { get; init; }
    public Contact Contact { get; init; } = new();
    public IReadOnlyList<Job> Jobs { get; init; } = [];
    public IReadOnlyList<Study> Education { get; init; } = [];
    public IReadOnlyList<Spoken> Languages { get; init; } = [];
    public IReadOnlyList<SkillUse> Skills { get; init; } = [];
    public IReadOnlyList<PersonalDetail> Personal { get; init; } = [];
    public VisaKind Visa { get; init; }
    public Mark? VisaAt { get; init; }
    public Mark? LicenceAt { get; init; }
    public Notice? Notice { get; init; }
    public IReadOnlyList<Stretch> Gaps { get; init; } = [];
    public IReadOnlyList<Stretch> Overlaps { get; init; } = [];
    /// <summary>Months in work, a month in two jobs counted once.</summary>
    public int Months { get; init; }
    /// <summary>Section of every line, by line id. Hidden lines have none.</summary>
    public IReadOnlyDictionary<int, Section> Sections { get; init; } = new Dictionary<int, Section>();
    public HashSet<int> HeadingLines { get; init; } = [];

    [JsonIgnore] public int Now => Period.Month(AsOf);
}
