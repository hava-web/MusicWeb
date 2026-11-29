using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;
using static MusicWeb.Api.Admin.AdminHttp;

namespace MusicWeb.Api.Admin;

/// <summary>
/// Admin genres and tracks (B2). Genre names are trimmed, 1–50 characters, without control characters,
/// and unique ignoring case (409; also enforced by the <c>ix_genres_name_lower</c> index). Track edits
/// never touch file keys, duration or play counts; track deletion is not part of this API.
/// </summary>
public static class AdminGenreTrackEndpoints
{
    public const int MaxGenreNameLength = 50;
    public const string GenreNameMessage = "Tên thể loại phải dài 1–50 ký tự và không chứa ký tự điều khiển.";
    public const string GenreDuplicateMessage = "Tên thể loại đã tồn tại.";
    public const string TrackConcurrentEditMessage = "Bài hát vừa được sửa đồng thời, vui lòng thử lại.";

    public static RouteGroupBuilder MapAdminGenresAndTracks(this RouteGroupBuilder admin)
    {
        admin.MapGet("/genres", ListGenresAsync);
        admin.MapPost("/genres", CreateGenreAsync);
        admin.MapPatch("/genres/{id:guid}", RenameGenreAsync);
        admin.MapPut("/genres/{id:guid}/image", PutGenreImageAsync);
        admin.MapDelete("/genres/{id:guid}", DeleteGenreAsync);

        admin.MapGet("/tracks", ListTracksAsync);
        admin.MapPatch("/tracks/{id:guid}", PatchTrackAsync);
        return admin;
    }

    // ---------- genres ----------

    private static Expression<Func<Genre, AdminGenreDto>> GenreDto(AppDbContext db) => g => new AdminGenreDto(
        g.Id, g.Name, g.ImageKey != null, db.TrackGenres.Count(tg => tg.GenreId == g.Id && tg.Track!.DeletedAt == null));

    private static Task<AdminGenreDto> LoadGenreAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        db.Genres.AsNoTracking().Where(g => g.Id == id).Select(GenreDto(db)).SingleAsync(ct);

    /// <summary>Case-insensitive comparison key, independent of the server culture (matches PostgreSQL lower()).</summary>
    public static string NameKey(string name) => name.ToLowerInvariant();

    private static Task<bool> NameTakenAsync(AppDbContext db, string name, Guid? except, CancellationToken ct)
    {
        var lower = NameKey(name);
        return db.Genres.AnyAsync(g => g.Name.ToLower() == lower && g.Id != except, ct);
    }

