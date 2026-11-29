namespace MusicWeb.Api.Media;

/// <summary>
/// Media file store addressed by server-generated keys such as <c>full/{trackId}.mp3</c>,
/// <c>preview/{trackId}.m4a</c> and <c>image/{kind}/{id}.png</c> (images go through <see cref="IImageStore"/>).
/// Implementations reject any key that is not a plain relative path (no <c>..</c>, no rooted path, no backslash).
/// </summary>
public interface IMediaStorage
{
    /// <summary>Writes a new object. Fails if the key already exists.</summary>
    Task SaveAsync(string key, Stream content, CancellationToken ct = default);

    /// <summary>
    /// Writes an object, replacing any existing one at the key. The default deletes then saves (a reader
    /// may briefly see it missing); <see cref="LocalMediaStorage"/> replaces atomically.
    /// </summary>
    async Task ReplaceAsync(string key, Stream content, CancellationToken ct = default)
    {
        await DeleteAsync(key, ct);
        await SaveAsync(key, content, ct);
    }

    /// <summary>Removes the object if present.</summary>
    Task DeleteAsync(string key, CancellationToken ct = default);

    Task<bool> ExistsAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Opens the object for reading (seekable), or returns <c>null</c> when it does not exist. The caller
    /// owns the returned stream.
    /// </summary>
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default);
}

public sealed class MediaOptions
{
    public const string Section = "Media";

    /// <summary>Storage root for <see cref="LocalMediaStorage"/>; relative paths resolve against the content root.</summary>
    public string Root { get; set; } = "./media";
    public string FfmpegPath { get; set; } = "ffmpeg";
    public string FfprobePath { get; set; } = "ffprobe";
    public int ProcessTimeoutSeconds { get; set; } = 60;
}

public static class MediaServices
{
    public static IServiceCollection AddMedia(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<MediaOptions>(config.GetSection(MediaOptions.Section));
        services.AddSingleton<IMediaStorage>(sp =>
        {
            var root = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaOptions>>().Value.Root;
            var env = sp.GetRequiredService<IWebHostEnvironment>();
            return new LocalMediaStorage(Path.GetFullPath(root, env.ContentRootPath));
        });
        services.AddSingleton<IFfmpegRunner, ProcessFfmpegRunner>();
        services.AddSingleton<PreviewCutter>();
        services.AddScoped<IImageStore, ImageStore>();
        return services;
    }
}
