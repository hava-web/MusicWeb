using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;

namespace MusicWeb.Api.Catalog;

/// <summary>
/// Counts plays (spec 2): <c>tracks.plays_count</c> grows by at most 1 per user per track per
/// <see cref="Window"/>. The time of the last counted play lives in <c>track_play_marks</c>
/// (primary key user_id, track_id).
/// </summary>
public sealed class PlayCounter(AppDbContext db, TimeProvider clock)
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

    /// <summary>
    /// One statement, so concurrent calls cannot double count: the upsert inserts the mark, or moves it
    /// forward only when the previous counted play is at least <see cref="Window"/> old; the row lock it
    /// takes serialises racing calls for the same (user, track). The counter is incremented only when the
    /// upsert returned a row. Returns true when the play was counted.
    /// </summary>
    public async Task<bool> RecordAsync(Guid userId, Guid trackId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var threshold = now - Window;
        var updated = await db.Database.ExecuteSqlAsync($"""
            WITH mark AS (
                INSERT INTO track_play_marks (user_id, track_id, last_counted_at)
                VALUES ({userId}, {trackId}, {now})
                ON CONFLICT (user_id, track_id) DO UPDATE SET last_counted_at = EXCLUDED.last_counted_at
                WHERE track_play_marks.last_counted_at <= {threshold}
                RETURNING 1
            )
            UPDATE tracks SET plays_count = plays_count + 1
            WHERE id = {trackId} AND EXISTS (SELECT 1 FROM mark)
            """, ct);
        return updated == 1;
    }
}
