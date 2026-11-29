using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Library;

public enum PlaylistResult { Ok, NotFound, TrackUnavailable, LimitReached, AlreadyInPlaylist, InvalidOrder }

public sealed record PlaylistSummaryDto(Guid Id, string Name, int TrackCount, DateTime CreatedAt);

/// <summary>One playlist row. Unavailable tracks (hidden/deleted, or on a hidden album/artist) carry no metadata.</summary>
public sealed record PlaylistTrackDto(
    Guid TrackId, int Position, bool IsAvailable, string? Title, Guid? ArtistId, string? ArtistName,
    Guid? AlbumId, string? AlbumTitle, string? CoverUrl, int? DurationMs);

public sealed record PlaylistDto(Guid Id, string Name, DateTime CreatedAt, IReadOnlyList<PlaylistTrackDto> Tracks);

/// <summary>
/// Playlist rules (spec 7.6). Every lookup filters by the owner's user id. Limit checks and writes run in
/// one transaction that first locks the owning row (the user for the 200-playlist cap, the playlist for the
/// 500-track cap) so concurrent requests cannot both pass the count check.
/// </summary>
public sealed class PlaylistService(AppDbContext db, TimeProvider clock)
{
    public const int MaxTracksPerPlaylist = 500;
    public const int MaxPlaylistsPerUser = 200;
    public const int MaxNameLength = 100;

    /// <summary>Trimmed name, or null when empty, too long, or containing control characters.</summary>
    public static string? NormalizeName(string? name)
    {
        var n = name?.Trim();
        if (string.IsNullOrEmpty(n) || n.Length > MaxNameLength || n.Any(char.IsControl)) return null;
        return n;
    }

    public async Task<IReadOnlyList<PlaylistSummaryDto>> ListAsync(Guid userId, CancellationToken ct) =>
        await db.Playlists.AsNoTracking().Where(p => p.UserId == userId)
            .OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Take(MaxPlaylistsPerUser)
            .Select(p => new PlaylistSummaryDto(p.Id, p.Name,
                db.PlaylistTracks.Count(pt => pt.PlaylistId == p.Id), p.CreatedAt))
            .ToListAsync(ct);

