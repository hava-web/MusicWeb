using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Tests;

/// <summary>Records every key the app asks storage about, then delegates to the real store.</summary>
public sealed class RecordingMediaStorage(IMediaStorage inner) : IMediaStorage
{
    public ConcurrentQueue<string> Touched { get; } = new();

    public Task SaveAsync(string key, Stream content, CancellationToken ct = default) => inner.SaveAsync(key, content, ct);
    public Task DeleteAsync(string key, CancellationToken ct = default) => inner.DeleteAsync(key, ct);

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default)
    {
        Touched.Enqueue(key);
        return inner.ExistsAsync(key, ct);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        Touched.Enqueue(key);
        return inner.OpenReadAsync(key, ct);
    }
}

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(string Category, LogLevel Level, string Message)> Entries { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
    public void Dispose() { }

    private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Entries.Enqueue((category, logLevel, formatter(state, exception)));
    }
}

/// <summary>Upload host whose storage records every key read and whose logs are captured.</summary>
public sealed class StreamApiFactory : UploadApiFactory
{
    public CapturingLoggerProvider Logs { get; } = new();

    // Shared across the fixture: uploads are slow and the per-email login limit is real.
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public (Guid Mp3, Guid M4a)? Tracks { get; set; }
    public HttpClient? ListenerClient { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMediaStorage>();
            services.AddSingleton<IMediaStorage>(_ => new RecordingMediaStorage(new LocalMediaStorage(MediaRoot)));
        });
    }
}

