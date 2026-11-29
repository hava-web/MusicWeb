namespace MusicWeb.Api.Admin;

// Responses. No entity and no storage key ever leaves the admin API: images are reported as a flag.

public sealed record AdminArtistDto(
    Guid Id, string Name, string? Bio, bool IsVerified, bool IsHidden, bool HasImage, int TrackCount, int AlbumCount);

public sealed record AdminAlbumDto(
    Guid Id, string Title, Guid ArtistId, string ArtistName, int? ReleaseYear, bool IsHidden, bool HasCover, int TrackCount);

public sealed record AdminGenreDto(Guid Id, string Name, bool HasImage, int TrackCount);

public sealed record AdminTrackDto(
    Guid Id, string Title, int? TrackNumber, Guid AlbumId, string AlbumTitle, Guid ArtistId, string ArtistName,
    IReadOnlyList<Guid> ArtistIds, IReadOnlyList<Guid> GenreIds, int DurationMs, long PlaysCount, bool IsHidden, bool IsDeleted);

/// <summary><see cref="Title"/> is the target's name or title, or null when the target no longer exists.</summary>
public sealed record AdminShelfItemDto(string ItemType, Guid ItemId, int Position, string? Title);

public sealed record AdminShelfDto(Guid Id, string Title, int Position, IReadOnlyList<AdminShelfItemDto> Items);

// Requests. For PATCH, a property that is absent or null leaves the field unchanged.

public sealed record CreateArtistRequest(string? Name, string? Bio);
public sealed record PatchArtistRequest(string? Name, string? Bio, bool? IsVerified, bool? IsHidden);
public sealed record CreateAlbumRequest(string? Title, Guid? ArtistId, int? ReleaseYear);
public sealed record PatchAlbumRequest(string? Title, Guid? ArtistId, int? ReleaseYear, bool? IsHidden);
public sealed record GenreRequest(string? Name);
public sealed record PatchTrackRequest(
    string? Title, int? TrackNumber, Guid? AlbumId, List<Guid>? ArtistIds, List<Guid>? GenreIds, bool? IsHidden);
public sealed record ShelfRequest(string? Title, int? Position);
public sealed record ShelfItemRequest(string? ItemType, Guid? ItemId);
