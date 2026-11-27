using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace MusicWeb.Api.Media;

/// <summary>The only executables the runner can start; their paths come from configuration, never from a request.</summary>
public enum MediaTool { Ffmpeg, Ffprobe }

public sealed record ToolResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public bool Succeeded => !TimedOut && ExitCode == 0;
}

/// <summary>Seam over the FFmpeg / ffprobe processes (tests count calls through it).</summary>
public interface IFfmpegRunner
{
    Task<ToolResult> RunAsync(MediaTool tool, IReadOnlyList<string> arguments, CancellationToken ct);
}

/// <summary>
/// Starts ffmpeg / ffprobe directly (no shell) with an argument list, a timeout
/// (<see cref="MediaOptions.ProcessTimeoutSeconds"/>) after which the process tree is killed, and
/// bounded capture of stdout and stderr. Stderr is for server logs only.
/// </summary>
public sealed class ProcessFfmpegRunner(IOptions<MediaOptions> options, ILogger<ProcessFfmpegRunner> logger) : IFfmpegRunner
{
    private const int MaxCapturedChars = 64 * 1024;

    public async Task<ToolResult> RunAsync(MediaTool tool, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var o = options.Value;
        var psi = new ProcessStartInfo(tool == MediaTool.Ffmpeg ? o.FfmpegPath : o.FfprobePath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        using var process = new Process { StartInfo = psi };
        process.Start();
        process.StandardInput.Close();
        var stdout = ReadBoundedAsync(process.StandardOutput);
        var stderr = ReadBoundedAsync(process.StandardError);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, o.ProcessTimeoutSeconds)));
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !ct.IsCancellationRequested;
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await process.WaitForExitAsync(CancellationToken.None);
            if (timedOut) logger.LogWarning("{Tool} killed after {Seconds}s timeout", tool, o.ProcessTimeoutSeconds);
        }

        var result = new ToolResult(timedOut ? -1 : process.ExitCode, await stdout, await stderr, timedOut);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader)
    {
        var sb = new StringBuilder();
        var buffer = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buffer)) > 0)
            if (sb.Length < MaxCapturedChars) sb.Append(buffer, 0, Math.Min(n, MaxCapturedChars - sb.Length));
        return sb.ToString();
    }
}

/// <summary>
/// Probes duration and cuts the 30-second preview. Inputs and outputs are server-generated temp paths.
/// The preview is re-encoded to AAC (not stream-copied): a copy cut snaps to packet boundaries and cannot
/// put MP3 frames into an .m4a reliably, while a re-encode gives an exact 30 s cut for both input types.
/// </summary>
public sealed class PreviewCutter(IFfmpegRunner runner, ILogger<PreviewCutter> logger)
{
    public const int PreviewSeconds = 30;

    // Force the demuxer that matches the validated type, and only allow plain file access, so FFmpeg
    // never probes the upload as some other format or follows references out of it.
    private static string[] InputArgs(string path, AudioFormat format) =>
        ["-protocol_whitelist", "file", "-f", format == AudioFormat.Mp3 ? "mp3" : "mov", "-i", "file:" + path];

    /// <summary>Duration in milliseconds, or null if the file cannot be read as audio.</summary>
    public async Task<int?> ProbeDurationMsAsync(string inputPath, AudioFormat format, CancellationToken ct)
    {
        string[] args =
        [
            "-v", "error", "-select_streams", "a:0", "-show_entries", "format=duration",
            "-of", "default=noprint_wrappers=1:nokey=1", .. InputArgs(inputPath, format),
        ];
        var r = await runner.RunAsync(MediaTool.Ffprobe, args, ct);
        if (!r.Succeeded)
        {
            logger.LogWarning("ffprobe failed (exit {Exit}, timed out {TimedOut}): {StdErr}", r.ExitCode, r.TimedOut, r.StdErr);
            return null;
        }
        if (!double.TryParse(r.StdOut.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || !double.IsFinite(seconds) || seconds <= 0 || seconds > 24 * 3600)
        {
            logger.LogWarning("ffprobe returned no usable duration: {StdOut} {StdErr}", r.StdOut, r.StdErr);
            return null;
        }
        return (int)Math.Round(seconds * 1000);
    }

    /// <summary>Writes a preview of at most 30 s of the first audio stream as AAC in an .m4a container.</summary>
    public async Task<bool> CutAsync(string inputPath, AudioFormat format, string outputPath, CancellationToken ct)
    {
        string[] args =
        [
            "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
            .. InputArgs(inputPath, format),
            "-t", PreviewSeconds.ToString(CultureInfo.InvariantCulture),
            "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1",
            "-c:a", "aac", "-b:a", "128k", "-movflags", "+faststart",
            "-f", "mp4", "file:" + outputPath,
        ];
        var r = await runner.RunAsync(MediaTool.Ffmpeg, args, ct);
        if (r.Succeeded && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0) return true;
        logger.LogWarning("ffmpeg preview cut failed (exit {Exit}, timed out {TimedOut}): {StdErr}", r.ExitCode, r.TimedOut, r.StdErr);
        return false;
    }
}