public class StreamTests(StreamApiFactory factory) : IClassFixture<StreamApiFactory>
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly PasswordHashing Hasher = new();
    private RecordingMediaStorage Storage => (RecordingMediaStorage)factory.Services.GetRequiredService<IMediaStorage>();
    private static string StreamPath(Guid id) => $"/api/tracks/{id}/stream";

    // ---------- helpers ----------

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

    private async Task<(Guid AlbumId, Guid ArtistId, Guid GenreId)> SeedCatalogAsync(bool albumHidden = false, bool artistHidden = false)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = factory.CreateDbContext();
        var artist = new Artist { Id = Guid.NewGuid(), Name = $"St Artist {tag}", IsHidden = artistHidden, CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = $"St Album {tag}", ArtistId = artist.Id, IsHidden = albumHidden, CreatedAt = DateTime.UtcNow };
        var genre = new Genre { Id = Guid.NewGuid(), Name = $"St Genre {tag}" };
        db.AddRange(artist, album, genre);
        await db.SaveChangesAsync();
        return (album.Id, artist.Id, genre.Id);
    }

    private async Task<Guid> UploadAsync(string fixture)
    {
        var (albumId, artistId, genreId) = await SeedCatalogAsync();
        var c = await AdminClientAsync();
        var form = new MultipartFormDataContent
        {
            { new StringContent($"Stream {fixture} {Guid.NewGuid():N}"), "title" },
            { new StringContent(albumId.ToString()), "albumId" },
            { new StringContent(artistId.ToString()), "artistIds" },
            { new StringContent(genreId.ToString()), "genreIds" },
        };
        var file = new ByteArrayContent(await File.ReadAllBytesAsync(Path.Combine(FixtureDir, fixture)));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fixture);
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/admin/tracks") { Content = form };
        req.Headers.Add("X-XSRF-TOKEN", await CsrfAsync(c));
        var res = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>One real MP3 track and one real M4A track (both files on disk), uploaded once per fixture.</summary>
    private async Task<(Guid Mp3, Guid M4a)> TracksAsync()
    {
        await factory.Gate.WaitAsync();
        try
        {
            return factory.Tracks ??= (await UploadAsync("sample-40s.mp3"), await UploadAsync("sample-40s.m4a"));
        }
        finally { factory.Gate.Release(); }
    }

    private async Task<User> AddUserAsync(bool verified, UserRole role = UserRole.Listener, string? password = null)
    {
        var email = $"st-{Guid.NewGuid():N}@mail.com";
        var user = new User
        {
            Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "S",
            AuthProvider = AuthProvider.Password, PasswordHash = password is null ? null : Hasher.Hash(password),
            EmailVerifiedAt = verified ? DateTime.UtcNow : null, Role = role, CreatedAt = DateTime.UtcNow,
        };
        await using var db = factory.CreateDbContext();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>A verified listener signed in through the real login endpoint.</summary>
    private async Task<HttpClient> ListenerClientAsync()
    {
        await factory.Gate.WaitAsync();
        try
        {
            if (factory.ListenerClient is { } existing) return existing;
            const string password = "listener password 1";
            var user = await AddUserAsync(verified: true, password: password);
            var c = factory.NewClient();
            await LoginAsync(c, user.Email, password);
            return factory.ListenerClient = c;
        }
        finally { factory.Gate.Release(); }
    }

    /// <summary>A client carrying a real session cookie for an unverified user (login refuses unverified users).</summary>
    private async Task<HttpClient> UnverifiedClientAsync()
    {
        var user = await AddUserAsync(verified: false);
        string token;
        await using (var scope = factory.Services.CreateAsyncScope())
            (token, _) = await scope.ServiceProvider.GetRequiredService<SessionService>().CreateAsync(user.Id);
        var c = factory.NewClient(handleCookies: false);
        c.DefaultRequestHeaders.Add("Cookie", $"{SessionService.CookieName}={token}");
        return c;
    }

    private byte[] FileBytes(string key) => File.ReadAllBytes(Path.Combine(factory.MediaRoot, key));
    private static string PreviewKey(Guid id) => $"preview/{id}.m4a";

    private async Task<Guid> AddTrackRowAsync(bool hidden = false, bool deleted = false, bool albumHidden = false,
        bool artistHidden = false, string? fullKey = null, string? previewKey = null)
    {
        var (albumId, artistId, _) = await SeedCatalogAsync(albumHidden, artistHidden);
        var id = Guid.NewGuid();
        await using var db = factory.CreateDbContext();
        db.Tracks.Add(new Track
        {
            Id = id, Title = $"Row {id:N}", AlbumId = albumId, ArtistId = artistId, DurationMs = 40_000,
            FullFileKey = fullKey ?? $"full/{id}.mp3", PreviewFileKey = previewKey ?? $"preview/{id}.m4a",
            IsHidden = hidden, DeletedAt = deleted ? DateTime.UtcNow : null, CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private static HttpRequestMessage Get(Guid id, string? range = null, HttpMethod? method = null)
    {
        var req = new HttpRequestMessage(method ?? HttpMethod.Get, StreamPath(id));
        if (range is not null) req.Headers.TryAddWithoutValidation("Range", range);
        return req;
    }

    private static void AssertNoFullKey(IEnumerable<string> touched, Guid id) =>
        Assert.DoesNotContain(touched, k => k.StartsWith("full/", StringComparison.Ordinal) || k.Contains($"full/{id}", StringComparison.Ordinal));

    // ---------- tests ----------

    [Fact]
    public async Task Stream_Guest_ReceivesPreviewFileOnly()
    {
        var (mp3, m4a) = await TracksAsync();
        foreach (var id in new[] { mp3, m4a })
        {
            var preview = FileBytes(PreviewKey(id));
            Storage.Touched.Clear();

            var res = await factory.NewClient().SendAsync(Get(id));

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("audio/mp4", res.Content.Headers.ContentType?.MediaType);
            Assert.Equal(preview.LongLength, res.Content.Headers.ContentLength);
            Assert.Contains("bytes", res.Headers.AcceptRanges);
            Assert.True(res.Headers.CacheControl?.NoStore, "stream responses differ per user and must not be cached");
            Assert.Equal(preview, await res.Content.ReadAsByteArrayAsync());
            Assert.Equal([PreviewKey(id)], Storage.Touched.ToArray());
        }
    }

    [Fact]
    public async Task Stream_UnverifiedUser_ReceivesPreviewFileOnly()
    {
        var (mp3, _) = await TracksAsync();
        var c = await UnverifiedClientAsync();
        Storage.Touched.Clear();

        var res = await c.SendAsync(Get(mp3));

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("audio/mp4", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FileBytes(PreviewKey(mp3)), await res.Content.ReadAsByteArrayAsync());
        AssertNoFullKey(Storage.Touched, mp3);
    }

    [Fact]
    public async Task Stream_SignedIn_ReceivesFullFile()
    {
        var (mp3, m4a) = await TracksAsync();
        var c = await ListenerClientAsync();

        var res = await c.SendAsync(Get(mp3));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("audio/mpeg", res.Content.Headers.ContentType?.MediaType);
        Assert.Contains("bytes", res.Headers.AcceptRanges);
        Assert.Equal(FileBytes($"full/{mp3}.mp3"), await res.Content.ReadAsByteArrayAsync());

        res = await c.SendAsync(Get(m4a));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("audio/mp4", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(FileBytes($"full/{m4a}.m4a"), await res.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Stream_RangeRequest_Returns206WithCorrectContentRange()
    {
        var (mp3, _) = await TracksAsync();
        var full = FileBytes($"full/{mp3}.mp3");
        var preview = FileBytes(PreviewKey(mp3));

        var res = await (await ListenerClientAsync()).SendAsync(Get(mp3, "bytes=100-1099"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes 100-1099/{full.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal("audio/mpeg", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(full[100..1100], await res.Content.ReadAsByteArrayAsync());

        res = await factory.NewClient().SendAsync(Get(mp3, "bytes=100-1099"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes 100-1099/{preview.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal("audio/mp4", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(preview[100..1100], await res.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Stream_Guest_CannotGetFullFileByRangeRequest()
    {
        // The real fixtures are low-bitrate, so their 128k AAC previews are LARGER than the full files. Use
        // synthetic bytes here so the full file is longer and every byte of it differs from the preview;
        // only then can "seek past the end of the preview" be tested. Storage serves bytes without decoding.
        var mp3 = await AddTrackRowAsync();
        var full = new byte[1024 * 1024];
        var preview = new byte[64 * 1024];
        Random.Shared.NextBytes(full);
        Random.Shared.NextBytes(preview);
        await Storage.SaveAsync($"full/{mp3}.mp3", new MemoryStream(full));
        await Storage.SaveAsync(PreviewKey(mp3), new MemoryStream(preview));
        var guest = factory.NewClient();
        Storage.Touched.Clear();

        // Open-ended range: ends at the preview's end, total is the preview's length.
        var res = await guest.SendAsync(Get(mp3, "bytes=0-"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes 0-{preview.Length - 1}/{preview.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal(preview, await res.Content.ReadAsByteArrayAsync());

        // A range sized for the full file is clamped to the preview.
        res = await guest.SendAsync(Get(mp3, $"bytes=0-{full.Length - 1}"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes 0-{preview.Length - 1}/{preview.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal(preview, await res.Content.ReadAsByteArrayAsync());

        // Seeking past the preview (into what only the full file has) is unsatisfiable.
        res = await guest.SendAsync(Get(mp3, $"bytes={preview.Length}-{full.Length - 1}"));
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, res.StatusCode);
        Assert.Equal($"bytes */{preview.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Empty(await res.Content.ReadAsByteArrayAsync());

        // Suffix range: the tail of the preview, not of the full file.
        res = await guest.SendAsync(Get(mp3, "bytes=-500"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes {preview.Length - 500}-{preview.Length - 1}/{preview.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal(preview[^500..], await res.Content.ReadAsByteArrayAsync());

        // Malformed, multi-range and out-of-bounds headers: whatever the framework chooses (200, 206, 416),
        // every byte comes from the preview and every length refers to the preview.
        foreach (var forged in new[] { "bytes=0-10,20-30", $"bytes=0-10,{preview.Length}-{full.Length - 1}", "items=0-100",
                     "bytes=abc", $"bytes={full.Length}-", $"bytes={full.Length - 100}-{full.Length - 1}", "bytes=-0" })
        {
            res = await guest.SendAsync(Get(mp3, forged));
            var body = await res.Content.ReadAsByteArrayAsync();
            var range = res.Content.Headers.ContentRange;
            switch (res.StatusCode)
            {
                case HttpStatusCode.OK:
                    Assert.Equal(preview, body);
                    break;
                case HttpStatusCode.PartialContent:
                    Assert.Equal(preview.Length, range?.Length);
                    Assert.Equal(preview[(int)range!.From!.Value..((int)range.To!.Value + 1)], body);
                    break;
                case HttpStatusCode.RequestedRangeNotSatisfiable:
                    Assert.Equal($"bytes */{preview.Length}", range?.ToString());
                    Assert.Empty(body);
                    break;
                default:
                    Assert.Fail($"'{forged}' returned {res.StatusCode}");
                    break;
            }
        }

        // A forged session cookie is just a guest.
        var forgedCookie = factory.NewClient(handleCookies: false);
        forgedCookie.DefaultRequestHeaders.Add("Cookie", $"{SessionService.CookieName}=not-a-real-session-token");
        res = await forgedCookie.SendAsync(Get(mp3, $"bytes={preview.Length}-"));
        Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, res.StatusCode);
        res = await forgedCookie.SendAsync(Get(mp3));
        Assert.Equal(preview, await res.Content.ReadAsByteArrayAsync());

        // HEAD is not served at all (the endpoint is GET-only), so it cannot reveal the full length either.
        res = await guest.SendAsync(Get(mp3, method: HttpMethod.Head));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, res.StatusCode);
        Assert.NotEqual(full.LongLength, res.Content.Headers.ContentLength);

        AssertNoFullKey(Storage.Touched, mp3);

        // Sanity check that the synthetic full file is reachable at all, by a verified listener.
        res = await (await ListenerClientAsync()).SendAsync(Get(mp3, $"bytes={preview.Length}-{preview.Length + 99}"));
        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal($"bytes {preview.Length}-{preview.Length + 99}/{full.Length}", res.Content.Headers.ContentRange?.ToString());
        Assert.Equal(full[preview.Length..(preview.Length + 100)], await res.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Stream_Guest_DoesNotNeedTheFullFile()
    {
        // Preview on disk, full file absent: a guest is still served, which shows the full key is never consulted.
        var id = await AddTrackRowAsync();
        var preview = new byte[4096];
        Random.Shared.NextBytes(preview);
        await Storage.SaveAsync(PreviewKey(id), new MemoryStream(preview));
        Storage.Touched.Clear();

        var res = await factory.NewClient().SendAsync(Get(id, "bytes=0-"));

        Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
        Assert.Equal(preview, await res.Content.ReadAsByteArrayAsync());
        Assert.Equal([PreviewKey(id)], Storage.Touched.ToArray());
    }

    [Fact]
    public async Task Stream_HiddenTrack_Returns404()
    {
        var ids = new[]
        {
            await AddTrackRowAsync(hidden: true),
            await AddTrackRowAsync(deleted: true),
            await AddTrackRowAsync(albumHidden: true),
            await AddTrackRowAsync(artistHidden: true),
            Guid.NewGuid(), // unknown
        };
        var clients = new[] { factory.NewClient(), await ListenerClientAsync(), await AdminClientAsync() };
        Storage.Touched.Clear();

        foreach (var id in ids)
            foreach (var c in clients)
                foreach (var range in new string?[] { null, "bytes=0-" })
                {
                    var res = await c.SendAsync(Get(id, range));
                    Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
                }

        Assert.Empty(Storage.Touched);
        var notGuid = await factory.NewClient().GetAsync("/api/tracks/not-a-guid/stream");
        Assert.Equal(HttpStatusCode.NotFound, notGuid.StatusCode);
    }

    [Fact]
    public async Task Stream_MissingFile_Returns404WithoutPath_AndLogsKeyAtWarning()
    {
        var id = await AddTrackRowAsync(); // row only, nothing on disk
        var before = factory.Logs.Entries.Count;

        foreach (var c in new[] { factory.NewClient(), await ListenerClientAsync() })
        {
            var res = await c.SendAsync(Get(id));
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            var body = await res.Content.ReadAsStringAsync();
            Assert.DoesNotContain("full", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("preview", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(factory.MediaRoot, body, StringComparison.Ordinal);
            Assert.DoesNotContain(id.ToString(), body, StringComparison.OrdinalIgnoreCase);
        }

        var warnings = factory.Logs.Entries.Skip(before).Where(e => e.Level == LogLevel.Warning).Select(e => e.Message).ToArray();
        Assert.Contains(warnings, m => m.Contains(PreviewKey(id), StringComparison.Ordinal));
        Assert.Contains(warnings, m => m.Contains($"full/{id}.mp3", StringComparison.Ordinal));
        Assert.DoesNotContain(warnings, m => m.Contains(factory.MediaRoot, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Stream_DoesNotSetSessionCookieForGuest()
    {
        var (mp3, _) = await TracksAsync();
        var res = await factory.NewClient(handleCookies: false).SendAsync(Get(mp3));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.False(res.Headers.Contains("Set-Cookie"));
    }
}

public class StreamAccessTests
{
    private static User U(bool verified, UserRole role = UserRole.Listener) =>
        new() { Id = Guid.NewGuid(), EmailVerifiedAt = verified ? DateTime.UtcNow : null, Role = role };

    private static Track T(bool hidden = false, bool deleted = false, bool albumHidden = false, bool artistHidden = false,
        bool loadRelations = true) => new()
    {
        Id = Guid.NewGuid(), IsHidden = hidden, DeletedAt = deleted ? DateTime.UtcNow : null,
        Album = loadRelations ? new Album { IsHidden = albumHidden } : null,
        Artist = loadRelations ? new Artist { IsHidden = artistHidden } : null,
    };

    public static TheoryData<string, StreamDecision> Cases()
    {
        var d = new TheoryData<string, StreamDecision>();
        foreach (var u in new[] { "guest", "unverified", "verified", "admin", "unverified-admin" })
        {
            var visible = u is "verified" or "admin" ? StreamDecision.Full : StreamDecision.Preview;
            d.Add($"{u}|visible", visible);
            foreach (var t in new[] { "missing", "hidden", "deleted", "album-hidden", "artist-hidden", "relations-not-loaded" })
                d.Add($"{u}|{t}", StreamDecision.NotFound);
        }
        return d;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Decide_TruthTable(string @case, StreamDecision expected)
    {
        var parts = @case.Split('|');
        User? user = parts[0] switch
        {
            "guest" => null,
            "unverified" => U(false),
            "verified" => U(true),
            "admin" => U(true, UserRole.Admin),
            "unverified-admin" => U(false, UserRole.Admin),
            _ => throw new ArgumentOutOfRangeException(nameof(@case)),
        };
        Track? track = parts[1] switch
        {
            "visible" => T(),
            "missing" => null,
            "hidden" => T(hidden: true),
            "deleted" => T(deleted: true),
            "album-hidden" => T(albumHidden: true),
            "artist-hidden" => T(artistHidden: true),
            "relations-not-loaded" => T(loadRelations: false),
            _ => throw new ArgumentOutOfRangeException(nameof(@case)),
        };
        Assert.Equal(expected, StreamAccess.Decide(user, track));
    }
}
