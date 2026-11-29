namespace MusicWeb.Api.Catalog;

// Public catalog responses. Images are exposed only as `/api/images/{kind}/{id}` URLs (or null when the
// owner has no stored image); storage keys never leave the API.

public sealed record TrackDto(
    Guid Id, string Title, Guid ArtistId, string ArtistName, Guid AlbumId, string AlbumTitle,
    string? CoverUrl, int DurationMs, long PlaysCount);

public sealed record AlbumSummaryDto(Guid Id, string Title, Guid ArtistId, string ArtistName, int? ReleaseYear, string? CoverUrl);

public sealed record ArtistSummaryDto(Guid Id, string Name, bool IsVerified, string? ImageUrl);

public sealed record SearchResponse(
    IReadOnlyList<TrackDto> Tracks, IReadOnlyList<AlbumSummaryDto> Albums, IReadOnlyList<ArtistSummaryDto> Artists);

public sealed record ArtistPageDto(
    Guid Id, string Name, string? Bio, bool IsVerified, string? ImageUrl,
    IReadOnlyList<TrackDto> TopTracks, IReadOnlyList<AlbumSummaryDto> Albums);

public sealed record AlbumPageDto(
    Guid Id, string Title, Guid ArtistId, string ArtistName, int? ReleaseYear, string? CoverUrl,
    IReadOnlyList<TrackDto> Tracks);

/// <summary>
/// One shelf entry. <c>Type</c> is "track", "album" or "artist"; <c>Title</c> is the name for artists.
/// <c>ImageUrl</c> is the album cover (track, album) or the artist image. <c>ArtistId</c>/<c>ArtistName</c>
/// are set for tracks and albums, <c>AlbumId</c>/<c>AlbumTitle</c>/<c>DurationMs</c> for tracks only.
/// </summary>
public sealed record ShelfItemDto(
    string Type, Guid Id, string Title, string? Subtitle, string? ImageUrl,
    Guid? ArtistId, string? ArtistName, Guid? AlbumId, string? AlbumTitle, int? DurationMs);

public sealed record ShelfDto(Guid Id, string Title, IReadOnlyList<ShelfItemDto> Items);

public sealed record HomeResponse(IReadOnlyList<ShelfDto> Shelves);

public sealed record GenreDto(Guid Id, string Name, bool HasImage, string? ImageUrl);
