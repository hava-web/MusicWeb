using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;

namespace MusicWeb.Api.Media;

public enum ImageFormat { Jpeg, Png }

/// <summary>
/// Image check (spec 2): JPEG or PNG only, at most 5 MB, decided by magic bytes alone. There is no file
/// name parameter: the client's name and extension never influence the type or the stored key.
/// </summary>
public static class ImageValidator
{
    public const long MaxBytes = 5L * 1024 * 1024;

    public const string BadTypeMessage = "Ảnh phải là JPEG hoặc PNG.";
    public const string TooLargeMessage = "Ảnh vượt quá 5 MB.";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];

    public static ImageFormat? Sniff(ReadOnlySpan<byte> content) =>
        content.StartsWith(Png) ? ImageFormat.Png
        : content.StartsWith(Jpeg) ? ImageFormat.Jpeg
        : null;

    public static string Extension(ImageFormat format) => format == ImageFormat.Png ? "png" : "jpg";
    public static string ContentType(ImageFormat format) => format == ImageFormat.Png ? "image/png" : "image/jpeg";
}

/// <summary>Image owners. The wire names are exactly <c>album</c>, <c>artist</c>, <c>genre</c> (lowercase).</summary>
public enum ImageKind { Album, Artist, Genre }

public static class ImageKinds
{
    /// <summary>Exact, case-sensitive match; anything else (including traversal strings) is rejected.</summary>
    public static bool TryParse(string? value, out ImageKind kind)
    {
        switch (value)
        {
            case "album": kind = ImageKind.Album; return true;
            case "artist": kind = ImageKind.Artist; return true;
            case "genre": kind = ImageKind.Genre; return true;
            default: kind = default; return false;
        }
    }

    public static string Name(ImageKind kind) => kind switch
    {
        ImageKind.Album => "album",
        ImageKind.Artist => "artist",
        ImageKind.Genre => "genre",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The only way image keys are built: <c>image/{kind}/{id:D}.{ext}</c>, from parsed values.</summary>
    public static string Key(ImageKind kind, Guid id, ImageFormat format) =>
        $"image/{Name(kind)}/{id:D}.{ImageValidator.Extension(format)}";
}

/// <summary>Outcome of <see cref="IImageStore.SaveAsync"/>. <see cref="StatusCode"/> is 400, 404 or 413 on failure.</summary>
public sealed record ImageSaveResult(bool IsSuccess, int StatusCode, string? Error, string? Key, string? ETag)
{
    public static ImageSaveResult Ok(string key, string etag) => new(true, StatusCodes.Status200OK, null, key, etag);
    public static ImageSaveResult Fail(int status, string error) => new(false, status, error, null, null);
}

/// <summary>An opened image. The caller owns <see cref="Content"/>. <see cref="ETag"/> is quoted.</summary>
public sealed record ImageFile(Stream Content, string ContentType, string ETag, long Length);

/// <summary>
/// Stores and reads album / artist / genre images. <see cref="TryOpenAsync"/> is the single read path for
/// images, so visibility rules (hidden or deleted owners, B2/B3) belong there and nowhere else.
/// </summary>
public interface IImageStore
{
    /// <summary>
    /// Validates (kind, owner exists, size, magic bytes) entirely in memory, then writes
    /// <c>image/{kind}/{id}.{ext}</c>, replacing any previous image of that owner. Returns the key and ETag.
    /// </summary>
    Task<ImageSaveResult> SaveAsync(string kind, Guid id, Stream content, long length, CancellationToken ct = default);

    /// <summary>The image, or null when the kind is unknown or no valid image is stored.</summary>
    Task<ImageFile?> TryOpenAsync(string kind, Guid id, CancellationToken ct = default);
}

/// <summary>
/// ETag: SHA-256 of the stored bytes, lowercase hex, quoted. It is recomputed on every read from the bytes
/// actually served (at most 5 MB, read into memory once), so it can never disagree with the file, even if
/// the file is replaced outside this process. No sidecar or database column is kept.
/// </summary>
public sealed class ImageStore(IMediaStorage storage, AppDbContext db, ILogger<ImageStore> log) : IImageStore
{
    private static readonly ImageFormat[] Formats = [ImageFormat.Png, ImageFormat.Jpeg];

