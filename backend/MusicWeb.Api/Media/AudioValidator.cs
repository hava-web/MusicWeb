namespace MusicWeb.Api.Media;

public enum AudioFormat { Mp3, M4a }

/// <summary>Outcome of an upload check. <see cref="StatusCode"/> is 400 or 413 when invalid.</summary>
public sealed record ValidationResult(bool IsValid, int StatusCode, string? Error, AudioFormat? Format)
{
    public static ValidationResult Ok(AudioFormat format) => new(true, StatusCodes.Status200OK, null, format);
    public static ValidationResult Bad(string error) => new(false, StatusCodes.Status400BadRequest, error, null);
    public static ValidationResult TooLarge(string error) => new(false, StatusCodes.Status413PayloadTooLarge, error, null);
}

/// <summary>
/// Upload check for audio (spec 7.7): MP3 or M4A only, at most 50 MB, and the magic bytes must match the
/// extension. Runs on the in-memory upload, before anything is written to disk and before FFmpeg runs.
/// The client's file name is used only for its extension here; it never reaches the disk.
/// </summary>
public static class AudioValidator
{
    public const long MaxBytes = 50L * 1024 * 1024;
    private const int HeadLength = 12;

    public const string BadTypeMessage = "Chỉ chấp nhận file MP3 hoặc M4A.";
    public const string TooLargeMessage = "File âm thanh vượt quá 50 MB.";
    public const string BadContentMessage = "Nội dung file không phải MP3 hoặc M4A hợp lệ.";

    /// <summary>The format implied by the extension alone, or null if the extension is not accepted.</summary>
    public static AudioFormat? FormatFromFileName(string? fileName) =>
        Path.GetExtension(fileName ?? "").ToLowerInvariant() switch
        {
            ".mp3" => AudioFormat.Mp3,
            ".m4a" => AudioFormat.M4a,
            _ => null,
        };

    public static string Extension(AudioFormat format) => format == AudioFormat.Mp3 ? "mp3" : "m4a";

    /// <summary>Reads the first bytes of <paramref name="content"/> and restores its position when seekable.</summary>
    public static ValidationResult Validate(Stream content, string fileName, long length)
    {
        if (FormatFromFileName(fileName) is not { } format) return ValidationResult.Bad(BadTypeMessage);
        if (length > MaxBytes) return ValidationResult.TooLarge(TooLargeMessage);
        if (length < HeadLength) return ValidationResult.Bad(BadContentMessage);

        var start = content.CanSeek ? content.Position : 0;
        Span<byte> head = stackalloc byte[HeadLength];
        var read = 0;
        while (read < HeadLength)
        {
            var n = content.Read(head[read..]);
            if (n == 0) break;
            read += n;
        }
        if (content.CanSeek) content.Position = start;
        if (read < HeadLength) return ValidationResult.Bad(BadContentMessage);

        var matches = format switch
        {
            AudioFormat.Mp3 => IsMp3(head),
            AudioFormat.M4a => IsM4a(head),
            _ => false,
        };
        return matches ? ValidationResult.Ok(format) : ValidationResult.Bad(BadContentMessage);
    }

    // ID3v2 tag, or an MPEG-1 Layer III / MPEG-2 Layer III frame sync without CRC.
    private static bool IsMp3(ReadOnlySpan<byte> h) =>
        h.StartsWith("ID3"u8) || (h[0] == 0xFF && (h[1] == 0xFB || h[1] == 0xF3));

    // ISO base media file: the first box is "ftyp" (size at 0..3, type at 4..7).
    private static bool IsM4a(ReadOnlySpan<byte> h) => h.Slice(4, 4).SequenceEqual("ftyp"u8);
}

/// <summary>
/// Optional cover image: JPEG or PNG only, at most 5 MB, checked by magic bytes and extension.
/// </summary>
public static class CoverImageValidator
{
    public const long MaxBytes = 5L * 1024 * 1024;
    public const string BadTypeMessage = "Ảnh bìa phải là JPEG hoặc PNG.";
    public const string TooLargeMessage = "Ảnh bìa vượt quá 5 MB.";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];

    /// <summary>Returns the stored extension ("jpg" or "png") on success.</summary>
    public static (ValidationResult result, string? extension) Validate(ReadOnlySpan<byte> content, string fileName)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png")) return (ValidationResult.Bad(BadTypeMessage), null);
        if (content.Length > MaxBytes) return (ValidationResult.TooLarge(TooLargeMessage), null);
        if (ext == ".png" && content.StartsWith(Png)) return (ValidationResult.Ok(default), "png");
        if (ext != ".png" && content.StartsWith(Jpeg)) return (ValidationResult.Ok(default), "jpg");
        return (ValidationResult.Bad(BadTypeMessage), null);
    }
}
