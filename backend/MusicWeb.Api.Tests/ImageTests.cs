using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Tests;

/// <summary>Real disk store under a temp root that also records every write and delete.</summary>
public sealed class WriteRecordingMediaStorage(IMediaStorage inner) : IMediaStorage
{
    public ConcurrentQueue<string> Writes { get; } = new();
    public ConcurrentQueue<string> Deletes { get; } = new();

    public Task SaveAsync(string key, Stream content, CancellationToken ct = default)
    {
        Writes.Enqueue(key);
        return inner.SaveAsync(key, content, ct);
    }

    public Task ReplaceAsync(string key, Stream content, CancellationToken ct = default)
    {
        Writes.Enqueue(key);
        return inner.ReplaceAsync(key, content, ct);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        Deletes.Enqueue(key);
        return inner.DeleteAsync(key, ct);
    }

    public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => inner.ExistsAsync(key, ct);
    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default) => inner.OpenReadAsync(key, ct);
}

/// <summary>Database-backed host whose media root is a fresh temp directory with recorded writes.</summary>
public sealed class ImageApiFactory : AuthApiFactory, IAsyncLifetime
{
    public string MediaRoot { get; } = Directory.CreateTempSubdirectory("musicweb-image-test-").FullName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Media:Root", MediaRoot);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IMediaStorage>();
            services.AddSingleton<IMediaStorage>(_ => new WriteRecordingMediaStorage(new LocalMediaStorage(MediaRoot)));
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        try { Directory.Delete(MediaRoot, recursive: true); } catch (IOException) { }
    }
}

