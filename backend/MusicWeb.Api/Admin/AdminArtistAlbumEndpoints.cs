using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;
using static MusicWeb.Api.Admin.AdminHttp;

namespace MusicWeb.Api.Admin;

/// <summary>
/// Admin artists and albums (B2): create, patch, image / cover upload and paged lists. Hidden rows are
/// included in admin lists. Mapped on the admin group, so <c>RequireAdmin</c> and the global anti-forgery
/// check apply.
/// </summary>
public static class AdminArtistAlbumEndpoints
{
    public const int MaxNameLength = 200;
    public const int MaxBioLength = 5000;
    public const int MinYear = 1000;
    public const int MaxYear = 9999;

    public static RouteGroupBuilder MapAdminArtistsAndAlbums(this RouteGroupBuilder admin)
    {
        admin.MapGet("/artists", ListArtistsAsync);
        admin.MapPost("/artists", CreateArtistAsync);
        admin.MapPatch("/artists/{id:guid}", PatchArtistAsync);
        admin.MapPut("/artists/{id:guid}/image", PutArtistImageAsync);

        admin.MapGet("/albums", ListAlbumsAsync);
        admin.MapPost("/albums", CreateAlbumAsync);
        admin.MapPatch("/albums/{id:guid}", PatchAlbumAsync);
        admin.MapPut("/albums/{id:guid}/cover", PutAlbumCoverAsync);
        return admin;
    }

    // ---------- artists ----------

    private static Expression<Func<Artist, AdminArtistDto>> ArtistDto(AppDbContext db) => a => new AdminArtistDto(
        a.Id, a.Name, a.Bio, a.IsVerified, a.IsHidden, a.ImageKey != null,
        db.TrackArtists.Count(ta => ta.ArtistId == a.Id && ta.Track!.DeletedAt == null),
        db.Albums.Count(al => al.ArtistId == a.Id));

    private static Task<AdminArtistDto> LoadArtistAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Artists.AsNoTracking().Where(a => a.Id == id).Select(ArtistDto(db)).SingleAsync(ct);

