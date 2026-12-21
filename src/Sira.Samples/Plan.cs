using Sira.Core.Parsing;

namespace Sira.Samples;

/// <summary>What is true about a made up person, before it is written into a file. The measurements compare with this.</summary>
public sealed record CvPlan
{
    public required string Name { get; init; }
    public required string Headline { get; init; }
    public bool Arabic { get; init; }
    public string Email { get; init; } = "";
    public string Phone { get; init; } = "";
    public string City { get; init; } = "";
    public string Summary { get; init; } = "";
    public IReadOnlyList<string> Personal { get; init; } = [];
    public string? Visa { get; init; }
    public bool Licence { get; init; }
    public string? Notice { get; init; }
    public IReadOnlyList<JobPlan> Jobs { get; init; } = [];
    public IReadOnlyList<string> SkillNames { get; init; } = [];
    public IReadOnlyList<string> Education { get; init; } = [];
    public IReadOnlyList<string> Certificates { get; init; } = [];
    public IReadOnlyList<string> Languages { get; init; } = [];
    /// <summary>Ids of all skills that the text mentions, wherever.</summary>
    public IReadOnlySet<string> Skills { get; init; } = new HashSet<string>();
}

/// <param name="Bullets">Finished sentences.</param>
/// <param name="Dates">As written; null for a job whose dates are missing.</param>
public sealed record JobPlan(string Title, string Employer, string City, Period Period, string? Dates, IReadOnlyList<string> Bullets);

public enum Layout { Single, Sidebar, DarkSidebar, Columns, Margin, Word, WordTable }

/// <param name="Hidden">White text for the machine.</param>
/// <param name="PhoneAsPicture">The phone number is drawn as an image.</param>
public sealed record DrawOptions(Layout Layout, bool Photo = false, string? Hidden = null, bool PhoneAsPicture = false, bool Serif = false);
