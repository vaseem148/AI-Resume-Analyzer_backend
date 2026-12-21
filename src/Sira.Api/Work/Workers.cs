using Microsoft.EntityFrameworkCore;
using Sira.Api.Data;

namespace Sira.Api.Work;

public sealed class Workers(IServiceScopeFactory scopes, Settings settings, ILogger<Workers> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, settings.Workers).Select(_ => LoopAsync(stoppingToken)));

    private async Task LoopAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<Handlers>().RunOneAsync(stop)) await WorkQueue.Bell.WaitAsync(TimeSpan.FromSeconds(1), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                log.LogError("A worker rests for a moment: {Error}", e.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }
}

/// <summary>Deletes what has reached its date. Files, texts and results go with the row that they belong to.</summary>
public sealed class Cleaner(IServiceScopeFactory scopes, ILogger<Cleaner> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var count = await CleanAsync(scope.ServiceProvider.GetRequiredService<Db>());
                if (count > 0) log.LogInformation("Deleted {Count} rows that had reached their date", count);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError("Cleaning failed and will be tried again: {Error}", e.GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).AsTask().ContinueWith(t => t.IsCompletedSuccessfully && t.Result, TaskScheduler.Default));
    }

    public static async Task<int> CleanAsync(Db db)
    {
        var now = DateTime.UtcNow;
        return await db.Cvs.Where(c => c.DeleteAt < now).ExecuteDeleteAsync()
            + await db.JobAds.Where(a => a.DeleteAt < now).ExecuteDeleteAsync()
            + await db.Users.Where(u => u.ExpiresAt < now).ExecuteDeleteAsync()
            + await db.RefreshTokens.Where(t => t.ExpiresAt < now).ExecuteDeleteAsync()
            + await db.LoginAttempts.Where(a => a.WindowEnds < now).ExecuteDeleteAsync()
            + await db.WorkItems.Where(w => w.DoneAt < now.AddDays(-1)).ExecuteDeleteAsync();
    }
}
