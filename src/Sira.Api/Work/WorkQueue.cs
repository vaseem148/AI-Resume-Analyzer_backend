using Microsoft.EntityFrameworkCore;
using Sira.Api.Data;

namespace Sira.Api.Work;

/// <summary>
/// Work in a table, so that it survives a crash and is committed together with what asked for it. Every claim gets a
/// lease with a new number. Whoever finishes has to show that number inside the transaction that stores the result: a
/// worker that was away too long finds that the lease has moved on, and its result is thrown away.
/// </summary>
public sealed class WorkQueue(Db db)
{
    public const int MaxAttempts = 3;
    public static readonly TimeSpan LeaseTime = TimeSpan.FromSeconds(60);

    /// <summary>Wakes the workers of this process. Others look every second.</summary>
    public static readonly SemaphoreSlim Bell = new(0, 64);

    /// <summary>Added to the transaction of the caller. The same thing waiting twice is one thing.</summary>
    public async Task AddAsync(WorkKind kind, Guid subject) => await db.Database.ExecuteSqlAsync(
        $"""
        INSERT INTO work_items (kind, subject_id, state, attempts, run_after, created_at)
        VALUES ({kind.ToString()}, {subject}, 'Waiting', 0, now(), now())
        ON CONFLICT (kind, subject_id) WHERE state = 'Waiting' DO NOTHING
        """);

    public static void Ring()
    {
        try
        {
            Bell.Release();
        }
        catch (SemaphoreFullException)
        {
            // Everybody is awake already.
        }
    }

    public async Task<WorkItem?> ClaimAsync(TimeSpan? lease = null)
    {
        var claimed = await db.WorkItems.FromSql(
            $"""
            UPDATE work_items SET state = 'Running', attempts = attempts + 1, lease = gen_random_uuid(), lease_until = now() + {lease ?? LeaseTime}
            WHERE id = (
                SELECT id FROM work_items
                WHERE (state = 'Waiting' AND run_after <= now()) OR (state = 'Running' AND lease_until < now())
                ORDER BY run_after, id
                FOR UPDATE SKIP LOCKED
                LIMIT 1)
            RETURNING *
            """).AsNoTracking().ToListAsync();
        return claimed.SingleOrDefault();
    }

    /// <summary>To be called in the transaction that stores the result.</summary>
    /// <returns>False when somebody else holds the item now. Then nothing may be stored.</returns>
    public async Task<bool> CompleteAsync(WorkItem item, WorkState state = WorkState.Done) => await db.Database.ExecuteSqlAsync(
        $"""
        UPDATE work_items SET state = {state.ToString()}, lease = NULL, lease_until = NULL, done_at = now()
        WHERE id = {item.Id} AND state = 'Running' AND lease = {item.Lease}
        """) == 1;

    /// <summary>Gives an item back after an error, to be tried again a little later.</summary>
    public async Task ReturnAsync(WorkItem item) => await db.Database.ExecuteSqlAsync(
        $"""
        UPDATE work_items SET state = 'Waiting', lease = NULL, lease_until = NULL, run_after = now() + {TimeSpan.FromSeconds(2 * item.Attempts)}
        WHERE id = {item.Id} AND state = 'Running' AND lease = {item.Lease}
          AND NOT EXISTS (SELECT 1 FROM work_items o WHERE o.kind = work_items.kind AND o.subject_id = work_items.subject_id AND o.state = 'Waiting')
        """);
}