    private static async Task<IResult> ListGenresAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        if (!TryReadListQuery(request, out var page, out var size, out var like)) return BadRequest(BadPagingMessage);
        var query = db.Genres.AsNoTracking();
        if (like is not null) query = query.Where(g => EF.Functions.ILike(g.Name, like, "\\"));
        var total = await query.CountAsync(ct);
        return Results.Ok(await PageAsync(query.OrderBy(g => g.Name).ThenBy(g => g.Id).Select(GenreDto(db)), total, page, size, ct));
    }

    private static async Task<IResult> CreateGenreAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<GenreRequest>(request, ct);
        if (error is not null) return error;
        if (CleanName(body!.Name, MaxGenreNameLength) is not { } name) return BadRequest(GenreNameMessage);
        if (await NameTakenAsync(db, name, null, ct)) return Error(StatusCodes.Status409Conflict, GenreDuplicateMessage);

        var genre = new Genre { Id = Guid.NewGuid(), Name = name };
        db.Genres.Add(genre);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (IsUniqueViolation(e)) { return Error(StatusCodes.Status409Conflict, GenreDuplicateMessage); }
        return Results.Created($"/api/admin/genres/{genre.Id}", await LoadGenreAsync(db, genre.Id, ct));
    }

    private static async Task<IResult> RenameGenreAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<GenreRequest>(request, ct);
        if (error is not null) return error;
        if (CleanName(body!.Name, MaxGenreNameLength) is not { } name) return BadRequest(GenreNameMessage);
        var genre = await db.Genres.SingleOrDefaultAsync(g => g.Id == id, ct);
        if (genre is null) return NotFound();
        if (await NameTakenAsync(db, name, id, ct)) return Error(StatusCodes.Status409Conflict, GenreDuplicateMessage);

        genre.Name = name;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (IsUniqueViolation(e)) { return Error(StatusCodes.Status409Conflict, GenreDuplicateMessage); }
        return Results.Ok(await LoadGenreAsync(db, id, ct));
    }

    private static async Task<IResult> PutGenreImageAsync(
        Guid id, HttpContext http, AppDbContext db, IImageStore images, IMediaStorage storage, ILoggerFactory loggers, CancellationToken ct)
    {
        var genre = await db.Genres.SingleOrDefaultAsync(g => g.Id == id, ct);
        if (genre is null) return NotFound();
        var error = await SaveImageAsync(http, "image", ImageKind.Genre, id, genre.ImageKey, async key =>
        {
            genre.ImageKey = key;
            await db.SaveChangesAsync(CancellationToken.None);
        }, images, storage, loggers.CreateLogger(typeof(AdminGenreTrackEndpoints)), ct);
        return error ?? Results.Ok(await LoadGenreAsync(db, id, CancellationToken.None));
    }

    /// <summary>
    /// 409 while any track (including hidden and soft-deleted ones) still references the genre, since
    /// deleting it would cascade away those join rows. The genre row is locked first (FOR UPDATE), which
    /// blocks concurrent inserts of track_genres rows referencing it (their FK check takes KEY SHARE), so
    /// the check and the delete cannot race with tagging. On success the image file is removed too.
    /// </summary>
    private static async Task<IResult> DeleteGenreAsync(
        Guid id, AppDbContext db, IMediaStorage storage, ILoggerFactory loggers, CancellationToken ct)
    {
        string? imageKey;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // ToList (not composed), so FOR UPDATE stays the top-level clause.
            var locked = (await db.Genres.FromSqlInterpolated($"SELECT * FROM genres WHERE id = {id} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct)).SingleOrDefault();
            if (locked is null) return NotFound();
            if (await db.TrackGenres.AnyAsync(tg => tg.GenreId == id, ct))
                return Error(StatusCodes.Status409Conflict, "Thể loại vẫn còn bài hát, không thể xóa.");
            imageKey = locked.ImageKey;
            await db.Genres.Where(g => g.Id == id).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
        }

        var keys = new HashSet<string> { ImageKinds.Key(ImageKind.Genre, id, ImageFormat.Png), ImageKinds.Key(ImageKind.Genre, id, ImageFormat.Jpeg) };
        if (imageKey is not null) keys.Add(imageKey);
        var log = loggers.CreateLogger(typeof(AdminGenreTrackEndpoints));
        foreach (var key in keys)
        {
            try { await storage.DeleteAsync(key, CancellationToken.None); }
            catch (Exception e) { log.LogError(e, "Could not delete image {Key} of deleted genre", key); }
        }
        return Results.NoContent();
    }

    // ---------- tracks ----------

    private static Expression<Func<Track, AdminTrackDto>> TrackDto(AppDbContext db) => t => new AdminTrackDto(
        t.Id, t.Title, t.TrackNumber, t.AlbumId, t.Album!.Title, t.ArtistId, t.Artist!.Name,
        db.TrackArtists.Where(ta => ta.TrackId == t.Id).OrderBy(ta => ta.ArtistId != t.ArtistId).ThenBy(ta => ta.ArtistId)
            .Select(ta => ta.ArtistId).ToList(),
        db.TrackGenres.Where(tg => tg.TrackId == t.Id).OrderBy(tg => tg.GenreId).Select(tg => tg.GenreId).ToList(),
        t.DurationMs, t.PlaysCount, t.IsHidden, t.DeletedAt != null);

    private static async Task<IResult> ListTracksAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        if (!TryReadListQuery(request, out var page, out var size, out var like)) return BadRequest(BadPagingMessage);
        var query = db.Tracks.AsNoTracking();
        if (like is not null) query = query.Where(t => EF.Functions.ILike(t.Title, like, "\\"));
        var total = await query.CountAsync(ct);
        return Results.Ok(await PageAsync(
            query.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Select(TrackDto(db)), total, page, size, ct));
    }

    /// <summary>
    /// Replacing <c>artistIds</c> / <c>genreIds</c> rewrites the join rows in the same transaction as the
    /// other fields. The primary artist (<see cref="Track.ArtistId"/>) is not changed here and must be in
    /// <c>artistIds</c>. Duplicate ids in a list are collapsed.
    /// </summary>
    private static async Task<IResult> PatchTrackAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<PatchTrackRequest>(request, ct);
        if (error is not null) return error;
        var track = await db.Tracks.SingleOrDefaultAsync(t => t.Id == id, ct);
        if (track is null) return NotFound();

        if (body!.Title is not null)
        {
            if (CleanName(body.Title, UploadEndpoints.MaxTitleLength) is not { } title)
                return BadRequest("Tên bài hát là bắt buộc (tối đa 200 ký tự).");
            track.Title = title;
        }
        if (body.TrackNumber is { } number)
        {
            if (number is < 1 or > 9999) return BadRequest("trackNumber không hợp lệ.");
            track.TrackNumber = number;
        }
        if (body.AlbumId is { } albumId)
        {
            if (!await db.Albums.AnyAsync(a => a.Id == albumId, ct)) return BadRequest("Album không tồn tại.");
            track.AlbumId = albumId;
        }
        if (body.IsHidden is { } hidden) track.IsHidden = hidden;

        if (body.ArtistIds is not null)
        {
            var ids = body.ArtistIds.Distinct().ToList();
            if (ids.Count is 0 or > UploadEndpoints.MaxIdsPerField) return BadRequest("artistIds không hợp lệ (1–20 nghệ sĩ).");
            if (!ids.Contains(track.ArtistId)) return BadRequest("artistIds phải chứa nghệ sĩ chính của bài hát.");
            if (await db.Artists.CountAsync(a => ids.Contains(a.Id), ct) != ids.Count) return BadRequest("Nghệ sĩ không tồn tại.");
            var existing = await db.TrackArtists.Where(x => x.TrackId == id).ToListAsync(ct);
            db.TrackArtists.RemoveRange(existing.Where(x => !ids.Contains(x.ArtistId)));
            db.TrackArtists.AddRange(ids.Where(a => existing.All(x => x.ArtistId != a)).Select(a => new TrackArtist { TrackId = id, ArtistId = a }));
        }
        if (body.GenreIds is not null)
        {
            var ids = body.GenreIds.Distinct().ToList();
            if (ids.Count is 0 or > UploadEndpoints.MaxIdsPerField) return BadRequest("genreIds không hợp lệ (1–20 thể loại).");
            if (await db.Genres.CountAsync(g => ids.Contains(g.Id), ct) != ids.Count) return BadRequest("Thể loại không tồn tại.");
            var existing = await db.TrackGenres.Where(x => x.TrackId == id).ToListAsync(ct);
            db.TrackGenres.RemoveRange(existing.Where(x => !ids.Contains(x.GenreId)));
            db.TrackGenres.AddRange(ids.Where(g => existing.All(x => x.GenreId != g)).Select(g => new TrackGenre { TrackId = id, GenreId = g }));
        }

        // One SaveChanges: all field and join-row changes commit together or not at all. A concurrent
        // PATCH that inserted the same join row first makes this insert hit the primary key (23505).
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (IsUniqueViolation(e))
        {
            return Error(StatusCodes.Status409Conflict, TrackConcurrentEditMessage);
        }
        return Results.Ok(await db.Tracks.AsNoTracking().Where(t => t.Id == id).Select(TrackDto(db)).SingleAsync(ct));
    }
}
