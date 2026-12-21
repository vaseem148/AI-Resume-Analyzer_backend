using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Sira.Api.Data;

public sealed class Db(DbContextOptions<Db> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<LoginAttempt> LoginAttempts => Set<LoginAttempt>();
    public DbSet<CvRow> Cvs => Set<CvRow>();
    public DbSet<CvFile> CvFiles => Set<CvFile>();
    public DbSet<CvReading> CvReadings => Set<CvReading>();
    public DbSet<JobAd> JobAds => Set<JobAd>();
    public DbSet<Match> Matches => Set<Match>();
    public DbSet<MatchEdit> MatchEdits => Set<MatchEdit>();
    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection).UseSnakeCaseNamingConvention();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Role>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<UserKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<CvStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<Core.Reading.FileKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<Core.Scoring.EditKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<EditSource>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<WorkKind>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<WorkState>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(254);
            e.Property(u => u.Name).HasMaxLength(80);
            e.HasIndex(u => u.Email).IsUnique();
            e.HasIndex(u => u.ExpiresAt).HasFilter("expires_at IS NOT NULL");
            e.ToTable(t => t.HasCheckConstraint("ck_users_email_is_lower_case", "email = lower(email)"));
        });
        modelBuilder.Entity<Session>().HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<RefreshToken>(e =>
        {
            e.HasKey(t => t.Hash);
            e.HasOne(t => t.Session).WithMany().HasForeignKey(t => t.SessionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<LoginAttempt>().HasKey(a => a.Key);
        modelBuilder.Entity<CvRow>(e =>
        {
            e.ToTable("cvs", t => t.HasCheckConstraint("ck_cvs_failed_has_a_reason", "(status = 'Failed') = (error IS NOT NULL)"));
            e.Property(c => c.FileName).HasMaxLength(200);
            e.HasOne(c => c.Owner).WithMany().HasForeignKey(c => c.OwnerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Hiring).WithMany().HasForeignKey(c => c.HiringId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.HiringId, c.Number }).IsUnique().HasFilter("hiring_id IS NOT NULL");
            e.HasIndex(c => c.DeleteAt).HasFilter("delete_at IS NOT NULL");
        });
        modelBuilder.Entity<CvFile>(e =>
        {
            e.HasKey(f => f.CvId);
            e.HasOne<CvRow>().WithOne(c => c.File).HasForeignKey<CvFile>(f => f.CvId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CvReading>(e =>
        {
            e.HasKey(r => r.CvId);
            e.HasOne<CvRow>().WithOne(c => c.Reading).HasForeignKey<CvReading>(r => r.CvId).OnDelete(DeleteBehavior.Cascade);
            AsJson(e.Property(r => r.Document));
        });
        modelBuilder.Entity<JobAd>(e =>
        {
            e.Property(a => a.Title).HasMaxLength(120);
            e.HasOne(a => a.Owner).WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => a.DeleteAt).HasFilter("delete_at IS NOT NULL");
            AsJson(e.Property(a => a.Requirements));
            AsJson(e.Property(a => a.LeftOut));
        });
        modelBuilder.Entity<Match>(e =>
        {
            e.HasIndex(m => new { m.CvId, m.JobAdId }).IsUnique();
            e.HasOne(m => m.Cv).WithMany().HasForeignKey(m => m.CvId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.JobAd).WithMany().HasForeignKey(m => m.JobAdId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_matches_total_is_a_score", "total BETWEEN 0 AND 1000 AND first_total BETWEEN 0 AND 1000"));
            AsJson(e.Property(m => m.Bill));
        });
        modelBuilder.Entity<MatchEdit>(e =>
        {
            e.HasOne<Match>().WithMany(m => m.Edits).HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Text).HasMaxLength(600);
            // A paragraph has one new wording at most.
            e.HasIndex(x => new { x.MatchId, x.Line }).IsUnique().HasFilter("kind = 'Replace'");
            AsJson(e.Property(x => x.Confirmed));
            // What a machine wrote never carries a fact that somebody had to vouch for.
            e.ToTable(t => t.HasCheckConstraint("ck_match_edits_only_people_vouch", "source IN ('Own', 'Fix') OR confirmed = '[]'::jsonb"));
        });
        modelBuilder.Entity<WorkItem>(e =>
        {
            e.HasIndex(w => new { w.RunAfter, w.Id }).HasFilter("state IN ('Waiting', 'Running')");
            e.HasIndex(w => new { w.Kind, w.SubjectId }).IsUnique().HasFilter("state = 'Waiting'");
            e.ToTable(t => t.HasCheckConstraint("ck_work_items_running_has_a_lease", "(state = 'Running') = (lease IS NOT NULL)"));
        });
    }

    private static void AsJson<T>(PropertyBuilder<T> property) where T : class
    {
        property.HasColumnType("jsonb").HasConversion(v => JsonSerializer.Serialize(v, Json), v => JsonSerializer.Deserialize<T>(v, Json)!,
            new ValueComparer<T>((a, b) => ReferenceEquals(a, b), v => v.GetHashCode(), v => v));
    }
}

/// <summary>For "dotnet ef migrations add", which only looks at the model and never connects.</summary>
public sealed class DesignTimeDb : IDesignTimeDbContextFactory<Db>
{
    public Db CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<Db>();
        Db.Configure(options, "Host=nowhere");
        return new Db(options.Options);
    }
}