public class ImageTests(ImageApiFactory factory) : IClassFixture<ImageApiFactory>
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static byte[] SamplePng => File.ReadAllBytes(Path.Combine(FixtureDir, "cover-sample.png"));
    // A JPEG header followed by filler; only the magic bytes are checked.
    private static readonly byte[] TinyJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0xFF, 0xD9];

    private WriteRecordingMediaStorage Storage => (WriteRecordingMediaStorage)factory.Services.GetRequiredService<IMediaStorage>();

    private static string Quoted(byte[] bytes) => "\"" + Convert.ToHexStringLower(SHA256.HashData(bytes)) + "\"";

    private async Task<Guid> SeedAlbumAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        await using var db = factory.CreateDbContext();
        var artist = new Artist { Id = Guid.NewGuid(), Name = $"Img Artist {tag}", CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = $"Img Album {tag}", ArtistId = artist.Id, CreatedAt = DateTime.UtcNow };
        db.AddRange(artist, album);
        await db.SaveChangesAsync();
        return album.Id;
    }

    private async Task<Guid> SeedGenreAsync()
    {
        await using var db = factory.CreateDbContext();
        var genre = new Genre { Id = Guid.NewGuid(), Name = $"Img Genre {Guid.NewGuid():N}" };
        db.Add(genre);
        await db.SaveChangesAsync();
        return genre.Id;
    }

    private async Task<ImageSaveResult> SaveAsync(string kind, Guid id, byte[] bytes, long? claimedLength = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IImageStore>();
        return await store.SaveAsync(kind, id, new MemoryStream(bytes, writable: false), claimedLength ?? bytes.Length);
    }

    private async Task<ImageFile?> OpenAsync(string kind, Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IImageStore>().TryOpenAsync(kind, id);
    }

    private bool AnyWriteFor(Guid id) => Storage.Writes.Any(k => k.Contains(id.ToString(), StringComparison.Ordinal));

    private bool AnyFileOnDiskFor(Guid id) =>
        Directory.EnumerateFiles(factory.MediaRoot, "*", SearchOption.AllDirectories)
            .Any(p => p.Contains(id.ToString(), StringComparison.Ordinal));

    private static async Task AssertEmpty404Async(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Empty(await res.Content.ReadAsByteArrayAsync());
    }

    // ---------- validation (nothing written on rejection) ----------

    [Fact]
    public async Task Renamed_exe_is_rejected_and_nothing_is_written()
    {
        var id = await SeedAlbumAsync();
        // "virus.png": a Windows executable ("MZ" header). The store never sees a client file name at all.
        var exe = new byte[4096];
        exe[0] = (byte)'M'; exe[1] = (byte)'Z'; exe[2] = 0x90;

        var result = await SaveAsync("album", id, exe);

        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.Null(result.Key);
        Assert.False(AnyWriteFor(id));
        Assert.False(AnyFileOnDiskFor(id));
    }

    [Fact]
    public async Task Png_magic_without_full_signature_is_rejected()
    {
        var id = await SeedAlbumAsync();
        var result = await SaveAsync("album", id, [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x00, 0x00, 0x00]);
        Assert.Equal(400, result.StatusCode);
        Assert.False(AnyWriteFor(id));
    }

    [Fact]
    public async Task File_over_5_MB_is_rejected_and_nothing_is_written()
    {
        var id = await SeedAlbumAsync();
        var big = new byte[ImageValidator.MaxBytes + 1];
        SamplePng.CopyTo(big, 0); // valid PNG header, so only the size can fail it

        var result = await SaveAsync("album", id, big);

        Assert.False(result.IsSuccess);
        Assert.Equal(413, result.StatusCode);
        Assert.False(AnyWriteFor(id));
        Assert.False(AnyFileOnDiskFor(id));
    }

    [Fact]
    public async Task Understated_length_does_not_bypass_the_size_cap()
    {
        var id = await SeedAlbumAsync();
        var big = new byte[ImageValidator.MaxBytes + 1];
        SamplePng.CopyTo(big, 0);

        var result = await SaveAsync("album", id, big, claimedLength: 1000);

        Assert.Equal(413, result.StatusCode);
        Assert.False(AnyWriteFor(id));
    }

    [Fact]
    public async Task Exactly_5_MB_is_accepted()
    {
        var id = await SeedAlbumAsync();
        var max = new byte[ImageValidator.MaxBytes];
        SamplePng.CopyTo(max, 0);
        var result = await SaveAsync("album", id, max);
        Assert.True(result.IsSuccess, result.Error);
    }

    [Theory]
    [InlineData("track")]
    [InlineData("cover")]
    [InlineData("Album")]
    [InlineData("")]
    [InlineData("../full")]
    [InlineData("album/../../full")]
    [InlineData("album/x")]
    public async Task Unknown_or_traversal_kind_is_rejected_on_save(string kind)
    {
        var id = await SeedAlbumAsync();
        var result = await SaveAsync(kind, id, SamplePng);
        Assert.False(result.IsSuccess);
        Assert.Equal(400, result.StatusCode);
        Assert.False(AnyWriteFor(id));
    }

    [Fact]
    public async Task Id_not_in_database_is_rejected()
    {
        var id = Guid.NewGuid();
        var result = await SaveAsync("artist", id, SamplePng);
        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
        Assert.False(AnyWriteFor(id));
    }

    [Fact]
    public async Task Id_of_another_kind_is_rejected()
    {
        var albumId = await SeedAlbumAsync();
        var result = await SaveAsync("genre", albumId, SamplePng);
        Assert.Equal(404, result.StatusCode);
    }

    // ---------- save and serve ----------

    [Fact]
    public async Task Valid_png_saves_under_server_key_and_serves_with_cache_headers()
    {
        var id = await SeedAlbumAsync();
        var png = SamplePng;

        var result = await SaveAsync("album", id, png);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal($"image/album/{id}.png", result.Key);
        Assert.Equal(Quoted(png), result.ETag);
        Assert.Equal(png, await File.ReadAllBytesAsync(Path.Combine(factory.MediaRoot, "image", "album", $"{id}.png")));

        var res = await factory.NewClient().GetAsync($"/api/images/album/{id}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("image/png", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal("public, max-age=86400", res.Headers.CacheControl?.ToString());
        Assert.Equal(Quoted(png), res.Headers.ETag?.ToString());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(png, await res.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Matching_If_None_Match_returns_304_without_body()
    {
        var id = await SeedAlbumAsync();
        await SaveAsync("album", id, SamplePng);
        var c = factory.NewClient();

        var first = await c.GetAsync($"/api/images/album/{id}");
        var etag = first.Headers.ETag!;

        var req = new HttpRequestMessage(HttpMethod.Get, $"/api/images/album/{id}");
        req.Headers.IfNoneMatch.Add(etag);
        var second = await c.SendAsync(req);

        Assert.Equal(HttpStatusCode.NotModified, second.StatusCode);
        Assert.Empty(await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(etag, second.Headers.ETag);
        Assert.Equal("public, max-age=86400", second.Headers.CacheControl?.ToString());

        // A list containing the tag, and a weak form of it, also match; a different tag does not.
        var list = new HttpRequestMessage(HttpMethod.Get, $"/api/images/album/{id}");
        list.Headers.TryAddWithoutValidation("If-None-Match", $"\"abc\", W/{etag.Tag}");
        Assert.Equal(HttpStatusCode.NotModified, (await c.SendAsync(list)).StatusCode);

        var other = new HttpRequestMessage(HttpMethod.Get, $"/api/images/album/{id}");
        other.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"0000\""));
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(other)).StatusCode);
    }

    [Fact]
    public async Task Jpeg_serves_as_image_jpeg_and_replacing_with_png_removes_the_jpeg()
    {
        var id = await SeedGenreAsync();
        var jpg = await SaveAsync("genre", id, TinyJpeg);
        Assert.Equal($"image/genre/{id}.jpg", jpg.Key);

        var res = await factory.NewClient().GetAsync($"/api/images/genre/{id}");
        Assert.Equal("image/jpeg", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TinyJpeg, await res.Content.ReadAsByteArrayAsync());

        var png = await SaveAsync("genre", id, SamplePng);
        Assert.Equal($"image/genre/{id}.png", png.Key);
        Assert.False(File.Exists(Path.Combine(factory.MediaRoot, "image", "genre", $"{id}.jpg")));
        var after = await factory.NewClient().GetAsync($"/api/images/genre/{id}");
        Assert.Equal("image/png", after.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Saving_twice_with_same_type_replaces_the_file()
    {
        var id = await SeedAlbumAsync();
        await SaveAsync("album", id, TinyJpeg);
        var second = TinyJpeg.Concat(new byte[] { 1, 2, 3 }).ToArray();
        var result = await SaveAsync("album", id, second);
        Assert.True(result.IsSuccess, result.Error);
        var opened = await OpenAsync("album", id);
        Assert.NotNull(opened);
        Assert.Equal(Quoted(second), opened!.ETag);
        await opened.Content.DisposeAsync();
    }

    [Fact]
    public async Task TryOpen_returns_stream_content_type_and_etag()
    {
        var id = await SeedAlbumAsync();
        await SaveAsync("album", id, SamplePng);
        var opened = await OpenAsync("album", id);
        Assert.NotNull(opened);
        Assert.Equal("image/png", opened!.ContentType);
        Assert.Equal(Quoted(SamplePng), opened.ETag);
        using var ms = new MemoryStream();
        await opened.Content.CopyToAsync(ms);
        Assert.Equal(SamplePng, ms.ToArray());
    }

    // ---------- 404s ----------

    [Fact]
    public async Task Unknown_kind_returns_empty_404()
    {
        var id = await SeedAlbumAsync();
        await SaveAsync("album", id, SamplePng);
        await AssertEmpty404Async(await factory.NewClient().GetAsync($"/api/images/track/{id}"));
        await AssertEmpty404Async(await factory.NewClient().GetAsync($"/api/images/ALBUM/{id}"));
        Assert.Null(await OpenAsync("track", id));
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("12345")]
    [InlineData("{6f9619ff-8b86-d011-b42d-00cf4fc964ff}")]
    [InlineData("6f9619ff8b86d011b42d00cf4fc964ff")]
    [InlineData("6f9619ff-8b86-d011-b42d-00cf4fc964ff.png")]
    public async Task Malformed_id_returns_empty_404(string id) =>
        await AssertEmpty404Async(await factory.NewClient().GetAsync($"/api/images/album/{id}"));

    [Fact]
    public async Task Missing_file_returns_empty_404()
    {
        var id = await SeedAlbumAsync(); // exists in the database, but has no image
        await AssertEmpty404Async(await factory.NewClient().GetAsync($"/api/images/album/{id}"));
    }

    [Theory]
    [InlineData("/api/images/..%2Ffull/{id}")]
    [InlineData("/api/images/album%2F..%2F..%2Ffull/{id}")]
    [InlineData("/api/images/album/..%2F..%2Fcover%2F{id}")]
    [InlineData("/api/images/album/{id}%2F..%2F..%2F..%2Fsecret")]
    [InlineData("/api/images/album/%2e%2e%2f{id}")]
    [InlineData("/api/images/album/..%5C{id}")]
    public async Task Traversal_through_kind_or_id_returns_empty_404(string template)
    {
        // A real file one level up from image/album/, so a successful traversal would return 200.
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(factory.MediaRoot, "cover"));
        Directory.CreateDirectory(Path.Combine(factory.MediaRoot, "full"));
        await File.WriteAllBytesAsync(Path.Combine(factory.MediaRoot, "cover", $"{id}"), SamplePng);
        await File.WriteAllBytesAsync(Path.Combine(factory.MediaRoot, "full", $"{id}"), SamplePng);

        var res = await factory.NewClient().GetAsync(template.Replace("{id}", id.ToString()));
        await AssertEmpty404Async(res);
    }

    [Theory]
    [InlineData("../full")]
    [InlineData("album/../../full")]
    [InlineData("..")]
    [InlineData("/etc")]
    public async Task Traversal_kind_is_rejected_by_TryOpen(string kind) => Assert.Null(await OpenAsync(kind, Guid.NewGuid()));

    [Theory]
    [InlineData("image/../full/x.png")]
    [InlineData("image/album/../../x.png")]
    [InlineData("/image/album/x.png")]
    [InlineData("image\\album\\x.png")]
    [InlineData("image//x.png")]
    public void Storage_rejects_traversal_keys(string key)
    {
        var storage = new LocalMediaStorage(factory.MediaRoot);
        Assert.Throws<ArgumentException>(() => storage.PathFor(key));
    }

    [Fact]
    public async Task Stored_file_that_is_not_an_image_is_not_served()
    {
        // Defence in depth: a file placed under the image key by something else is not served as an image.
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(factory.MediaRoot, "image", "artist"));
        await File.WriteAllTextAsync(Path.Combine(factory.MediaRoot, "image", "artist", $"{id}.png"), "<script>alert(1)</script>");
        await AssertEmpty404Async(await factory.NewClient().GetAsync($"/api/images/artist/{id}"));
    }
}
