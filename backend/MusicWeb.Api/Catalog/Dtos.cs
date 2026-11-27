namespace MusicWeb.Api.Catalog;

public sealed record TrackDto(
    Guid Id, string Title, Guid ArtistId, string ArtistName, Guid AlbumId, string AlbumTitle,
    string? CoverKey, int DurationMs, long PlaysCount);

public sealed record AlbumSummaryDto(Guid Id, string Title, Guid ArtistId, string ArtistName, int? ReleaseYear, string? CoverKey);

public sealed record ArtistSummaryDto(Guid Id, string Name, string? ImageKey);

public sealed record SearchResponse(
    IReadOnlyList<TrackDto> Tracks, IReadOnlyList<AlbumSummaryDto> Albums, IReadOnlyList<ArtistSummaryDto> Artists);

public sealed record ArtistPageDto(
    Guid Id, string Name, string? Bio, string? ImageKey,
    IReadOnlyList<TrackDto> TopTracks, IReadOnlyList<AlbumSummaryDto> Albums);

public sealed record AlbumPageDto(
    Guid Id, string Title, Guid ArtistId, string ArtistName, int? ReleaseYear, string? CoverKey,
    IReadOnlyList<TrackDto> Tracks);

/// <summary>One shelf entry. <c>Type</c> is "track", "album" or "artist"; <c>Title</c> is the name for artists.</summary>
public sealed record ShelfItemDto(
    string Type, Guid Id, string Title, string? Subtitle, string? ImageKey, Guid? AlbumId, int? DurationMs);

public sealed record ShelfDto(Guid Id, string Title, IReadOnlyList<ShelfItemDto> Items);

public sealed record HomeResponse(IReadOnlyList<ShelfDto> Shelves);
