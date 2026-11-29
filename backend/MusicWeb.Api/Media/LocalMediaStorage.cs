using System.Text.RegularExpressions;

namespace MusicWeb.Api.Media;

/// <summary>Stores media under a local root directory (<c>Media:Root</c>, default <c>./media</c>).</summary>
public sealed partial class LocalMediaStorage : IMediaStorage
{
    private readonly string _root;

    public LocalMediaStorage(string root)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        Directory.CreateDirectory(_root);
    }

    // One or more segments of [A-Za-z0-9_-], optionally with dots inside a segment, joined by '/'.
    // This excludes "..", "\", ":", NUL, empty segments, and leading or trailing '/'.
    [GeneratedRegex(@"^[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*(/[A-Za-z0-9_-]+(\.[A-Za-z0-9_-]+)*)*\z")]
    private static partial Regex SafeKey();

    /// <summary>Maps a key to a full path inside the root, or throws <see cref="ArgumentException"/>.</summary>
    public string PathFor(string key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 256 || key.Contains("..", StringComparison.Ordinal)
            || Path.IsPathRooted(key) || !SafeKey().IsMatch(key))
            throw new ArgumentException("Invalid media key.", nameof(key));
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Invalid media key.", nameof(key));
        return full;
    }

    public Task SaveAsync(string key, Stream content, CancellationToken ct = default) => WriteAsync(key, content, overwrite: false, ct);

    public Task ReplaceAsync(string key, Stream content, CancellationToken ct = default) => WriteAsync(key, content, overwrite: true, ct);

    private async Task WriteAsync(string key, Stream content, bool overwrite, CancellationToken ct)
    {
        var path = PathFor(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Write to a temp name, then move into place, so a reader never sees a half-written file.
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await content.CopyToAsync(fs, ct);
            File.Move(temp, path, overwrite);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathFor(key);
        File.Delete(path); // no-op when missing
        return Task.CompletedTask;
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(File.Exists(PathFor(key)));

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var path = PathFor(key);
        // Open directly rather than Exists-then-Open, so a file removed in between is just "missing".
        try
        {
            return Task.FromResult<Stream?>(new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan));
        }
        catch (FileNotFoundException) { return Task.FromResult<Stream?>(null); }
        catch (DirectoryNotFoundException) { return Task.FromResult<Stream?>(null); }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
