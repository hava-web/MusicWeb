using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Admin;

/// <summary>Paged admin list: <c>{ items, page, pageSize, total }</c>.</summary>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>
/// Shared plumbing for the admin catalog endpoints (B2). Handlers read their JSON body and query
/// themselves instead of using framework binding, so the admin filter always runs before any body is
/// parsed (an anonymous or non-admin caller gets 401/403, never a binding error), and every malformed
/// input is a uniform 400 with a fixed message.
/// </summary>
public static class AdminHttp
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxPage = 1_000_000;
    public const int MaxQueryLength = 200;
    public const int MaxJsonBytes = 256 * 1024;

    public const string BadJsonMessage = "Dữ liệu gửi lên không hợp lệ.";
    public const string BadPagingMessage = "Tham số phân trang không hợp lệ (page ≥ 1, 1 ≤ pageSize ≤ 200).";
    public const string NotFoundMessage = "Không tìm thấy đối tượng.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IResult Error(int status, string message) => Results.Json(new MessageResponse(message), statusCode: status);
    public static IResult BadRequest(string message) => Error(StatusCodes.Status400BadRequest, message);
    public static IResult NotFound() => Error(StatusCodes.Status404NotFound, NotFoundMessage);

    /// <summary>Reads an <c>application/json</c> body of at most <see cref="MaxJsonBytes"/>; any failure is a 400.</summary>
    public static async Task<(T? value, IResult? error)> ReadJsonAsync<T>(HttpRequest request, CancellationToken ct) where T : class
    {
        var bad = BadRequest(BadJsonMessage);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)
            || !type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase))
            return (null, bad);
        if (request.ContentLength > MaxJsonBytes) return (null, Error(StatusCodes.Status413PayloadTooLarge, BadJsonMessage));

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int n;
        try
        {
            while ((n = await request.Body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + n > MaxJsonBytes) return (null, Error(StatusCodes.Status413PayloadTooLarge, BadJsonMessage));
                buffer.Write(chunk, 0, n);
            }
            var value = JsonSerializer.Deserialize<T>(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), Json);
            return value is null ? (null, bad) : (value, null);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or BadHttpRequestException or IOException)
        {
            return (null, bad);
        }
    }

    /// <summary>Parses <c>page</c> (default 1) and <c>pageSize</c> (default 50, at most 200) and an optional <c>q</c>.</summary>
    public static bool TryReadListQuery(HttpRequest request, out int page, out int pageSize, out string? likePattern)
    {
        likePattern = null;
        if (!TryReadPaging(request, out page, out pageSize)) return false;
        var query = request.Query;
        if (query["q"] is { Count: > 0 } q)
        {
            if (q.Count > 1) return false;
            var term = q[0]?.Trim();
            if (term is { Length: > MaxQueryLength }) return false;
            if (!string.IsNullOrEmpty(term)) likePattern = $"%{Catalog.CatalogQueries.EscapeLike(term)}%";
        }
        return true;
    }

    /// <summary>Parses <c>page</c> (default 1) and <c>pageSize</c> (default 50, at most 200). False when invalid.</summary>
    public static bool TryReadPaging(HttpRequest request, out int page, out int pageSize)
    {
        page = 1; pageSize = DefaultPageSize;
        var query = request.Query;
        if (query["page"] is { Count: > 0 } p && (p.Count > 1 || !int.TryParse(p[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out page) || page < 1 || page > MaxPage))
            return false;
        if (query["pageSize"] is { Count: > 0 } s && (s.Count > 1 || !int.TryParse(s[0], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out pageSize) || pageSize < 1 || pageSize > MaxPageSize))
            return false;
        return true;
    }

    public static async Task<PagedResponse<T>> PageAsync<T>(IQueryable<T> ordered, int total, int page, int pageSize, CancellationToken ct) =>
        new(await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct), page, pageSize, total);

    /// <summary>
    /// Trims and checks a name: 1..max characters, no control characters (Cc) and no format characters
    /// (Cf: zero-width spaces, bidi overrides such as U+202E, soft hyphens, BOM). Null when invalid.
    /// </summary>
    public static string? CleanName(string? raw, int max)
    {
        var value = raw?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > max
            || value.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
            return null;
        return value;
    }

    /// <summary>
    /// Trims free text (bio): at most max characters; line breaks and tabs allowed, other control
    /// characters rejected. Empty becomes null. <paramref name="ok"/> is false when invalid.
    /// </summary>
    public static string? CleanText(string? raw, int max, out bool ok)
    {
        ok = true;
        var value = raw?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Length > max || value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) { ok = false; return null; }
        return value;
    }

    public static bool IsUniqueViolation(DbUpdateException e) => e.InnerException is Npgsql.PostgresException { SqlState: "23505" };

    // ---------- image upload ----------

    /// <summary>Request cap for an image PUT: the image limit plus room for multipart framing.</summary>
    public const long MaxImageRequestBytes = ImageValidator.MaxBytes + 64 * 1024;

    /// <summary>
    /// Reads a multipart body that holds exactly one part named <paramref name="field"/>, capped at the
    /// image limit, into memory. Nothing touches the disk. Validation of the bytes is left to
    /// <see cref="IImageStore.SaveAsync"/>.
    /// </summary>
    public static async Task<(byte[]? bytes, IResult? error)> ReadSingleImagePartAsync(HttpContext http, string field, CancellationToken ct)
    {
        var bad = BadRequest(BadJsonMessage);
        var tooLarge = Error(StatusCodes.Status413PayloadTooLarge, ImageValidator.TooLargeMessage);
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = MaxImageRequestBytes;
        if (http.Request.ContentLength > MaxImageRequestBytes) return (null, tooLarge);

        if (!MediaTypeHeaderValue.TryParse(http.Request.ContentType, out var contentType)
            || !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return (null, bad);
        var boundary = HeaderUtilities.RemoveQuotes(contentType.Boundary).Value;
        if (string.IsNullOrEmpty(boundary) || boundary.Length > 70) return (null, bad);

        var reader = new MultipartReader(boundary, http.Request.Body) { HeadersCountLimit = 8, HeadersLengthLimit = 4096 };
        byte[]? image = null;
        try
        {
            while (await reader.ReadNextSectionAsync(ct) is { } section)
            {
                if (image is not null) return (null, bad); // exactly one part
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)
                    || !cd.DispositionType.Equals("form-data")
                    || HeaderUtilities.RemoveQuotes(cd.Name).Value != field)
                    return (null, bad);

                using var ms = new MemoryStream();
                var buffer = new byte[81920];
                int n;
                while ((n = await section.Body.ReadAsync(buffer, ct)) > 0)
                {
                    if (ms.Length + n > ImageValidator.MaxBytes) return (null, tooLarge);
                    ms.Write(buffer, 0, n);
                }
                image = ms.ToArray();
            }
        }
        catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return (null, tooLarge);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or BadHttpRequestException)
        {
            return (null, bad);
        }
        return image is { Length: > 0 } ? (image, null) : (null, bad);
    }

    /// <summary>
    /// Shared image PUT: reads the part, saves through <see cref="IImageStore"/>, then lets the caller
    /// record the new key (and commit). Afterwards the owner's previous file is deleted when its key
    /// differs from the new one. Returns null on success, or the error result.
    /// </summary>
    public static async Task<IResult?> SaveImageAsync(
        HttpContext http, string field, ImageKind kind, Guid id, string? oldKey,
        Func<string, Task> commitNewKey, IImageStore images, IMediaStorage storage, ILogger log, CancellationToken ct)
    {
        var (bytes, error) = await ReadSingleImagePartAsync(http, field, ct);
        if (error is not null) return error;

        var result = await images.SaveAsync(ImageKinds.Name(kind), id, new MemoryStream(bytes!, writable: false), bytes!.Length, ct);
        if (!result.IsSuccess) return Error(result.StatusCode, result.Error!);

        // Not cancellable: the file is already written, so the row must follow it.
        await commitNewKey(result.Key!);

        if (oldKey is not null && oldKey != result.Key)
        {
            try { await storage.DeleteAsync(oldKey, CancellationToken.None); }
            catch (Exception e) { log.LogError(e, "Could not delete the previous image {Key}", oldKey); }
        }
        return null;
    }
}
