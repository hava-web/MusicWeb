namespace MusicWeb.Api.Media;

/// <summary>
/// Public image URLs for catalog DTOs: <c>/api/images/{kind}/{id}</c> when the owner's stored key is an
/// image-store key of that kind (written by <see cref="IImageStore"/>), otherwise null. The key itself is
/// only inspected, never returned. Legacy keys from before B3 (for example <c>cover/{trackId}.png</c>) are
/// not served by the image endpoint and therefore yield null.
/// </summary>
public static class ImageUrls
{
    public static bool HasImage(ImageKind kind, string? key) =>
        key is not null && key.StartsWith($"image/{ImageKinds.Name(kind)}/", StringComparison.Ordinal);

    public static string? For(ImageKind kind, Guid id, string? key) =>
        HasImage(kind, key) ? $"/api/images/{ImageKinds.Name(kind)}/{id:D}" : null;
}
