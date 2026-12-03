using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Catalog;

public sealed class CatalogQueries(AppDbContext db)
{
    public const int SearchLimit = 20;
    public const int TopTracksLimit = 5;
    public const int GenreLimit = 200;
    public const int HomeChartLimit = 30;

    // Exclusion rules. A track is also excluded when its album or primary artist is hidden, so no
    // join can leak a row whose parent is hidden. Albums and artists are excluded when hidden.
    private static readonly Expression<Func<Track, bool>> TrackVisible = t =>
        !t.IsHidden && t.DeletedAt == null && !t.Album!.IsHidden && !t.Artist!.IsHidden;

    private IQueryable<Track> VisibleTracks => db.Tracks.AsNoTracking().Where(TrackVisible);
    private IQueryable<Album> VisibleAlbums => db.Albums.AsNoTracking().Where(a => !a.IsHidden && !a.Artist!.IsHidden);
    private IQueryable<Artist> VisibleArtists => db.Artists.AsNoTracking().Where(a => !a.IsHidden);

    // Final projections only: ImageUrls.For runs on the client after the key has been read, so the key
    // never reaches a DTO.
    private static readonly Expression<Func<Track, TrackDto>> ToTrackDto = t => new TrackDto(
        t.Id, t.Title, t.ArtistId, t.Artist!.Name, t.AlbumId, t.Album!.Title,
        ImageUrls.For(ImageKind.Album, t.AlbumId, t.Album.CoverKey), t.DurationMs, t.PlaysCount);

    private static readonly Expression<Func<Album, AlbumSummaryDto>> ToAlbumDto = a => new AlbumSummaryDto(
        a.Id, a.Title, a.ArtistId, a.Artist!.Name, a.ReleaseYear, ImageUrls.For(ImageKind.Album, a.Id, a.CoverKey));

    private static readonly Expression<Func<Artist, ArtistSummaryDto>> ToArtistDto = a => new ArtistSummaryDto(
        a.Id, a.Name, a.IsVerified, ImageUrls.For(ImageKind.Artist, a.Id, a.ImageKey));

    /// <summary>A track with this genre that passes <see cref="TrackVisible"/>.</summary>
    private IQueryable<Track> VisibleTracksOfGenre(Guid genreId) =>
        VisibleTracks.Where(t => db.TrackGenres.Any(tg => tg.TrackId == t.Id && tg.GenreId == genreId));

    /// <summary>Escapes LIKE wildcards (and the escape character itself) so the input matches literally.</summary>
    public static string EscapeLike(string s) =>
        s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<SearchResponse> SearchAsync(string? q, CancellationToken ct)
    {
        q = q?.Trim();
        if (string.IsNullOrEmpty(q)) return new SearchResponse([], [], []);
        var pattern = $"%{EscapeLike(q)}%";

        var tracks = await VisibleTracks.Where(t => EF.Functions.ILike(t.Title, pattern, "\\"))
            .OrderByDescending(t => t.PlaysCount).ThenBy(t => t.Title).ThenBy(t => t.Id)
            .Take(SearchLimit).Select(ToTrackDto).ToListAsync(ct);
        var albums = await VisibleAlbums.Where(a => EF.Functions.ILike(a.Title, pattern, "\\"))
            .OrderBy(a => a.Title).ThenBy(a => a.Id)
            .Take(SearchLimit).Select(ToAlbumDto).ToListAsync(ct);
        var artists = await VisibleArtists.Where(a => EF.Functions.ILike(a.Name, pattern, "\\"))
            .OrderBy(a => a.Name).ThenBy(a => a.Id)
            .Take(SearchLimit).Select(ToArtistDto).ToListAsync(ct);
        return new SearchResponse(tracks, albums, artists);
    }

    public async Task<ArtistPageDto?> GetArtistAsync(Guid id, CancellationToken ct)
    {
        var artist = await VisibleArtists.Where(a => a.Id == id).FirstOrDefaultAsync(ct);
        if (artist is null) return null;

        // Read through track_artists so featured tracks count too.
        var top = await VisibleTracks
            .Where(t => db.TrackArtists.Any(ta => ta.TrackId == t.Id && ta.ArtistId == id))
            .OrderByDescending(t => t.PlaysCount).ThenBy(t => t.Title).ThenBy(t => t.Id)
            .Take(TopTracksLimit).Select(ToTrackDto).ToListAsync(ct);
        var albums = await VisibleAlbums.Where(a => a.ArtistId == id)
            .OrderByDescending(a => a.ReleaseYear).ThenBy(a => a.Title).ThenBy(a => a.Id)
            .Select(ToAlbumDto).ToListAsync(ct);
        return new ArtistPageDto(artist.Id, artist.Name, artist.Bio, artist.IsVerified,
            ImageUrls.For(ImageKind.Artist, artist.Id, artist.ImageKey), top, albums);
    }

