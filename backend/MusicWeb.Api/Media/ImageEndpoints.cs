using Microsoft.Net.Http.Headers;

namespace MusicWeb.Api.Media;

/// <summary>
/// <c>GET /api/images/{kind}/{id}</c> (spec 2): anonymous, revalidated on every use, ETag = quoted SHA-256 of the
/// file. Every failure (unknown kind, id not in canonical GUID form, no file) is an empty 404, and no
/// response ever contains a storage key or path. Reads only through <see cref="IImageStore.TryOpenAsync"/>.
/// </summary>
public static class ImageEndpoints
{
    // Image URLs carry no version, and an admin can replace the image under the same URL. A cached copy would
    // keep showing the old picture, so browsers must revalidate: an unchanged image costs only a 304.
    public const string CacheControl = "public, no-cache";

    public static IEndpointRouteBuilder MapImages(this IEndpointRouteBuilder app)
    {
        // Plain string segments: parsing happens here so malformed input is a uniform empty 404.
        app.MapGet("/api/images/{kind}/{id}", ServeAsync);
        return app;
    }

    private static async Task<IResult> ServeAsync(string kind, string id, HttpContext http, IImageStore images, CancellationToken ct)
    {
        if (!ImageKinds.TryParse(kind, out _) || !Guid.TryParseExact(id, "D", out var guid)) return Results.NotFound();

        var image = await images.TryOpenAsync(kind, guid, ct);
        if (image is null) return Results.NotFound();

        var headers = http.Response.Headers;
        headers.CacheControl = CacheControl;
        headers.ETag = image.ETag;
        headers.XContentTypeOptions = "nosniff";

        if (Matches(http.Request.Headers.IfNoneMatch, image.ETag))
        {
            await image.Content.DisposeAsync();
            return Results.StatusCode(StatusCodes.Status304NotModified);
        }
        // Results.Stream disposes the stream.
        return Results.Stream(image.Content, image.ContentType);
    }

    /// <summary>If-None-Match uses the weak comparison (RFC 9110 13.1.2); "*" matches any existing image.</summary>
    private static bool Matches(Microsoft.Extensions.Primitives.StringValues header, string etag)
    {
        if (header.Count == 0 || !EntityTagHeaderValue.TryParseList(header, out var tags)) return false;
        var current = new EntityTagHeaderValue(etag);
        return tags.Any(t => t.Equals(EntityTagHeaderValue.Any) || t.Compare(current, useStrongComparison: false));
    }
}