    private static async Task<IResult> ListArtistsAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        if (!TryReadListQuery(request, out var page, out var size, out var like)) return BadRequest(BadPagingMessage);
        var query = db.Artists.AsNoTracking();
        if (like is not null) query = query.Where(a => EF.Functions.ILike(a.Name, like, "\\"));
        var total = await query.CountAsync(ct);
        return Results.Ok(await PageAsync(query.OrderBy(a => a.Name).ThenBy(a => a.Id).Select(ArtistDto(db)), total, page, size, ct));
    }

    private static async Task<IResult> CreateArtistAsync(HttpRequest request, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<CreateArtistRequest>(request, ct);
        if (error is not null) return error;
        if (CleanName(body!.Name, MaxNameLength) is not { } name) return BadRequest("Tên nghệ sĩ là bắt buộc (tối đa 200 ký tự).");
        var bio = CleanText(body.Bio, MaxBioLength, out var bioOk);
        if (!bioOk) return BadRequest("Giới thiệu không hợp lệ (tối đa 5000 ký tự).");

        var artist = new Artist { Id = Guid.NewGuid(), Name = name, Bio = bio, CreatedAt = clock.GetUtcNow().UtcDateTime };
        db.Artists.Add(artist);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/admin/artists/{artist.Id}", await LoadArtistAsync(db, artist.Id, ct));
    }

    private static async Task<IResult> PatchArtistAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<PatchArtistRequest>(request, ct);
        if (error is not null) return error;
        var artist = await db.Artists.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (artist is null) return NotFound();

        if (body!.Name is not null)
        {
            if (CleanName(body.Name, MaxNameLength) is not { } name) return BadRequest("Tên nghệ sĩ là bắt buộc (tối đa 200 ký tự).");
            artist.Name = name;
        }
        if (body.Bio is not null)
        {
            // An empty bio clears it.
            var bio = CleanText(body.Bio, MaxBioLength, out var bioOk);
            if (!bioOk) return BadRequest("Giới thiệu không hợp lệ (tối đa 5000 ký tự).");
            artist.Bio = bio;
        }
        if (body.IsVerified is { } verified) artist.IsVerified = verified;
        if (body.IsHidden is { } hidden) artist.IsHidden = hidden;
        await db.SaveChangesAsync(ct);
        return Results.Ok(await LoadArtistAsync(db, id, ct));
    }

    private static async Task<IResult> PutArtistImageAsync(
        Guid id, HttpContext http, AppDbContext db, IImageStore images, IMediaStorage storage, ILoggerFactory loggers, CancellationToken ct)
    {
        var artist = await db.Artists.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (artist is null) return NotFound();
        var error = await SaveImageAsync(http, "image", ImageKind.Artist, id, artist.ImageKey, async key =>
        {
            artist.ImageKey = key;
            await db.SaveChangesAsync(CancellationToken.None);
        }, images, storage, loggers.CreateLogger(typeof(AdminArtistAlbumEndpoints)), ct);
        return error ?? Results.Ok(await LoadArtistAsync(db, id, CancellationToken.None));
    }

    // ---------- albums ----------

    private static Expression<Func<Album, AdminAlbumDto>> AlbumDto(AppDbContext db) => a => new AdminAlbumDto(
        a.Id, a.Title, a.ArtistId, a.Artist!.Name, a.ReleaseYear, a.IsHidden, a.CoverKey != null,
        db.Tracks.Count(t => t.AlbumId == a.Id && t.DeletedAt == null));

    private static Task<AdminAlbumDto> LoadAlbumAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Albums.AsNoTracking().Where(a => a.Id == id).Select(AlbumDto(db)).SingleAsync(ct);

    private static async Task<IResult> ListAlbumsAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        if (!TryReadListQuery(request, out var page, out var size, out var like)) return BadRequest(BadPagingMessage);
        var query = db.Albums.AsNoTracking();
        if (like is not null) query = query.Where(a => EF.Functions.ILike(a.Title, like, "\\"));
        var total = await query.CountAsync(ct);
        return Results.Ok(await PageAsync(query.OrderBy(a => a.Title).ThenBy(a => a.Id).Select(AlbumDto(db)), total, page, size, ct));
    }

    private static bool ValidYear(int? year) => year is null or (>= MinYear and <= MaxYear);

    private static async Task<IResult> CreateAlbumAsync(HttpRequest request, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<CreateAlbumRequest>(request, ct);
        if (error is not null) return error;
        if (CleanName(body!.Title, MaxNameLength) is not { } title) return BadRequest("Tên album là bắt buộc (tối đa 200 ký tự).");
        if (!ValidYear(body.ReleaseYear)) return BadRequest("Năm phát hành không hợp lệ.");
        if (body.ArtistId is not { } artistId || !await db.Artists.AnyAsync(a => a.Id == artistId, ct))
            return BadRequest("Nghệ sĩ không tồn tại.");

        var album = new Album
        {
            Id = Guid.NewGuid(), Title = title, ArtistId = artistId, ReleaseYear = body.ReleaseYear,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.Albums.Add(album);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/admin/albums/{album.Id}", await LoadAlbumAsync(db, album.Id, ct));
    }

    private static async Task<IResult> PatchAlbumAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<PatchAlbumRequest>(request, ct);
        if (error is not null) return error;
        var album = await db.Albums.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (album is null) return NotFound();

        if (body!.Title is not null)
        {
            if (CleanName(body.Title, MaxNameLength) is not { } title) return BadRequest("Tên album là bắt buộc (tối đa 200 ký tự).");
            album.Title = title;
        }
        if (body.ReleaseYear is not null)
        {
            if (!ValidYear(body.ReleaseYear)) return BadRequest("Năm phát hành không hợp lệ.");
            album.ReleaseYear = body.ReleaseYear;
        }
        if (body.ArtistId is { } artistId)
        {
            if (!await db.Artists.AnyAsync(a => a.Id == artistId, ct)) return BadRequest("Nghệ sĩ không tồn tại.");
            album.ArtistId = artistId;
        }
        if (body.IsHidden is { } hidden) album.IsHidden = hidden;
        await db.SaveChangesAsync(ct);
        return Results.Ok(await LoadAlbumAsync(db, id, ct));
    }

    private static async Task<IResult> PutAlbumCoverAsync(
        Guid id, HttpContext http, AppDbContext db, IImageStore images, IMediaStorage storage, ILoggerFactory loggers, CancellationToken ct)
    {
        var album = await db.Albums.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (album is null) return NotFound();
        var error = await SaveImageAsync(http, "cover", ImageKind.Album, id, album.CoverKey, async key =>
        {
            album.CoverKey = key;
            await db.SaveChangesAsync(CancellationToken.None);
        }, images, storage, loggers.CreateLogger(typeof(AdminArtistAlbumEndpoints)), ct);
        return error ?? Results.Ok(await LoadAlbumAsync(db, id, CancellationToken.None));
    }
}