    public async Task<PlaylistDto?> GetAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var p = await db.Playlists.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (p is null) return null;
        var rows = await db.PlaylistTracks.AsNoTracking().Where(pt => pt.PlaylistId == id)
            .OrderBy(pt => pt.Position).Take(MaxTracksPerPlaylist)
            .Select(pt => new
            {
                pt.TrackId, pt.Position,
                Available = !pt.Track!.IsHidden && pt.Track.DeletedAt == null && !pt.Track.Album!.IsHidden && !pt.Track.Artist!.IsHidden,
                pt.Track.Title, pt.Track.ArtistId, ArtistName = pt.Track.Artist!.Name,
                pt.Track.AlbumId, AlbumTitle = pt.Track.Album!.Title, pt.Track.Album.CoverKey, pt.Track.DurationMs,
            }).ToListAsync(ct);
        var tracks = rows.Select(r => r.Available
            ? new PlaylistTrackDto(r.TrackId, r.Position, true, r.Title, r.ArtistId, r.ArtistName, r.AlbumId, r.AlbumTitle, ImageUrls.For(ImageKind.Album, r.AlbumId, r.CoverKey), r.DurationMs)
            : new PlaylistTrackDto(r.TrackId, r.Position, false, null, null, null, null, null, null, null)).ToList();
        return new PlaylistDto(p.Id, p.Name, p.CreatedAt, tracks);
    }

    public async Task<(PlaylistResult Result, PlaylistSummaryDto? Playlist)> CreateAsync(Guid userId, string name, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM users WHERE id = {userId} FOR UPDATE", ct);
        if (await db.Playlists.CountAsync(p => p.UserId == userId, ct) >= MaxPlaylistsPerUser)
            return (PlaylistResult.LimitReached, null);
        var p = new Playlist { Id = Guid.NewGuid(), UserId = userId, Name = name, CreatedAt = clock.GetUtcNow().UtcDateTime };
        db.Playlists.Add(p);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (PlaylistResult.Ok, new PlaylistSummaryDto(p.Id, p.Name, 0, p.CreatedAt));
    }

    public async Task<PlaylistResult> RenameAsync(Guid userId, Guid id, string name, CancellationToken ct)
    {
        var p = await db.Playlists.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct);
        if (p is null) return PlaylistResult.NotFound;
        p.Name = name;
        await db.SaveChangesAsync(ct);
        return PlaylistResult.Ok;
    }

    public async Task<PlaylistResult> DeleteAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var n = await db.Playlists.Where(x => x.Id == id && x.UserId == userId).ExecuteDeleteAsync(ct);
        return n == 0 ? PlaylistResult.NotFound : PlaylistResult.Ok;
    }

    /// <summary>Locks the playlist row (owner-filtered) inside the current transaction; false when not the caller's.</summary>
    private async Task<bool> LockOwnedAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<Guid>(
            $"SELECT id AS \"Value\" FROM playlists WHERE id = {id} AND user_id = {userId} FOR UPDATE").ToListAsync(ct);
        return rows.Count == 1;
    }

    public async Task<PlaylistResult> AddTrackAsync(Guid userId, Guid playlistId, Guid trackId, int? position, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOwnedAsync(userId, playlistId, ct)) return PlaylistResult.NotFound;

        var visible = await db.Tracks.AnyAsync(t => t.Id == trackId && !t.IsHidden && t.DeletedAt == null
            && !t.Album!.IsHidden && !t.Artist!.IsHidden, ct);
        if (!visible) return PlaylistResult.TrackUnavailable;

        var rows = await db.PlaylistTracks.Where(pt => pt.PlaylistId == playlistId).OrderBy(pt => pt.Position).ToListAsync(ct);
        if (rows.Any(r => r.TrackId == trackId)) return PlaylistResult.AlreadyInPlaylist;
        if (rows.Count >= MaxTracksPerPlaylist) return PlaylistResult.LimitReached;

        var at = Math.Clamp(position ?? rows.Count, 0, rows.Count);
        var added = new PlaylistTrack { PlaylistId = playlistId, TrackId = trackId, AddedAt = clock.GetUtcNow().UtcDateTime };
        rows.Insert(at, added);
        Renumber(rows);
        db.PlaylistTracks.Add(added);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return PlaylistResult.Ok;
    }

    /// <summary>Removes the track (a missing track is a no-op) and rebuilds contiguous positions.</summary>
    public async Task<PlaylistResult> RemoveTrackAsync(Guid userId, Guid playlistId, Guid trackId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOwnedAsync(userId, playlistId, ct)) return PlaylistResult.NotFound;
        var rows = await db.PlaylistTracks.Where(pt => pt.PlaylistId == playlistId).OrderBy(pt => pt.Position).ToListAsync(ct);
        var gone = rows.FirstOrDefault(r => r.TrackId == trackId);
        if (gone is not null)
        {
            db.PlaylistTracks.Remove(gone);
            rows.Remove(gone);
            Renumber(rows);
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return PlaylistResult.Ok;
    }

    /// <summary>The ids must be exactly the playlist's current tracks, each once.</summary>
    public async Task<PlaylistResult> ReorderAsync(Guid userId, Guid playlistId, IReadOnlyList<Guid> trackIds, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await LockOwnedAsync(userId, playlistId, ct)) return PlaylistResult.NotFound;
        var rows = await db.PlaylistTracks.Where(pt => pt.PlaylistId == playlistId).ToListAsync(ct);
        if (trackIds.Count != rows.Count || trackIds.Distinct().Count() != trackIds.Count
            || !rows.Select(r => r.TrackId).ToHashSet().SetEquals(trackIds))
            return PlaylistResult.InvalidOrder;
        var byId = rows.ToDictionary(r => r.TrackId);
        Renumber(trackIds.Select(id => byId[id]).ToList());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return PlaylistResult.Ok;
    }

    private static void Renumber(List<PlaylistTrack> rows)
    {
        for (var i = 0; i < rows.Count; i++) rows[i].Position = i;
    }
}
