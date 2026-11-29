using Microsoft.EntityFrameworkCore;
using Npgsql;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Library;

public sealed record PlaylistNameRequest(string? Name);
public sealed record AddPlaylistTrackRequest(Guid? TrackId, int? Position);
public sealed record ReorderRequest(List<Guid>? TrackIds);
public sealed record MembershipDto(bool Active);
/// <summary>Liked track. When unavailable (hidden/deleted, or on a hidden album/artist) only the id is filled.</summary>
public sealed record LikedTrackDto(Guid Id, bool IsAvailable, string? Title, Guid? AlbumId, string? ArtistName, int? DurationMs);
public sealed record SavedAlbumDto(Guid Id, string Title, string? CoverUrl, string ArtistName);
public sealed record FollowedArtistDto(Guid Id, string Name, string? ImageUrl);

public static class LibraryEndpoints
{
    public const int ListLimit = 500;
    public const string LimitMessage = "Đã đạt giới hạn.";
    private const string BadNameMessage = "Tên playlist phải dài 1 đến 100 ký tự và không chứa ký tự điều khiển.";

    public static IServiceCollection AddLibrary(this IServiceCollection services) =>
        services.AddScoped<PlaylistService>();

    /// <summary>
    /// Signed-in, verified accounts only: anonymous callers and unverified users get 401. Applied to the
    /// whole /api/me group, so a new endpoint there cannot forget the check.
    /// </summary>
    public static TBuilder RequireVerifiedUser<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var current = ctx.HttpContext.RequestServices.GetRequiredService<CurrentUser>();
            if (current.User is not { EmailVerifiedAt: not null }) return Results.Unauthorized();
            return await next(ctx);
        });

    public static IEndpointRouteBuilder MapLibrary(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me").RequireVerifiedUser();

        // Liked tracks, saved albums and follows: composite keys, idempotent PUT, DELETE of a missing row is 204.
        // Library views (spec 7.5): newest first, capped. Tracks keep their row but flag availability; hidden
        // albums and artists are omitted.
        me.MapGet("/liked", async (CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            var rows = await db.LikedTracks.AsNoTracking().Where(x => x.UserId == uid)
                .OrderByDescending(x => x.LikedAt).ThenBy(x => x.TrackId).Take(ListLimit)
                .Select(x => new
                {
                    x.TrackId,
                    Available = !x.Track!.IsHidden && x.Track.DeletedAt == null && !x.Track.Album!.IsHidden && !x.Track.Artist!.IsHidden,
                    x.Track.Title, x.Track.AlbumId, ArtistName = x.Track.Artist!.Name, x.Track.DurationMs,
                }).ToListAsync(ct);
            return Results.Ok(rows.Select(r => r.Available
                ? new LikedTrackDto(r.TrackId, true, r.Title, r.AlbumId, r.ArtistName, r.DurationMs)
                : new LikedTrackDto(r.TrackId, false, null, null, null, null)).ToList());
        });
        me.MapGet("/saved-albums", async (CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            return Results.Ok(await db.SavedAlbums.AsNoTracking()
                .Where(x => x.UserId == uid && !x.Album!.IsHidden && !x.Album.Artist!.IsHidden)
                .OrderByDescending(x => x.SavedAt).ThenBy(x => x.AlbumId).Take(ListLimit)
                .Select(x => new SavedAlbumDto(x.AlbumId, x.Album!.Title,
                    ImageUrls.For(ImageKind.Album, x.AlbumId, x.Album.CoverKey), x.Album.Artist!.Name))
                .ToListAsync(ct));
        });
        me.MapGet("/follows", async (CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            return Results.Ok(await db.FollowedArtists.AsNoTracking()
                .Where(x => x.UserId == uid && !x.Artist!.IsHidden)
                .OrderByDescending(x => x.FollowedAt).ThenBy(x => x.ArtistId).Take(ListLimit)
                .Select(x => new FollowedArtistDto(x.ArtistId, x.Artist!.Name, ImageUrls.For(ImageKind.Artist, x.ArtistId, x.Artist.ImageKey)))
                .ToListAsync(ct));
        });

        me.MapGet("/liked/{trackId:guid}", async (Guid trackId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(new MembershipDto(await db.LikedTracks.AnyAsync(x => x.UserId == u.User!.Id && x.TrackId == trackId, ct))));
        me.MapPut("/liked/{trackId:guid}", async (Guid trackId, CurrentUser u, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            if (!await db.Tracks.AnyAsync(t => t.Id == trackId && !t.IsHidden && t.DeletedAt == null
                    && !t.Album!.IsHidden && !t.Artist!.IsHidden, ct))
                return Results.NotFound();
            await InsertIdempotentAsync(db, () => db.LikedTracks.AnyAsync(x => x.UserId == uid && x.TrackId == trackId, ct),
                new LikedTrack { UserId = uid, TrackId = trackId, LikedAt = clock.GetUtcNow().UtcDateTime }, ct);
            return Results.NoContent();
        });
        me.MapDelete("/liked/{trackId:guid}", async (Guid trackId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            await db.LikedTracks.Where(x => x.UserId == u.User!.Id && x.TrackId == trackId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        me.MapGet("/saved-albums/{albumId:guid}", async (Guid albumId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(new MembershipDto(await db.SavedAlbums.AnyAsync(x => x.UserId == u.User!.Id && x.AlbumId == albumId, ct))));
        me.MapPut("/saved-albums/{albumId:guid}", async (Guid albumId, CurrentUser u, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            if (!await db.Albums.AnyAsync(a => a.Id == albumId && !a.IsHidden && !a.Artist!.IsHidden, ct))
                return Results.NotFound();
            await InsertIdempotentAsync(db, () => db.SavedAlbums.AnyAsync(x => x.UserId == uid && x.AlbumId == albumId, ct),
                new SavedAlbum { UserId = uid, AlbumId = albumId, SavedAt = clock.GetUtcNow().UtcDateTime }, ct);
            return Results.NoContent();
        });
        me.MapDelete("/saved-albums/{albumId:guid}", async (Guid albumId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            await db.SavedAlbums.Where(x => x.UserId == u.User!.Id && x.AlbumId == albumId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        me.MapGet("/follows/{artistId:guid}", async (Guid artistId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
            Results.Ok(new MembershipDto(await db.FollowedArtists.AnyAsync(x => x.UserId == u.User!.Id && x.ArtistId == artistId, ct))));
        me.MapPut("/follows/{artistId:guid}", async (Guid artistId, CurrentUser u, AppDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var uid = u.User!.Id;
            if (!await db.Artists.AnyAsync(a => a.Id == artistId && !a.IsHidden, ct)) return Results.NotFound();
            await InsertIdempotentAsync(db, () => db.FollowedArtists.AnyAsync(x => x.UserId == uid && x.ArtistId == artistId, ct),
                new FollowedArtist { UserId = uid, ArtistId = artistId, FollowedAt = clock.GetUtcNow().UtcDateTime }, ct);
            return Results.NoContent();
        });
        me.MapDelete("/follows/{artistId:guid}", async (Guid artistId, CurrentUser u, AppDbContext db, CancellationToken ct) =>
        {
            await db.FollowedArtists.Where(x => x.UserId == u.User!.Id && x.ArtistId == artistId).ExecuteDeleteAsync(ct);
            return Results.NoContent();
        });

        // Playlists. Every service call carries the caller's id; another user's playlist is a 404.
        var pl = me.MapGroup("/playlists");
        pl.MapGet("", async (CurrentUser u, PlaylistService s, CancellationToken ct) =>
            Results.Ok(await s.ListAsync(u.User!.Id, ct)));
        pl.MapGet("/{id:guid}", async (Guid id, CurrentUser u, PlaylistService s, CancellationToken ct) =>
            await s.GetAsync(u.User!.Id, id, ct) is { } p ? Results.Ok(p) : Results.NotFound());
        pl.MapPost("", async (PlaylistNameRequest req, CurrentUser u, PlaylistService s, CancellationToken ct) =>
        {
            if (PlaylistService.NormalizeName(req.Name) is not { } name) return Results.BadRequest(new MessageResponse(BadNameMessage));
            var (result, created) = await s.CreateAsync(u.User!.Id, name, ct);
            return result == PlaylistResult.LimitReached
                ? Results.Conflict(new MessageResponse(LimitMessage))
                : Results.Created($"/api/me/playlists/{created!.Id}", created);
        });
        pl.MapPatch("/{id:guid}", async (Guid id, PlaylistNameRequest req, CurrentUser u, PlaylistService s, CancellationToken ct) =>
        {
            if (PlaylistService.NormalizeName(req.Name) is not { } name) return Results.BadRequest(new MessageResponse(BadNameMessage));
            return await s.RenameAsync(u.User!.Id, id, name, ct) == PlaylistResult.Ok ? Results.NoContent() : Results.NotFound();
        });
        pl.MapDelete("/{id:guid}", async (Guid id, CurrentUser u, PlaylistService s, CancellationToken ct) =>
        {
            return await s.DeleteAsync(u.User!.Id, id, ct) == PlaylistResult.Ok ? Results.NoContent() : Results.NotFound();
        });
        pl.MapPost("/{id:guid}/tracks", async (Guid id, AddPlaylistTrackRequest req, CurrentUser u, PlaylistService s, CancellationToken ct) =>
        {
            if (req.TrackId is not { } trackId || req.Position < 0) return Results.BadRequest(new MessageResponse("Yêu cầu không hợp lệ."));
            return await s.AddTrackAsync(u.User!.Id, id, trackId, req.Position, ct) switch
            {
                PlaylistResult.Ok => Results.NoContent(),
                PlaylistResult.NotFound => Results.NotFound(),
                PlaylistResult.LimitReached => Results.Conflict(new MessageResponse(LimitMessage)),
                PlaylistResult.AlreadyInPlaylist => Results.Conflict(new MessageResponse("Bài hát đã có trong playlist.")),
                _ => Results.BadRequest(new MessageResponse("Không thể thêm bài hát này.")),
            };
        });
        pl.MapDelete("/{id:guid}/tracks/{trackId:guid}", async (Guid id, Guid trackId, CurrentUser u, PlaylistService s, CancellationToken ct) =>
            await s.RemoveTrackAsync(u.User!.Id, id, trackId, ct) == PlaylistResult.Ok ? Results.NoContent() : Results.NotFound());
        pl.MapPut("/{id:guid}/order", async (Guid id, ReorderRequest req, CurrentUser u, PlaylistService s, CancellationToken ct) =>
        {
            if (req.TrackIds is null) return Results.BadRequest(new MessageResponse("Yêu cầu không hợp lệ."));
            return await s.ReorderAsync(u.User!.Id, id, req.TrackIds, ct) switch
            {
                PlaylistResult.Ok => Results.NoContent(),
                PlaylistResult.NotFound => Results.NotFound(),
                _ => Results.BadRequest(new MessageResponse("Thứ tự không hợp lệ.")),
            };
        });
        return app;
    }

    /// <summary>Inserts unless present; a concurrent duplicate insert (unique violation) counts as success.</summary>
    private static async Task InsertIdempotentAsync<T>(AppDbContext db, Func<Task<bool>> exists, T row, CancellationToken ct) where T : class
    {
        if (await exists()) return;
        db.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(row).State = EntityState.Detached;
        }
    }
}
