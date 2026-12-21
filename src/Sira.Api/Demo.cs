using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Work;
using Sira.Core.Reading;
using Sira.Core.Scoring;
using Sira.Samples;

namespace Sira.Api;

/// <summary>
/// The accounts that everybody may use. Whoever signs in gets a copy of his own for a day, so that a visitor can
/// upload a real CV without the next one seeing it.
/// </summary>
public sealed class Demo(Db db)
{
    public const string Domain = "@sira.demo", Password = "Demo@123", Candidate = "candidate" + Domain, Recruiter = "recruiter" + Domain;
    public const int Applicants = 40;
    public static readonly TimeSpan VisitLife = TimeSpan.FromHours(24);

    private static readonly ConcurrentDictionary<(string, DateOnly), (byte[] File, FileResult Read)> Read = new();

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<User> GuestAsync() => await CopyAsync("Guest", Role.Candidate, UserKind.Guest);

    public async Task<User> VisitAsync(User template)
    {
        var user = await CopyAsync(template.Name, template.Role, UserKind.Visitor);
        if (template.Role != Role.Candidate) return user;
        // Two CVs that are already compared with a job, so that the first page is not empty.
        foreach (var id in new[] { "backend", "site-engineer" })
        {
            var cv = NewSampleCv(user, id);
            var ad = NewSampleAd(user, Catalogue.Cvs.First(c => c.Id == id).Ad);
            db.AddRange(cv, ad, Matching.NewMatch(cv, cv.Reading!.Document, ad));
        }
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<User> CopyAsync(string name, Role role, UserKind kind)
    {
        var user = new User { Name = name, Role = role, Kind = kind, ExpiresAt = DateTime.UtcNow + VisitLife };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>Drawn and read once a day; the file is Sira's own, so it needs no sandbox.</summary>
    public static CvRow NewSampleCv(User owner, string sample)
    {
        var today = Today;
        foreach (var old in Read.Keys.Where(k => k.Item2 != today)) Read.TryRemove(old, out _);
        var (file, read) = Read.GetOrAdd((sample, today), static key =>
        {
            var bytes = Catalogue.File(key.Item1, key.Item2);
            return (bytes, DirectReader.Read(bytes));
        });
        var info = Catalogue.Cvs.First(c => c.Id == sample);
        var id = Guid.CreateVersion7();
        return new CvRow
        {
            Id = id,
            OwnerId = owner.Id,
            FileName = $"{info.Name}.{(info.Kind == FileKind.Pdf ? "pdf" : "docx")}",
            Kind = info.Kind,
            SampleId = sample,
            Status = CvStatus.Ready,
            AsOf = today,
            DeleteAt = owner.ExpiresAt ?? DateTime.UtcNow + Privacy.DefaultLife,
            File = new CvFile { CvId = id, Original = file, View = read.View },
            Reading = new CvReading { CvId = id, Document = read.Document! },
        };
    }

    public static JobAd NewSampleAd(User owner, string sample)
    {
        var ad = Catalogue.Ads.First(a => a.Id == sample);
        var reading = JobAdReader.Default.Read(ad.Text);
        return new JobAd
        {
            OwnerId = owner.Id,
            Title = ad.Title,
            Text = ad.Text,
            Requirements = reading.Requirements,
            LeftOut = reading.LeftOut,
            ReadBy = "rules",
            DeleteAt = owner.ExpiresAt ?? DateTime.UtcNow + Privacy.DefaultLife,
        };
    }

    /// <summary>
    /// Creates the two accounts and the example with its applicants. Older than a month they are made again, because the
    /// CVs say "until today".
    /// </summary>
    public async Task<bool> SeedAsync(bool again = false)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(55314)");
        var fresh = DateTime.UtcNow.AddDays(-30);
        if (!again && await db.Users.CountAsync(u => u.Kind == UserKind.Demo && u.CreatedAt > fresh) == 2) return false;
        await db.Users.Where(u => u.Kind == UserKind.Demo).ExecuteDeleteAsync();
        var hash = await Passwords.HashAsync(Password);
        var candidate = new User { Email = Candidate, Name = "Demo candidate", Role = Role.Candidate, Kind = UserKind.Demo, PasswordHash = hash };
        var recruiter = new User { Email = Recruiter, Name = "Demo recruiter", Role = Role.Recruiter, Kind = UserKind.Demo, PasswordHash = hash };
        db.AddRange(candidate, recruiter);
        var ad = Catalogue.Ads.First(a => a.Id == "backend");
        var reading = JobAdReader.Default.Read(ad.Text);
        var hiring = new JobAd
        {
            OwnerId = recruiter.Id,
            Title = ad.Title,
            Text = ad.Text,
            Requirements = reading.Requirements,
            LeftOut = reading.LeftOut,
            ReadBy = "rules",
            IsHiring = true,
            Shared = true,
        };
        db.JobAds.Add(hiring);
        await db.SaveChangesAsync();
        await AddApplicantsAsync(hiring, null, 0);
        await tx.CommitAsync();
        return true;
    }

    /// <summary>Forty made up applicants, read here and now.</summary>
    public async Task AddApplicantsAsync(JobAd hiring, DateTime? deleteAt, int after)
    {
        var number = after;
        var wanted = hiring.Requirements.SelectMany(r => r.Skills).ToHashSet();
        foreach (var (name, bytes) in Catalogue.Applicants(Applicants, Today, wanted))
        {
            var read = DirectReader.Read(bytes);
            var id = Guid.CreateVersion7();
            var cv = new CvRow
            {
                Id = id,
                OwnerId = hiring.OwnerId,
                HiringId = hiring.Id,
                Number = ++number,
                FileName = name,
                Kind = read.Document!.Kind,
                Status = CvStatus.Ready,
                AsOf = Today,
                DeleteAt = deleteAt,
                File = new CvFile { CvId = id, Original = bytes, View = read.View },
                Reading = new CvReading { CvId = id, Document = read.Document },
            };
            db.AddRange(cv, Matching.NewMatch(cv, read.Document, hiring));
            if (number % 10 == 0) await SaveAndForgetAsync();
        }
        await SaveAndForgetAsync();

        async Task SaveAndForgetAsync()
        {
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }
}

/// <summary>How long files stay. The person sees the date beside each file and can change it or delete at once.</summary>
public static class Privacy
{
    public static readonly TimeSpan DefaultLife = TimeSpan.FromDays(7);
    public static readonly int[] Choices = [1, 7, 30];

    public static DateTime DeleteAt(int days, DateTime? account)
    {
        var date = DateTime.UtcNow.AddDays(days);
        return account < date ? account.Value : date;
    }
}