    public async Task<AlbumPageDto?> GetAlbumAsync(Guid id, CancellationToken ct)
    {
        var album = await VisibleAlbums.Where(a => a.Id == id).Select(ToAlbumDto).FirstOrDefaultAsync(ct);
        if (album is null) return null;
        // Tracks without a number go last.
        var tracks = await VisibleTracks.Where(t => t.AlbumId == id)
            .OrderBy(t => t.TrackNumber ?? int.MaxValue).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id).Select(ToTrackDto).ToListAsync(ct);
        return new AlbumPageDto(album.Id, album.Title, album.ArtistId, album.ArtistName, album.ReleaseYear, album.CoverUrl, tracks);
    }

    /// <summary>
    /// Home page content. <paramref name="filter"/> "all" (default) returns the curated shelves; "new" returns a
    /// single shelf of the newest visible albums (by when they were added); "chart" returns a single shelf of the
    /// most played visible tracks.
    /// </summary>
    public async Task<HomeResponse> GetHomeAsync(string filter, CancellationToken ct)
    {
        switch (filter)
        {
            case "new":
                var newest = await VisibleAlbums.OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Title).ThenBy(a => a.Id)
                    .Take(HomeChartLimit).Select(ToAlbumDto).ToListAsync(ct);
                return new HomeResponse([new ShelfDto(Guid.Empty, "Mới phát hành",
                    newest.Select(a => new ShelfItemDto("album", a.Id, a.Title, a.ArtistName, a.CoverUrl,
                        a.ArtistId, a.ArtistName, null, null, null)).ToList())]);
            case "chart":
                var top = await VisibleTracks.OrderByDescending(t => t.PlaysCount).ThenBy(t => t.Title).ThenBy(t => t.Id)
                    .Take(HomeChartLimit).Select(ToTrackDto).ToListAsync(ct);
                return new HomeResponse([new ShelfDto(Guid.Empty, "Bảng xếp hạng",
                    top.Select(t => new ShelfItemDto("track", t.Id, t.Title, t.ArtistName, t.CoverUrl,
                        t.ArtistId, t.ArtistName, t.AlbumId, t.AlbumTitle, t.DurationMs)).ToList())]);
        }


        var shelves = await db.Shelves.AsNoTracking().OrderBy(s => s.Position).ThenBy(s => s.Id).ToListAsync(ct);
        var items = await db.ShelfItems.AsNoTracking().OrderBy(i => i.Position).ThenBy(i => i.Id).ToListAsync(ct);

        // One batched lookup per item kind. Items whose target is missing or excluded simply do not
        // resolve and are skipped; Playlist items are not part of the public catalog and are skipped too.
        var trackIds = items.Where(i => i.ItemType == ShelfItemType.Track).Select(i => i.ItemId).Distinct().ToList();
        var albumIds = items.Where(i => i.ItemType == ShelfItemType.Album).Select(i => i.ItemId).Distinct().ToList();
        var artistIds = items.Where(i => i.ItemType == ShelfItemType.Artist).Select(i => i.ItemId).Distinct().ToList();

        var tracks = (await VisibleTracks.Where(t => trackIds.Contains(t.Id)).Select(ToTrackDto).ToListAsync(ct))
            .ToDictionary(t => t.Id, t => new ShelfItemDto("track", t.Id, t.Title, t.ArtistName, t.CoverUrl,
                t.ArtistId, t.ArtistName, t.AlbumId, t.AlbumTitle, t.DurationMs));
        var albums = (await VisibleAlbums.Where(a => albumIds.Contains(a.Id)).Select(ToAlbumDto).ToListAsync(ct))
            .ToDictionary(a => a.Id, a => new ShelfItemDto("album", a.Id, a.Title, a.ArtistName, a.CoverUrl,
                a.ArtistId, a.ArtistName, null, null, null));
        var artists = (await VisibleArtists.Where(a => artistIds.Contains(a.Id)).Select(ToArtistDto).ToListAsync(ct))
            .ToDictionary(a => a.Id, a => new ShelfItemDto("artist", a.Id, a.Name, null, a.ImageUrl, null, null, null, null, null));

        ShelfItemDto? Resolve(ShelfItem i)
        {
            var map = i.ItemType switch
            {
                ShelfItemType.Track => tracks,
                ShelfItemType.Album => albums,
                ShelfItemType.Artist => artists,
                _ => null,
            };
            return map is not null && map.TryGetValue(i.ItemId, out var dto) ? dto : null;
        }

        var byShelf = items.GroupBy(i => i.ShelfId).ToDictionary(g => g.Key, g => g.ToList());
        return new HomeResponse(shelves.Select(s => new ShelfDto(
            s.Id, s.Title,
            (byShelf.TryGetValue(s.Id, out var list) ? list : []).Select(Resolve).OfType<ShelfItemDto>().ToList())).ToList());
    }

    /// <summary>
    /// Genres sorted by name, at most <see cref="GenreLimit"/>. Unless <paramref name="all"/>, only genres
    /// with at least one visible track.
    /// </summary>
    public async Task<IReadOnlyList<GenreDto>> GetGenresAsync(bool all, CancellationToken ct)
    {
        var query = db.Genres.AsNoTracking();
        if (!all)
            query = query.Where(g => db.Tracks.Where(TrackVisible).Any(t => db.TrackGenres.Any(tg => tg.TrackId == t.Id && tg.GenreId == g.Id)));
        return await query.OrderBy(g => g.Name).ThenBy(g => g.Id).Take(GenreLimit)
            .Select(g => new GenreDto(g.Id, g.Name, ImageUrls.HasImage(ImageKind.Genre, g.ImageKey), ImageUrls.For(ImageKind.Genre, g.Id, g.ImageKey)))
            .ToListAsync(ct);
    }

    /// <summary>Visible tracks of a genre, most played first; null when the genre does not exist.</summary>
    public async Task<Admin.PagedResponse<TrackDto>?> GetGenreTracksAsync(Guid id, int page, int pageSize, CancellationToken ct)
    {
        if (!await db.Genres.AnyAsync(g => g.Id == id, ct)) return null;
        var query = VisibleTracksOfGenre(id);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(t => t.PlaysCount).ThenBy(t => t.Title).ThenBy(t => t.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(ToTrackDto).ToListAsync(ct);
        return new Admin.PagedResponse<TrackDto>(items, page, pageSize, total);
    }

    public Task<bool> IsTrackVisibleAsync(Guid id, CancellationToken ct) => VisibleTracks.AnyAsync(t => t.Id == id, ct);
}
