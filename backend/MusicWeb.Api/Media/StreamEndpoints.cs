using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Media;

public enum StreamDecision { NotFound, Preview, Full }

/// <summary>The 30-second preview rule (spec 6.1). Pure, so the whole truth table is unit-tested.</summary>
public static class StreamAccess
{
    /// <summary>
    /// <see cref="StreamDecision.NotFound"/> when the track is missing, hidden, soft-deleted, or on a hidden
    /// album or artist (the same visibility as the catalog; this includes admins), or when its album or
    /// artist was not loaded (fail closed). Otherwise <see cref="StreamDecision.Full"/> only for a signed-in
    /// user with a verified email; guests and unverified users get <see cref="StreamDecision.Preview"/>.
    /// </summary>
    public static StreamDecision Decide(User? user, Track? track)
    {
        if (track is null || track.IsHidden || track.DeletedAt is not null
            || track.Album is not { IsHidden: false } || track.Artist is not { IsHidden: false })
            return StreamDecision.NotFound;
        return user is { EmailVerifiedAt: not null } ? StreamDecision.Full : StreamDecision.Preview;
    }
}

/// <summary>
/// <c>GET /api/tracks/{id}/stream</c> (spec 6.1). Authenticated by the session cookie (via
/// <see cref="CurrentUser"/>), checked on every request including range requests. The entitlement
/// decision picks exactly one storage key before storage is touched, so a guest request never reads,
/// opens or checks the full file, and range processing works against the chosen file's own length.
/// </summary>
public static class StreamEndpoints
{
    public static IEndpointRouteBuilder MapStreaming(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tracks/{id:guid}/stream", StreamAsync);
        return app;
    }

    private static async Task<IResult> StreamAsync(Guid id, HttpContext http, CurrentUser current, AppDbContext db,
        IMediaStorage storage, ILoggerFactory loggers, CancellationToken ct)
    {
        // The same URL serves different bytes to different users: no browser or proxy may cache it,
        // or a cached preview could be spliced with full-file ranges (or the reverse) after sign-in.
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Vary = "Cookie";

        var track = await db.Tracks.AsNoTracking()
            .Include(t => t.Album).Include(t => t.Artist)
            .SingleOrDefaultAsync(t => t.Id == id, ct);
        var decision = StreamAccess.Decide(current.User, track);
        if (decision == StreamDecision.NotFound) return Results.NotFound();

        var log = loggers.CreateLogger(typeof(StreamEndpoints).FullName!);
        var (key, prefix) = decision == StreamDecision.Full ? (track!.FullFileKey, "full/") : (track!.PreviewFileKey, "preview/");
        // Defence in depth against a bad row: a preview decision may only ever serve a preview/ key.
        if (!key.StartsWith(prefix, StringComparison.Ordinal) || ContentTypeFor(key) is not { } contentType)
        {
            log.LogError("Track {TrackId} has an unexpected {Kind} media key {Key}", id, decision, key);
            return Results.NotFound();
        }

        Stream? stream;
        try { stream = await storage.OpenReadAsync(key, ct); }
        catch (ArgumentException)
        {
            // Storage refused the key as unsafe: a bad row, never client input (the key comes from the DB).
            log.LogError("Track {TrackId} has an invalid media key {Key}", id, key);
            return Results.NotFound();
        }
        if (stream is null)
        {
            log.LogWarning("Media file missing for track {TrackId}: {Key}", id, key);
            return Results.NotFound();
        }
        // Results.File disposes the stream; range processing uses this stream's length only.
        return Results.File(stream, contentType, enableRangeProcessing: true);
    }

    private static string? ContentTypeFor(string key) => Path.GetExtension(key).ToLowerInvariant() switch
    {
        ".m4a" => "audio/mp4",
        ".mp3" => "audio/mpeg",
        _ => null,
    };
}
