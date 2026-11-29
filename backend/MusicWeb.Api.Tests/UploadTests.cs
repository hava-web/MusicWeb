using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Tests;

/// <summary>Counts every FFmpeg / ffprobe invocation, then delegates to the real runner.</summary>
public sealed class CountingFfmpegRunner : IFfmpegRunner
{
    private int _calls;
    public int Calls => Volatile.Read(ref _calls);
    public IFfmpegRunner? Inner { get; set; }

    public Task<ToolResult> RunAsync(MediaTool tool, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        Interlocked.Increment(ref _calls);
        return Inner!.RunAsync(tool, arguments, ct);
    }
}

/// <summary>Admin-seeded host whose media root is a fresh temp directory and whose FFmpeg runner is counted.</summary>
public class UploadApiFactory : AdminApiFactory, IAsyncLifetime
{
    public string MediaRoot { get; } = Directory.CreateTempSubdirectory("musicweb-media-test-").FullName;
    public CountingFfmpegRunner Ffmpeg { get; } = new();
    /// <summary>One signed-in admin client per fixture (the per-email login limit would trip otherwise).</summary>
    public HttpClient? AdminClient { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Media:Root", MediaRoot);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IFfmpegRunner>();
            services.AddSingleton<ProcessFfmpegRunner>();
            services.AddSingleton<IFfmpegRunner>(sp =>
            {
                Ffmpeg.Inner = sp.GetRequiredService<ProcessFfmpegRunner>();
                return Ffmpeg;
            });
        });
    }

    // Re-implements IAsyncLifetime so xunit calls this, which chains to the base disposal.
    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(MediaRoot, recursive: true); } catch (IOException) { }
    }
}

public class UploadTests(UploadApiFactory factory) : IClassFixture<UploadApiFactory>
{
    private const string UploadPath = "/api/admin/tracks";
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly PasswordHashing Hasher = new();

    private sealed record Catalog(Guid AlbumId, Guid ArtistId, Guid GenreId);

