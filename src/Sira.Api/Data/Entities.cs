using Sira.Core.Reading;
using Sira.Core.Scoring;

namespace Sira.Api.Data;

public enum Role { Candidate, Recruiter }

/// <summary>
/// Demo accounts are copied for everybody who signs in with them, so that visitors never see the files of each other.
/// The copies (Visitor) and people without an account (Guest) are deleted after a day.
/// </summary>
public enum UserKind { Regular, Demo, Visitor, Guest }

public sealed class User
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public string? Email { get; init; }
    public required string Name { get; init; }
    public required Role Role { get; init; }
    public UserKind Kind { get; init; }
    public string? PasswordHash { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; init; }
    public DateTime? DisabledAt { get; set; }
}

/// <summary>One sign-in on one device. All refresh tokens that follow each other belong to it.</summary>
public sealed class Session
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public User? User { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
}

public sealed class RefreshToken
{
    public required byte[] Hash { get; init; }
    public Guid SessionId { get; init; }
    public Session? Session { get; init; }
    public DateTime ExpiresAt { get; init; }
    public DateTime? UsedAt { get; set; }
}

public sealed class LoginAttempt
{
    public required string Key { get; init; }
    public int Count { get; set; }
    public DateTime WindowEnds { get; set; }
}

public enum CvStatus { Queued, Ready, Failed }

public sealed class CvRow
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OwnerId { get; init; }
    public User? Owner { get; init; }
    /// <summary>The job that somebody applies for; null for a CV of one's own.</summary>
    public Guid? HiringId { get; init; }
    public JobAd? Hiring { get; init; }
    /// <summary>Its number among the applicants, which is its name in blind mode.</summary>
    public int Number { get; init; }
    public required string FileName { get; init; }
    public FileKind Kind { get; set; }
    public string? SampleId { get; init; }
    public CvStatus Status { get; set; }
    public string? Error { get; set; }
    /// <summary>"Present" in a CV means this day, so a score does not change over night.</summary>
    public DateOnly AsOf { get; init; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? DeleteAt { get; set; }
    public CvFile? File { get; init; }
    public CvReading? Reading { get; init; }
}

public sealed class CvFile
{
    public Guid CvId { get; init; }
    public required byte[] Original { get; init; }
    /// <summary>For Word files: the pages that Sira set, because a browser cannot show a Word file.</summary>
    public byte[]? View { get; set; }
}

public sealed class CvReading
{
    public Guid CvId { get; init; }
    public required ReadDocument Document { get; init; }
}

public sealed class JobAd
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid OwnerId { get; init; }
    public User? Owner { get; init; }
    public required string Title { get; set; }
    public required string Text { get; init; }
    public required IReadOnlyList<Requirement> Requirements { get; set; }
    public IReadOnlyList<LeftOut> LeftOut { get; init; } = [];
    /// <summary>"claude" or "rules".</summary>
    public required string ReadBy { get; init; }
    public bool IsHiring { get; init; }
    /// <summary>The example that every recruiter sees and nobody can change.</summary>
    public bool Shared { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? DeleteAt { get; init; }
}

/// <param name="Id">Of the requirement.</param>
public sealed record BillLine(string Id, int Earned, int Available, Strength Strength);

public sealed class Match
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid CvId { get; init; }
    public CvRow? Cv { get; init; }
    public Guid JobAdId { get; init; }
    public JobAd? JobAd { get; init; }
    public int Total { get; set; }
    /// <summary>The total before the first change to the CV.</summary>
    public int FirstTotal { get; set; }
    public IReadOnlyList<BillLine> Bill { get; set; } = [];
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public List<MatchEdit> Edits { get; init; } = [];
}

public enum EditSource { Own, Claude, Rules, Fix }

public sealed class MatchEdit
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid MatchId { get; init; }
    public int Line { get; init; }
    public EditKind Kind { get; init; }
    public required string Text { get; init; }
    public bool Bullet { get; init; }
    public EditSource Source { get; init; }
    /// <summary>New facts that the owner of the CV said are true.</summary>
    public IReadOnlyList<string> Confirmed { get; init; } = [];
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    public Edit ToEdit() => new(Line, Kind, Text, Bullet);
}

public enum WorkKind { ReadCv, ScoreHiring }

public enum WorkState { Waiting, Running, Done, Failed }

/// <summary>One thing to do in the background.</summary>
public sealed class WorkItem
{
    public long Id { get; init; }
    public WorkKind Kind { get; init; }
    /// <summary>The CV or the hiring.</summary>
    public Guid SubjectId { get; init; }
    public WorkState State { get; set; }
    public int Attempts { get; set; }
    public DateTime RunAfter { get; set; } = DateTime.UtcNow;
    /// <summary>Proof that a worker still holds the item. A worker that comes back too late has an old one.</summary>
    public Guid? Lease { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? DoneAt { get; set; }
}
