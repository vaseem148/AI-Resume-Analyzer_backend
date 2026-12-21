using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Sira.Api.Data;
using Sira.Api.Work;
using Sira.Samples;
using Sira.Tests.Support;

namespace Sira.Tests.Api;

/// <summary>Invariant (c): work is done once, with several workers and after a crash. No worker of the app runs here.</summary>
public sealed class WorkTests(Postgres postgres) : IAsyncLifetime
{
    private Host _app = null!;

    public async ValueTask InitializeAsync() => _app = new Host(await postgres.CreateDatabaseAsync(), new Dictionary<string, string> { ["WORKERS"] = "0" });

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<List<Guid>> WaitingCvsAsync(int count)
    {
        var owner = await _app.SignUpAsync();
        return await _app.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Email == owner.Email);
            var file = People.File(300_005);
            var ids = new List<Guid>();
            for (var i = 0; i < count; i++)
            {
                var cv = new CvRow { OwnerId = user.Id, FileName = "cv.pdf" };
                db.Add(cv);
                db.Add(new CvFile { CvId = cv.Id, Original = file });
                ids.Add(cv.Id);
            }
            await db.SaveChangesAsync();
            foreach (var id in ids) await new WorkQueue(db).AddAsync(WorkKind.ReadCv, id);
            return ids;
        });
    }

    private async Task<T> AsWorkerAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    [Fact]
    public async Task Ten_workers_do_each_thing_once()
    {
        var ids = await WaitingCvsAsync(80);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            while (await AsWorkerAsync(s => s.GetRequiredService<Handlers>().RunOneAsync(CancellationToken.None))) { }
        }));
        Assert.Equal(80, await _app.WithDbAsync(db => db.WorkItems.CountAsync(w => w.State == WorkState.Done && w.Attempts == 1 && ids.Contains(w.SubjectId))));
        Assert.Equal(80, await _app.WithDbAsync(db => db.CvReadings.CountAsync()));
    }

    [Fact]
    public async Task After_a_crash_another_worker_takes_over_and_the_first_one_cannot_write_any_more()
    {
        var id = (await WaitingCvsAsync(1))[0];
        // The first worker takes the item and is not heard of again: its lease of a moment runs out.
        var taken = await AsWorkerAsync(s => s.GetRequiredService<WorkQueue>().ClaimAsync(TimeSpan.FromMilliseconds(50)));
        Assert.NotNull(taken);
        await Task.Delay(100);
        Assert.True(await AsWorkerAsync(s => s.GetRequiredService<Handlers>().RunOneAsync(CancellationToken.None)));
        await _app.WithDbAsync(db => db.CvReadings.SingleAsync(r => r.CvId == id));
        // It was only slow and comes back with its result. The lease has moved on, so nothing is stored a second time.
        await AsWorkerAsync(async s =>
        {
            await s.GetRequiredService<Handlers>().RunAsync(taken, CancellationToken.None);
            Assert.False(await s.GetRequiredService<WorkQueue>().CompleteAsync(taken));
            return 0;
        });
        var item = await _app.WithDbAsync(db => db.WorkItems.SingleAsync(w => w.SubjectId == id));
        Assert.Equal((WorkState.Done, 2), (item.State, item.Attempts));
        Assert.False(await AsWorkerAsync(s => s.GetRequiredService<Handlers>().RunOneAsync(CancellationToken.None)));
    }

    [Fact]
    public async Task Nothing_is_handed_out_twice()
    {
        await WaitingCvsAsync(30);
        var claims = new ConcurrentBag<long>();
        await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            while (await AsWorkerAsync(s => s.GetRequiredService<WorkQueue>().ClaimAsync()) is { } item) claims.Add(item.Id);
        }));
        Assert.Equal(30, claims.Count);
        Assert.Equal(30, claims.Distinct().Count());
    }

    [Fact]
    public async Task What_fails_is_tried_again_and_given_up_after_three_times()
    {
        var id = (await WaitingCvsAsync(1))[0];
        for (var attempt = 1; attempt <= WorkQueue.MaxAttempts + 1; attempt++)
        {
            await _app.WithDbAsync(async db =>
            {
                Assert.True(await new Handlers(db, new WorkQueue(db), new BrokenReader(), NullLogger<Handlers>.Instance).RunOneAsync(CancellationToken.None));
                // Not to wait for the pause before the next attempt.
                return await db.Database.ExecuteSqlAsync($"UPDATE work_items SET run_after = now() WHERE state = 'Waiting'");
            });
        }
        var cv = await _app.WithDbAsync(db => db.Cvs.SingleAsync(c => c.Id == id));
        Assert.Equal((CvStatus.Failed, "file.heavy"), (cv.Status, cv.Error));
    }

    [Fact]
    public async Task The_same_thing_waiting_twice_is_one_thing()
    {
        var subject = Guid.NewGuid();
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => _app.WithDbAsync(async db =>
        {
            await new WorkQueue(db).AddAsync(WorkKind.ScoreHiring, subject);
            return 0;
        })));
        Assert.Equal(1, await _app.WithDbAsync(db => db.WorkItems.CountAsync(w => w.SubjectId == subject)));
    }

    /// <summary>The second process: reads like the first one, and its death costs one file and not the server.</summary>
    [Fact]
    public async Task Files_are_read_in_a_process_that_may_die()
    {
        using var reader = new SandboxReader(NullLogger<SandboxReader>.Instance);
        var file = Catalogue.File("backend", People.Today);
        var direct = DirectReader.Read(file);
        var result = await reader.ReadAsync(file, CancellationToken.None);
        Assert.Equal(direct.Document!.Lines.Select(l => l.Text), result.Document!.Lines.Select(l => l.Text));
        Assert.Equal("file.damaged", (await reader.ReadAsync([.. "%PDF-1.7 nothing"u8], CancellationToken.None)).Error);
        // Killed as the system does it when memory runs out.
        reader.Kill();
        Assert.Equal("file.heavy", (await reader.ReadAsync(file, CancellationToken.None)).Error);
        Assert.NotNull((await reader.ReadAsync(file, CancellationToken.None)).Document);
    }

    private sealed class BrokenReader : IFileReader
    {
        public Task<FileResult> ReadAsync(byte[] file, CancellationToken stop) => throw new InvalidOperationException("Broken on purpose.");
    }
}
