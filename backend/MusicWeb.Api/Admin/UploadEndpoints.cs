using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Catalog;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Admin;

/// <summary>
/// <c>POST /api/admin/tracks</c> (spec 7.7): multipart upload of one audio file (MP3 or M4A, at most
/// 50 MB), an optional cover (JPEG or PNG, at most 5 MB) and the track's metadata. Must be mapped on the
/// admin group (<see cref="AdminPolicy.RequireAdmin"/>); anti-forgery is enforced by the global check.
///
/// Order: the multipart body is read into memory with hard caps (nothing touches the disk), the audio
/// and cover are validated, the album / artist / genre ids are checked, and only then is the audio
/// written to a private temp directory under a GUID name for ffprobe and FFmpeg. The full file and the
/// preview are then saved under keys built from the new track id. The cover (B3) is the album's image:
/// it is stored through <see cref="IImageStore"/> as <c>image/album/{albumId}.{ext}</c> and recorded in
/// <c>albums.cover_key</c>, but only when the album has no cover yet; an album that already has one keeps
/// it and the uploaded cover is not written. If anything fails after the first save, every file written
/// by this request is deleted. The client's file name is used only for its extension.
/// </summary>
public static class UploadEndpoints
{
    public const long MaxFieldBytes = 4 * 1024;
    public const int MaxSections = 64;
    public const int MaxIdsPerField = 20;
    public const int MaxTitleLength = 200;
    // Both files at their limit, plus room for the text fields and multipart framing.
    public const long MaxRequestBytes = AudioValidator.MaxBytes + CoverImageValidator.MaxBytes + 1024 * 1024;

    public const string ProcessingFailedMessage = "Không xử lý được file âm thanh.";
    public const string BadFormMessage = "Dữ liệu tải lên không hợp lệ.";

    public static RouteHandlerBuilder MapAdminUploads(this RouteGroupBuilder adminGroup) =>
        adminGroup.MapPost("/tracks", UploadTrackAsync);

    private sealed class UploadForm
    {
        public string? Title;
        public string? AlbumId;
        public readonly List<string> ArtistIds = [];
        public readonly List<string> GenreIds = [];
        public string? TrackNumber;
        public string? FileName;
        public MemoryStream? Audio;
        public string? CoverName;
        public byte[]? Cover;
    }

    private static IResult Error(int status, string message) => Results.Json(new MessageResponse(message), statusCode: status);