    private async Task<Catalog> SeedCatalogAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = factory.CreateDbContext();
        var artist = new Artist { Id = Guid.NewGuid(), Name = $"Up Artist {tag}", CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = $"Up Album {tag}", ArtistId = artist.Id, CreatedAt = DateTime.UtcNow };
        var genre = new Genre { Id = Guid.NewGuid(), Name = $"Up Genre {tag}" };
        db.AddRange(artist, album, genre);
        await db.SaveChangesAsync();
        return new Catalog(album.Id, artist.Id, genre.Id);
    }

    private static async Task<string> CsrfAsync(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/csrf");
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task LoginAsync(HttpClient c, string email, string password)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
        req.Headers.Add("X-XSRF-TOKEN", await CsrfAsync(c));
        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(req)).StatusCode);
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        if (factory.AdminClient is { } existing) return existing;
        var c = factory.NewClient();
        await LoginAsync(c, AdminApiFactory.AdminEmail.ToLowerInvariant(), AdminApiFactory.AdminPassword);
        return factory.AdminClient = c;
    }

    private static MultipartFormDataContent Form(Catalog cat, byte[] audio, string fileName, string title,
        int? trackNumber = 3, (byte[] bytes, string name)? cover = null, Guid? albumId = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent((albumId ?? cat.AlbumId).ToString()), "albumId" },
            { new StringContent(cat.ArtistId.ToString()), "artistIds" },
            { new StringContent(cat.GenreId.ToString()), "genreIds" },
        };
        if (trackNumber is { } n) form.Add(new StringContent(n.ToString(CultureInfo.InvariantCulture)), "trackNumber");
        var file = new ByteArrayContent(audio);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        if (cover is { } cv) form.Add(new ByteArrayContent(cv.bytes), "cover", cv.name);
        return form;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient c, HttpContent content, bool withCsrf = true)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, UploadPath) { Content = content };
        if (withCsrf) req.Headers.Add("X-XSRF-TOKEN", await CsrfAsync(c));
        return await c.SendAsync(req);
    }

    private string[] MediaFiles() =>
        Directory.Exists(factory.MediaRoot)
            ? Directory.GetFiles(factory.MediaRoot, "*", SearchOption.AllDirectories).Order().ToArray()
            : [];

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(FixtureDir, name));

    private static async Task<double> ProbeSecondsAsync(string path)
    {
        var psi = new ProcessStartInfo("ffprobe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", path })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        return double.Parse(stdout.Trim(), CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Upload_ExeRenamedToMp3_Returns400_AndFfmpegNotCalled()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var exe = new byte[4096];
        exe[0] = (byte)'M'; exe[1] = (byte)'Z'; exe[2] = 0x90;
        var before = MediaFiles();
        var callsBefore = factory.Ffmpeg.Calls;
        var title = $"Evil {Guid.NewGuid():N}";

        var res = await PostAsync(c, Form(cat, exe, "song.mp3", title));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
        Assert.Equal(before, MediaFiles());
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Tracks.AnyAsync(t => t.Title == title));
    }

    [Fact]
    public async Task Upload_WrongExtension_Returns400_AndFfmpegNotCalled()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var callsBefore = factory.Ffmpeg.Calls;

        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "song.wav", "Wav"));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
    }

    [Fact]
    public async Task Upload_Over50MB_Returns413()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var big = new byte[50 * 1024 * 1024 + 1];
        "ID3"u8.CopyTo(big);
        var before = MediaFiles();
        var callsBefore = factory.Ffmpeg.Calls;

        var res = await PostAsync(c, Form(cat, big, "big.mp3", "Big"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
        Assert.Equal(before, MediaFiles());
    }

    [Fact]
    public async Task Upload_ValidMp3_CreatesFullAndPreviewFiles()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var audio = Fixture("sample-40s.mp3");
        var title = $"Valid {Guid.NewGuid():N}";

        var res = await PostAsync(c, Form(cat, audio, "my song (final).mp3", title, trackNumber: 7));

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal(title, json.GetProperty("title").GetString());
        Assert.Equal(cat.AlbumId, json.GetProperty("albumId").GetGuid());

        var full = Path.Combine(factory.MediaRoot, "full", $"{id}.mp3");
        var preview = Path.Combine(factory.MediaRoot, "preview", $"{id}.m4a");
        Assert.True(File.Exists(full));
        Assert.True(File.Exists(preview));
        Assert.Equal(audio, await File.ReadAllBytesAsync(full));
        Assert.DoesNotContain(MediaFiles(), f => f.Contains("my song", StringComparison.Ordinal));

        await using var db = factory.CreateDbContext();
        var t = await db.Tracks.SingleAsync(x => x.Id == id);
        Assert.Equal($"full/{id}.mp3", t.FullFileKey);
        Assert.Equal($"preview/{id}.m4a", t.PreviewFileKey);
        Assert.Equal(7, t.TrackNumber);
        Assert.Equal(cat.ArtistId, t.ArtistId);
        Assert.InRange(t.DurationMs, 39_000, 41_000);
        Assert.True(await db.TrackArtists.AnyAsync(x => x.TrackId == id && x.ArtistId == cat.ArtistId));
        Assert.True(await db.TrackGenres.AnyAsync(x => x.TrackId == id && x.GenreId == cat.GenreId));
    }

    [Fact]
    public async Task Preview_IsAtMost30Seconds()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();

        foreach (var name in new[] { "sample-40s.mp3", "sample-40s.m4a" })
        {
            var res = await PostAsync(c, Form(cat, Fixture(name), name, $"Preview {name}", trackNumber: null));
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            var seconds = await ProbeSecondsAsync(Path.Combine(factory.MediaRoot, "preview", $"{id}.m4a"));
            Assert.InRange(seconds, 29.0, 30.1);
            Assert.InRange(await ProbeSecondsAsync(Path.Combine(factory.MediaRoot, "full", $"{id}{Path.GetExtension(name)}")), 39.0, 41.0);
        }
    }

    [Fact]
    public async Task Upload_NonAdmin_Returns403()
    {
        var cat = await SeedCatalogAsync();
        var email = $"up-listener-{Guid.NewGuid():N}@mail.com";
        const string password = "listener password 1";
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "L",
                AuthProvider = AuthProvider.Password, PasswordHash = Hasher.Hash(password), EmailVerifiedAt = DateTime.UtcNow,
                Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var c = factory.NewClient();
        await LoginAsync(c, email, password);
        var callsBefore = factory.Ffmpeg.Calls;
        var before = MediaFiles();

        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "Listener"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
        Assert.Equal(before, MediaFiles());
    }

    [Fact]
    public async Task Upload_Anonymous_Returns401()
    {
        var cat = await SeedCatalogAsync();
        var res = await PostAsync(factory.NewClient(), Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "Anon"));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Upload_WithoutCsrfHeader_Returns400()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "NoCsrf"), withCsrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Upload_UnknownAlbum_Returns400_AndNothingWritten()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var before = MediaFiles();
        var callsBefore = factory.Ffmpeg.Calls;

        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "NoAlbum", albumId: Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
        Assert.Equal(before, MediaFiles());
    }

    [Fact]
    public async Task Upload_UndecodableAudio_Returns400_AndLeavesNoFiles()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var junk = new byte[8192];
        new Random(42).NextBytes(junk);
        "ID3"u8.CopyTo(junk); // passes the magic-byte check, but is not audio
        var before = MediaFiles();
        var title = $"Junk {Guid.NewGuid():N}";

        var res = await PostAsync(c, Form(cat, junk, "junk.mp3", title));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.DoesNotContain("ffmpeg", await res.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, MediaFiles());
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Tracks.AnyAsync(t => t.Title == title));
    }

    [Fact]
    public async Task Upload_WithPngCover_StoresAlbumImage_ThroughImageStore()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "Covered", cover: (png, "front.png")));

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("coverKey", text, StringComparison.OrdinalIgnoreCase);
        var json = JsonDocument.Parse(text).RootElement;
        var id = json.GetProperty("id").GetGuid();
        Assert.Equal($"/api/images/album/{cat.AlbumId}", json.GetProperty("coverUrl").GetString());

        await using var db = factory.CreateDbContext();
        var album = await db.Albums.SingleAsync(a => a.Id == cat.AlbumId);
        Assert.Equal($"image/album/{cat.AlbumId}.png", album.CoverKey);
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(factory.MediaRoot, "image", "album", $"{cat.AlbumId}.png")));
        // The old per-track cover path is gone.
        Assert.False(File.Exists(Path.Combine(factory.MediaRoot, "cover", $"{id}.png")));
        Assert.DoesNotContain(MediaFiles(), f => f.Contains($"{Path.DirectorySeparatorChar}cover{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        var served = await factory.NewClient().GetAsync($"/api/images/album/{cat.AlbumId}");
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(png, await served.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Upload_WithCover_ToAlbumThatHasCover_KeepsExistingCover()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0xFF, 0xD9];

        Assert.Equal(HttpStatusCode.Created,
            (await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "First", cover: (png, "a.png")))).StatusCode);
        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "b.mp3", "Second", cover: (jpeg, "b.jpg")));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal($"/api/images/album/{cat.AlbumId}",
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("coverUrl").GetString());

        await using var db = factory.CreateDbContext();
        Assert.Equal($"image/album/{cat.AlbumId}.png", (await db.Albums.SingleAsync(a => a.Id == cat.AlbumId)).CoverKey);
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(factory.MediaRoot, "image", "album", $"{cat.AlbumId}.png")));
        Assert.False(File.Exists(Path.Combine(factory.MediaRoot, "image", "album", $"{cat.AlbumId}.jpg")));
    }

    [Fact]
    public async Task Upload_WithoutCover_LeavesCoverUrlNull()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "Bare"));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("coverUrl").ValueKind);
        await using var db = factory.CreateDbContext();
        Assert.Null((await db.Albums.SingleAsync(a => a.Id == cat.AlbumId)).CoverKey);
    }

    [Fact]
    public async Task Upload_CoverNotAnImage_Returns400_AndFfmpegNotCalled()
    {
        var cat = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var callsBefore = factory.Ffmpeg.Calls;
        var before = MediaFiles();

        var res = await PostAsync(c, Form(cat, Fixture("sample-40s.mp3"), "a.mp3", "BadCover",
            cover: ("<svg onload=alert(1)>"u8.ToArray(), "cover.jpg")));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(callsBefore, factory.Ffmpeg.Calls);
        Assert.Equal(before, MediaFiles());
    }

    [Fact]
    public async Task Upload_NotMultipart_Returns400()
    {
        var c = await AdminClientAsync();
        var res = await PostAsync(c, new StringContent("{}", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Theory]
    [InlineData("a.mp3", new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData("A.MP3", new byte[] { 0xFF, 0xFB, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData("a.mp3", new byte[] { 0xFF, 0xF3, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, true)]
    [InlineData("a.m4a", new byte[] { 0, 0, 0, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20 }, true)]
    [InlineData("a.m4a", new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 }, false)] // mp3 bytes named .m4a
    [InlineData("a.mp3", new byte[] { 0, 0, 0, 0x1C, 0x66, 0x74, 0x79, 0x70, 0x4D, 0x34, 0x41, 0x20 }, false)] // m4a named .mp3
    [InlineData("a.mp3", new byte[] { 0x4D, 0x5A, 0x90, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData("a.mp3.exe", new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    [InlineData("a.mp3", new byte[] { 0x49, 0x44 }, false)]
    [InlineData("noext", new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 }, false)]
    public void AudioValidator_ChecksExtensionAndMagicBytes(string fileName, byte[] head, bool ok)
    {
        var r = AudioValidator.Validate(new MemoryStream(head), fileName, head.Length);
        Assert.Equal(ok, r.IsValid);
        if (!ok) Assert.Equal(400, r.StatusCode);
    }

    [Fact]
    public void AudioValidator_TooLong_Is413()
    {
        var head = new byte[] { 0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0, 0, 0 };
        var r = AudioValidator.Validate(new MemoryStream(head), "a.mp3", AudioValidator.MaxBytes + 1);
        Assert.False(r.IsValid);
        Assert.Equal(413, r.StatusCode);
        Assert.True(AudioValidator.Validate(new MemoryStream(head), "a.mp3", AudioValidator.MaxBytes).IsValid);
    }

    [Theory]
    [InlineData("../evil.mp3")]
    [InlineData("full/../../evil.mp3")]
    [InlineData("/etc/passwd")]
    [InlineData("full\\..\\evil.mp3")]
    [InlineData("C:\\evil.mp3")]
    [InlineData("")]
    [InlineData("full/")]
    [InlineData("full//x.mp3")]
    [InlineData("full/x.mp3\0")]
    [InlineData("full/x.mp3\n")]
    public async Task LocalMediaStorage_RejectsUnsafeKeys(string key)
    {
        var root = Directory.CreateTempSubdirectory("musicweb-keys-").FullName;
        try
        {
            var storage = new LocalMediaStorage(root);
            await Assert.ThrowsAsync<ArgumentException>(() => storage.SaveAsync(key, new MemoryStream([1, 2, 3])));
            await Assert.ThrowsAsync<ArgumentException>(() => storage.DeleteAsync(key));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(root)!, "evil.mp3", SearchOption.TopDirectoryOnly));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task LocalMediaStorage_SavesUnderRoot_AndDeletes()
    {
        var root = Directory.CreateTempSubdirectory("musicweb-keys-").FullName;
        try
        {
            var storage = new LocalMediaStorage(root);
            var key = $"full/{Guid.NewGuid()}.mp3";
            await storage.SaveAsync(key, new MemoryStream([1, 2, 3]));
            Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(root, key)));
            await storage.DeleteAsync(key);
            Assert.False(File.Exists(Path.Combine(root, key)));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task FfmpegRunner_KillsProcessOnTimeout()
    {
        var runner = new ProcessFfmpegRunner(
            Microsoft.Extensions.Options.Options.Create(new MediaOptions { ProcessTimeoutSeconds = 1 }),
            NullLogger<ProcessFfmpegRunner>.Instance);
        var sw = Stopwatch.StartNew();

        // An endless generated source: only the timeout can stop it.
        var r = await runner.RunAsync(MediaTool.Ffmpeg,
            ["-nostdin", "-hide_banner", "-f", "lavfi", "-i", "sine=frequency=440", "-f", "null", "-"], CancellationToken.None);

        Assert.True(r.TimedOut);
        Assert.False(r.Succeeded);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), $"took {sw.Elapsed}");
    }
}