    public async Task<ImageSaveResult> SaveAsync(string kind, Guid id, Stream content, long length, CancellationToken ct = default)
    {
        if (!ImageKinds.TryParse(kind, out var parsedKind))
            return ImageSaveResult.Fail(StatusCodes.Status400BadRequest, "Loại ảnh không hợp lệ.");
        if (length > ImageValidator.MaxBytes)
            return ImageSaveResult.Fail(StatusCodes.Status413PayloadTooLarge, ImageValidator.TooLargeMessage);

        // The stated length is not trusted: read with a hard cap.
        var bytes = await ReadCappedAsync(content, ImageValidator.MaxBytes, ct);
        if (bytes is null) return ImageSaveResult.Fail(StatusCodes.Status413PayloadTooLarge, ImageValidator.TooLargeMessage);
        if (ImageValidator.Sniff(bytes) is not { } format)
            return ImageSaveResult.Fail(StatusCodes.Status400BadRequest, ImageValidator.BadTypeMessage);

        if (!await OwnerExistsAsync(parsedKind, id, ct))
            return ImageSaveResult.Fail(StatusCodes.Status404NotFound, "Không tìm thấy đối tượng.");

        var key = ImageKinds.Key(parsedKind, id, format);
        await storage.ReplaceAsync(key, new MemoryStream(bytes, writable: false), ct);
        // Remove the other format's file so exactly one image remains for this owner.
        foreach (var other in Formats.Where(f => f != format))
            await storage.DeleteAsync(ImageKinds.Key(parsedKind, id, other), ct);

        return ImageSaveResult.Ok(key, ETagFor(bytes));
    }

    public async Task<ImageFile?> TryOpenAsync(string kind, Guid id, CancellationToken ct = default)
    {
        if (!ImageKinds.TryParse(kind, out var parsedKind)) return null;
        // Visibility (spec 2): an owner that is missing or hidden has no public image, decided before
        // storage is touched. An album is also hidden when its artist is (same rule as the catalog).
        if (!await OwnerVisibleAsync(parsedKind, id, ct)) return null;

        foreach (var format in Formats)
        {
            var key = ImageKinds.Key(parsedKind, id, format);
            await using var stream = await storage.OpenReadAsync(key, ct);
            if (stream is null) continue;

            // Read at most the size limit; anything larger or not matching its extension was not written
            // by SaveAsync and is not served.
            var bytes = await ReadCappedAsync(stream, ImageValidator.MaxBytes, ct);
            if (bytes is null || ImageValidator.Sniff(bytes) != format)
            {
                log.LogError("Stored image {Key} is oversized or not a {Format}; not serving it", key, format);
                return null;
            }
            return new ImageFile(new MemoryStream(bytes, writable: false), ImageValidator.ContentType(format),
                ETagFor(bytes), bytes.Length);
        }
        return null;
    }

    private Task<bool> OwnerExistsAsync(ImageKind kind, Guid id, CancellationToken ct) => kind switch
    {
        ImageKind.Album => db.Albums.AnyAsync(a => a.Id == id, ct),
        ImageKind.Artist => db.Artists.AnyAsync(a => a.Id == id, ct),
        ImageKind.Genre => db.Genres.AnyAsync(g => g.Id == id, ct),
        _ => Task.FromResult(false),
    };

    private Task<bool> OwnerVisibleAsync(ImageKind kind, Guid id, CancellationToken ct) => kind switch
    {
        ImageKind.Album => db.Albums.AnyAsync(a => a.Id == id && !a.IsHidden && !a.Artist!.IsHidden, ct),
        ImageKind.Artist => db.Artists.AnyAsync(a => a.Id == id && !a.IsHidden, ct),
        ImageKind.Genre => db.Genres.AnyAsync(g => g.Id == id, ct),
        _ => Task.FromResult(false),
    };

    public static string ETagFor(ReadOnlySpan<byte> bytes) => "\"" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\"";

    /// <summary>Copies at most <paramref name="max"/> bytes; null if the stream is longer.</summary>
    private static async Task<byte[]?> ReadCappedAsync(Stream source, long max, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await source.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }
}