    private static async Task<IResult> UploadTrackAsync(
        HttpContext http, AppDbContext db, IMediaStorage storage, IImageStore images, PreviewCutter cutter, TimeProvider clock,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var log = loggers.CreateLogger(typeof(UploadEndpoints));

        // Kestrel's default request limit (30 MB) is below the audio limit; raise it for this endpoint only.
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxRequestBytes;
        if (http.Request.ContentLength > MaxRequestBytes)
            return Error(StatusCodes.Status413PayloadTooLarge, AudioValidator.TooLargeMessage);

        var (form, formError) = await ReadFormAsync(http.Request, ct);
        if (formError is not null) return formError;

        // 1. Files.
        if (form!.Audio is null || form.FileName is null) return Error(StatusCodes.Status400BadRequest, BadFormMessage);
        var audioCheck = AudioValidator.Validate(form.Audio, form.FileName, form.Audio.Length);
        if (!audioCheck.IsValid) return Error(audioCheck.StatusCode, audioCheck.Error!);
        var format = audioCheck.Format!.Value;

        if (form.Cover is not null)
        {
            var (coverCheck, _) = CoverImageValidator.Validate(form.Cover, form.CoverName ?? "");
            if (!coverCheck.IsValid) return Error(coverCheck.StatusCode, coverCheck.Error!);
        }

        // 2. Metadata.
        var title = form.Title?.Trim();
        if (string.IsNullOrEmpty(title) || title.Length > MaxTitleLength)
            return Error(StatusCodes.Status400BadRequest, "Tên bài hát là bắt buộc (tối đa 200 ký tự).");
        if (!Guid.TryParse(form.AlbumId, out var albumId))
            return Error(StatusCodes.Status400BadRequest, "albumId không hợp lệ.");
        if (ParseIds(form.ArtistIds) is not { Count: > 0 } artistIds)
            return Error(StatusCodes.Status400BadRequest, "artistIds không hợp lệ (cần ít nhất một).");
        if (ParseIds(form.GenreIds) is not { Count: > 0 } genreIds)
            return Error(StatusCodes.Status400BadRequest, "genreIds không hợp lệ (cần ít nhất một).");
        int? trackNumber = null;
        if (!string.IsNullOrWhiteSpace(form.TrackNumber))
        {
            if (!int.TryParse(form.TrackNumber, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 9999)
                return Error(StatusCodes.Status400BadRequest, "trackNumber không hợp lệ.");
            trackNumber = n;
        }

        var album = await db.Albums.SingleOrDefaultAsync(a => a.Id == albumId, ct);
        if (album is null) return Error(StatusCodes.Status400BadRequest, "Album không tồn tại.");
        var artists = await db.Artists.Where(a => artistIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        if (artists.Count != artistIds.Count) return Error(StatusCodes.Status400BadRequest, "Nghệ sĩ không tồn tại.");
        if (await db.Genres.CountAsync(g => genreIds.Contains(g.Id), ct) != genreIds.Count)
            return Error(StatusCodes.Status400BadRequest, "Thể loại không tồn tại.");

        // 3. Process in a private temp directory with server-generated names.
        var trackId = Guid.NewGuid();
        var ext = AudioValidator.Extension(format);
        var fullKey = $"full/{trackId}.{ext}";
        var previewKey = $"preview/{trackId}.m4a";
        var work = Directory.CreateTempSubdirectory("musicweb-upload-");
        var saved = new List<string>();
        try
        {
            var inputPath = Path.Combine(work.FullName, $"{Guid.NewGuid():N}.{ext}");
            var previewPath = Path.Combine(work.FullName, $"{Guid.NewGuid():N}.m4a");
            await using (var fs = new FileStream(inputPath, FileMode.CreateNew, FileAccess.Write))
            {
                form.Audio.Position = 0;
                await form.Audio.CopyToAsync(fs, ct);
            }

            var durationMs = await cutter.ProbeDurationMsAsync(inputPath, format, ct);
            if (durationMs is null || !await cutter.CutAsync(inputPath, format, previewPath, ct))
                return Error(StatusCodes.Status400BadRequest, ProcessingFailedMessage);

            // 4. Save to storage; from here on, any failure removes what was saved.
            form.Audio.Position = 0;
            await SaveTrackedAsync(storage, saved, fullKey, form.Audio, ct);
            await using (var preview = File.OpenRead(previewPath))
                await SaveTrackedAsync(storage, saved, previewKey, preview, ct);
            if (form.Cover is not null && album.CoverKey is null)
            {
                var image = await images.SaveAsync(ImageKinds.Name(ImageKind.Album), album.Id,
                    new MemoryStream(form.Cover, writable: false), form.Cover.Length, ct);
                if (!image.IsSuccess) return Error(image.StatusCode, image.Error!);
                saved.Add(image.Key!);
                album.CoverKey = image.Key;
            }

            // 5. Database.
            var primaryArtist = artists[artistIds[0]];
            var track = new Track
            {
                Id = trackId, Title = title, AlbumId = album.Id, ArtistId = primaryArtist.Id, TrackNumber = trackNumber,
                DurationMs = durationMs.Value, FullFileKey = fullKey, PreviewFileKey = previewKey,
                CreatedAt = clock.GetUtcNow().UtcDateTime,
            };
            db.Tracks.Add(track);
            db.TrackArtists.AddRange(artistIds.Select(id => new TrackArtist { TrackId = trackId, ArtistId = id }));
            db.TrackGenres.AddRange(genreIds.Select(id => new TrackGenre { TrackId = trackId, GenreId = id }));
            // Not cancellable: a client disconnect mid-commit must not leave a committed track whose files
            // the finally block then deletes. A genuine failure still throws and the files are removed.
            await db.SaveChangesAsync(CancellationToken.None);
            saved.Clear(); // committed: keep the files

            var dto = new TrackDto(track.Id, track.Title, primaryArtist.Id, primaryArtist.Name, album.Id, album.Title,
                ImageUrls.For(ImageKind.Album, album.Id, album.CoverKey), track.DurationMs, track.PlaysCount);
            return Results.Created($"/api/tracks/{track.Id}", dto);
        }
        finally
        {
            foreach (var key in saved)
            {
                try { await storage.DeleteAsync(key, CancellationToken.None); }
                catch (Exception e) { log.LogError(e, "Could not delete {Key} after a failed upload", key); }
            }
            try { work.Delete(recursive: true); }
            catch (Exception e) { log.LogWarning(e, "Could not delete upload temp directory {Dir}", work.FullName); }
        }
    }

    private static async Task SaveTrackedAsync(IMediaStorage storage, List<string> saved, string key, Stream content, CancellationToken ct)
    {
        saved.Add(key); // tracked before the write, so a partial write is cleaned up too
        await storage.SaveAsync(key, content, ct);
    }

    /// <summary>Accepts repeated fields and comma-separated values; null if any value is not a GUID or there are too many.</summary>
    private static List<Guid>? ParseIds(List<string> raw)
    {
        var ids = new List<Guid>();
        foreach (var part in raw.SelectMany(r => r.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!Guid.TryParse(part, out var id)) return null;
            if (!ids.Contains(id)) ids.Add(id);
        }
        return ids.Count > MaxIdsPerField ? null : ids;
    }

    /// <summary>
    /// Streams the multipart body into memory with a cap per part, so oversized parts are rejected
    /// without being buffered to disk (the framework's IFormFile buffering would spill to a temp file).
    /// </summary>
    private static async Task<(UploadForm? form, IResult? error)> ReadFormAsync(HttpRequest request, CancellationToken ct)
    {
        var bad = Error(StatusCodes.Status400BadRequest, BadFormMessage);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType)
            || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return (null, bad);
        var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 70) return (null, bad);

        var form = new UploadForm();
        var reader = new MultipartReader(boundary, request.Body) { HeadersCountLimit = 8, HeadersLengthLimit = 4096 };
        try
        {
            var count = 0;
            while (await reader.ReadNextSectionAsync(ct) is { } section)
            {
                if (++count > MaxSections) return (null, bad);
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)
                    || !cd.DispositionType.Equals("form-data")) return (null, bad);
                var name = HeaderUtilities.RemoveQuotes(cd.Name).Value;
                var fileName = HeaderUtilities.RemoveQuotes(cd.FileNameStar.HasValue ? cd.FileNameStar : cd.FileName).Value;

                switch (name)
                {
                    case "file":
                        if (form.Audio is not null || string.IsNullOrEmpty(fileName)) return (null, bad);
                        // Reject a wrong extension before reading up to 50 MB of it.
                        if (AudioValidator.FormatFromFileName(fileName) is null)
                            return (null, Error(StatusCodes.Status400BadRequest, AudioValidator.BadTypeMessage));
                        var audio = await ReadCappedAsync(section.Body, AudioValidator.MaxBytes, ct);
                        if (audio is null) return (null, Error(StatusCodes.Status413PayloadTooLarge, AudioValidator.TooLargeMessage));
                        form.Audio = audio;
                        form.FileName = fileName;
                        break;
                    case "cover":
                        if (form.Cover is not null) return (null, bad);
                        var cover = await ReadCappedAsync(section.Body, CoverImageValidator.MaxBytes, ct);
                        if (cover is null) return (null, Error(StatusCodes.Status413PayloadTooLarge, CoverImageValidator.TooLargeMessage));
                        // An empty cover part is what a browser sends when no image was picked.
                        if (cover.Length > 0) { form.Cover = cover.ToArray(); form.CoverName = fileName; }
                        break;
                    case "title" or "albumId" or "artistIds" or "genreIds" or "trackNumber":
                        if (fileName is not null) return (null, bad);
                        var bytes = await ReadCappedAsync(section.Body, MaxFieldBytes, ct);
                        if (bytes is null) return (null, bad);
                        var value = Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
                        switch (name)
                        {
                            case "title": form.Title = value; break;
                            case "albumId": form.AlbumId = value; break;
                            case "artistIds": form.ArtistIds.Add(value); break;
                            case "genreIds": form.GenreIds.Add(value); break;
                            default: form.TrackNumber = value; break;
                        }
                        break;
                    default:
                        return (null, bad);
                }
            }
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, Error(StatusCodes.Status413PayloadTooLarge, AudioValidator.TooLargeMessage));
        }
        catch (Exception e) when (e is InvalidDataException or IOException or BadHttpRequestException)
        {
            return (null, bad);
        }
        return (form, null);
    }

    /// <summary>Copies at most <paramref name="max"/> bytes; null if the part is longer.</summary>
    private static async Task<MemoryStream?> ReadCappedAsync(Stream body, long max, CancellationToken ct)
    {
        var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buffer, 0, n);
        }
        ms.Position = 0;
        return ms;
    }
}
