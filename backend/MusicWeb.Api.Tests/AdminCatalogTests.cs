using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Media;

namespace MusicWeb.Api.Tests;

/// <summary>Admin-seeded host with a temp media root whose writes and deletes are recorded.</summary>
public sealed class AdminCatalogApiFactory : AdminApiFactory, IAsyncLifetime
{
    public string MediaRoot { get; } = Directory.CreateTempSubdirectory("musicweb-admin-test-").FullName;
    public HttpClient? AdminClient { get; set; }
    public string? AdminToken { get; set; }
    public HttpClient? ListenerClient { get; set; }
    public string? ListenerToken { get; set; }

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

public class AdminCatalogTests(AdminCatalogApiFactory factory) : IClassFixture<AdminCatalogApiFactory>
{
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static byte[] SamplePng => File.ReadAllBytes(Path.Combine(FixtureDir, "cover-sample.png"));
    private static readonly byte[] TinyJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0xFF, 0xD9];
    private static readonly PasswordHashing Hasher = new();

    private WriteRecordingMediaStorage Storage => (WriteRecordingMediaStorage)factory.Services.GetRequiredService<IMediaStorage>();

    // ---------- clients ----------

    private static async Task<string> CsrfAsync(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/csrf");
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task<string> LoginAsync(HttpClient c, string email, string password)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
        req.Headers.Add(AntiForgeryConfig.HeaderName, await CsrfAsync(c));
        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(req)).StatusCode);
        return await CsrfAsync(c); // tokens are bound to the signed-in user
    }

    private async Task<(HttpClient c, string token)> AdminAsync()
    {
        if (factory.AdminClient is { } c0) return (c0, factory.AdminToken!);
        var c = factory.NewClient();
        factory.AdminToken = await LoginAsync(c, AdminApiFactory.AdminEmail.ToLowerInvariant(), AdminApiFactory.AdminPassword);
        factory.AdminClient = c;
        return (c, factory.AdminToken);
    }

    private async Task<(HttpClient c, string token)> ListenerAsync()
    {
        if (factory.ListenerClient is { } c0) return (c0, factory.ListenerToken!);
        var email = $"listener-{Guid.NewGuid():N}@mail.com";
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
        factory.ListenerToken = await LoginAsync(c, email, password);
        factory.ListenerClient = c;
        return (c, factory.ListenerToken);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient c, string? token, HttpMethod method, string url, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is HttpContent content) req.Content = content;
        else if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Add(AntiForgeryConfig.HeaderName, token);
        return c.SendAsync(req);
    }

    private async Task<HttpResponseMessage> AdminSendAsync(HttpMethod method, string url, object? body = null)
    {
        var (c, token) = await AdminAsync();
        return await SendAsync(c, token, method, url, body);
    }

    private async Task<JsonElement> AdminJsonAsync(HttpMethod method, string url, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var res = await AdminSendAsync(method, url, body);
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(expected == res.StatusCode, $"{method} {url}: expected {expected}, got {res.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static MultipartFormDataContent ImageForm(string field, byte[] bytes, string fileName = "x.png")
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return new MultipartFormDataContent { { part, field, fileName } };
    }

    private static string Tag() => Guid.NewGuid().ToString("N")[..10];

    // ---------- seeding ----------

    private async Task<Guid> SeedArtistAsync(string? name = null, bool hidden = false)
    {
        await using var db = factory.CreateDbContext();
        var a = new Artist { Id = Guid.NewGuid(), Name = name ?? $"Seed Artist {Tag()}", IsHidden = hidden, CreatedAt = DateTime.UtcNow };
        db.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    private async Task<Guid> SeedAlbumAsync(Guid artistId, bool hidden = false)
    {
        await using var db = factory.CreateDbContext();
        var a = new Album { Id = Guid.NewGuid(), Title = $"Seed Album {Tag()}", ArtistId = artistId, IsHidden = hidden, CreatedAt = DateTime.UtcNow };
        db.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    private async Task<Guid> SeedGenreAsync(string? name = null)
    {
        await using var db = factory.CreateDbContext();
        var g = new Genre { Id = Guid.NewGuid(), Name = name ?? $"G {Tag()}" };
        db.Add(g);
        await db.SaveChangesAsync();
        return g.Id;
    }

    private async Task<Guid> SeedTrackAsync(Guid albumId, Guid artistId, Guid? genreId = null, bool hidden = false, bool deleted = false,
        string? title = null)
    {
        await using var db = factory.CreateDbContext();
        var t = new Track
        {
            Id = Guid.NewGuid(), Title = title ?? $"Seed Track {Tag()}", AlbumId = albumId, ArtistId = artistId, DurationMs = 1000,
            FullFileKey = "full/x.mp3", PreviewFileKey = "preview/x.m4a", IsHidden = hidden,
            DeletedAt = deleted ? DateTime.UtcNow : null, CreatedAt = DateTime.UtcNow,
        };
        db.Add(t);
        db.Add(new TrackArtist { TrackId = t.Id, ArtistId = artistId });
        if (genreId is { } g) db.Add(new TrackGenre { TrackId = t.Id, GenreId = g });
        await db.SaveChangesAsync();
        return t.Id;
    }

    // ---------- authorization (every route) ----------

    public static TheoryData<string, string> Routes()
    {
        var id = Guid.NewGuid();
        return new TheoryData<string, string>
        {
            { "GET", "/api/admin/artists" },
            { "POST", "/api/admin/artists" },
            { "PATCH", $"/api/admin/artists/{id}" },
            { "PUT", $"/api/admin/artists/{id}/image" },
            { "GET", "/api/admin/albums" },
            { "POST", "/api/admin/albums" },
            { "PATCH", $"/api/admin/albums/{id}" },
            { "PUT", $"/api/admin/albums/{id}/cover" },
            { "GET", "/api/admin/genres" },
            { "POST", "/api/admin/genres" },
            { "PATCH", $"/api/admin/genres/{id}" },
            { "PUT", $"/api/admin/genres/{id}/image" },
            { "DELETE", $"/api/admin/genres/{id}" },
            { "GET", "/api/admin/tracks" },
            { "PATCH", $"/api/admin/tracks/{id}" },
            { "GET", "/api/admin/shelves" },
            { "POST", "/api/admin/shelves" },
            { "PATCH", $"/api/admin/shelves/{id}" },
            { "PUT", $"/api/admin/shelves/{id}/items" },
        };
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Anonymous_gets_401(string method, string url)
    {
        var c = factory.NewClient();
        var token = await CsrfAsync(c); // a valid anonymous token, so only the admin filter can refuse
        var res = await SendAsync(c, token, new HttpMethod(method), url, method == "GET" || method == "DELETE" ? null : new { });
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Listener_gets_403(string method, string url)
    {
        var (c, token) = await ListenerAsync();
        var res = await SendAsync(c, token, new HttpMethod(method), url, method == "GET" || method == "DELETE" ? null : new { });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Admin_write_without_xsrf_token_is_rejected()
    {
        var (c, _) = await AdminAsync();
        var res = await SendAsync(c, null, HttpMethod.Post, "/api/admin/genres", new { name = $"NoToken {Tag()}" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Genres.AnyAsync(g => g.Name.StartsWith("NoToken")));
    }

    // ---------- artists ----------

    [Fact]
    public async Task Artist_create_patch_and_list()
    {
        var name = $"  Artist {Tag()}  ";
        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/artists", new { name, bio = "Hello" }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(name.Trim(), created.GetProperty("name").GetString());
        Assert.Equal("Hello", created.GetProperty("bio").GetString());
        Assert.False(created.GetProperty("isVerified").GetBoolean());
        Assert.False(created.GetProperty("hasImage").GetBoolean());
        Assert.False(created.TryGetProperty("imageKey", out _));

        var patched = await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/artists/{id}", new { isVerified = true, isHidden = true });
        Assert.True(patched.GetProperty("isVerified").GetBoolean());
        Assert.True(patched.GetProperty("isHidden").GetBoolean());
        Assert.Equal(name.Trim(), patched.GetProperty("name").GetString()); // untouched

        var albumId = await SeedAlbumAsync(id);
        await SeedTrackAsync(albumId, id);

        var list = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/artists?q={Uri.EscapeDataString(name.Trim())}");
        var item = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(id, item.GetProperty("id").GetGuid());
        Assert.True(item.GetProperty("isHidden").GetBoolean()); // hidden artists are listed for admins
        Assert.Equal(1, item.GetProperty("trackCount").GetInt32());
        Assert.Equal(1, item.GetProperty("albumCount").GetInt32());
        Assert.Equal(1, list.GetProperty("total").GetInt32());
        Assert.Equal(1, list.GetProperty("page").GetInt32());
        Assert.Equal(50, list.GetProperty("pageSize").GetInt32());

        await using var db = factory.CreateDbContext();
        var row = await db.Artists.SingleAsync(a => a.Id == id);
        Assert.True(row.IsVerified);
        Assert.True(row.IsHidden);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\u0001name")]
    [InlineData("zero\u200Bwidth")]
    [InlineData("rtl\u202Eoverride")]
    [InlineData("bom\uFEFF")]
    public async Task Artist_invalid_name_is_400(string name)
    {
        var res = await AdminSendAsync(HttpMethod.Post, "/api/admin/artists", new { name });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Artist_name_too_long_or_missing_is_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Post, "/api/admin/artists", new { name = new string('a', 201) })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Post, "/api/admin/artists", new { bio = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Post, "/api/admin/artists", new { name = "ok", bio = new string('b', 5001) })).StatusCode);
    }

    [Fact]
    public async Task Artist_patch_unknown_is_404_and_invalid_is_400()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/artists/{Guid.NewGuid()}", new { name = "x" })).StatusCode);
        var id = await SeedArtistAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/artists/{id}", new { name = " " })).StatusCode);
    }

    [Theory]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=201")]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("pageSize=abc")]
    public async Task Paging_out_of_bounds_is_400(string query)
    {
        foreach (var path in new[] { "artists", "albums", "genres", "tracks", "shelves" })
        {
            var res = await AdminSendAsync(HttpMethod.Get, $"/api/admin/{path}?{query}");
            Assert.True(HttpStatusCode.BadRequest == res.StatusCode, $"{path}?{query}: {res.StatusCode}");
        }
    }

    [Fact]
    public async Task Paging_returns_pages_and_max_page_size_is_accepted()
    {
        var prefix = $"Pg{Tag()}";
        for (var i = 0; i < 3; i++) await SeedArtistAsync($"{prefix} {i}");

        var p1 = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/artists?q={prefix}&page=1&pageSize=2");
        var p2 = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/artists?q={prefix}&page=2&pageSize=2");
        Assert.Equal(3, p1.GetProperty("total").GetInt32());
        Assert.Equal(2, p1.GetProperty("items").GetArrayLength());
        Assert.Equal(1, p2.GetProperty("items").GetArrayLength());
        Assert.Equal($"{prefix} 2", p2.GetProperty("items")[0].GetProperty("name").GetString());

        var max = await AdminJsonAsync(HttpMethod.Get, "/api/admin/artists?pageSize=200");
        Assert.Equal(200, max.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task Search_treats_like_wildcards_literally()
    {
        var tag = Tag();
        await SeedArtistAsync($"Wild{tag} plain");
        var res = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/artists?q={Uri.EscapeDataString($"Wild{tag}%")}");
        Assert.Equal(0, res.GetProperty("total").GetInt32());
    }

    // ---------- images ----------

    [Fact]
    public async Task Artist_image_upload_sets_flag_and_serves()
    {
        var id = await SeedArtistAsync();
        var res = await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{id}/image", ImageForm("image", SamplePng));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("\"hasImage\":true", body);
        Assert.DoesNotContain("image/artist", body); // no storage key in the response

        await using (var db = factory.CreateDbContext())
            Assert.Equal($"image/artist/{id}.png", (await db.Artists.SingleAsync(a => a.Id == id)).ImageKey);

        var served = await factory.NewClient().GetAsync($"/api/images/artist/{id}");
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
    }

    [Fact]
    public async Task Image_upload_rejects_fake_image_wrong_field_and_unknown_owner()
    {
        var id = await SeedArtistAsync();
        var exe = new byte[100]; exe[0] = (byte)'M'; exe[1] = (byte)'Z';
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{id}/image", ImageForm("image", exe))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{id}/image", ImageForm("cover", SamplePng))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{id}/image", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{Guid.NewGuid()}/image", ImageForm("image", SamplePng))).StatusCode);
        Assert.DoesNotContain(Storage.Writes, k => k.Contains(id.ToString()));
        await using var db = factory.CreateDbContext();
        Assert.Null((await db.Artists.SingleAsync(a => a.Id == id)).ImageKey);
    }

    [Fact]
    public async Task Image_over_5_MB_is_413()
    {
        var id = await SeedArtistAsync();
        var big = new byte[ImageValidator.MaxBytes + 1];
        SamplePng.CopyTo(big, 0);
        var res = await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{id}/image", ImageForm("image", big));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, res.StatusCode);
        Assert.DoesNotContain(Storage.Writes, k => k.Contains(id.ToString()));
    }

    [Fact]
    public async Task Album_cover_replace_deletes_old_file_with_different_key()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId);
        // An earlier cover from the track upload flow, stored under a different key.
        var oldKey = $"cover/{Guid.NewGuid()}.png";
        await Storage.SaveAsync(oldKey, new MemoryStream(SamplePng));
        await using (var db = factory.CreateDbContext())
        {
            var album = await db.Albums.SingleAsync(a => a.Id == albumId);
            album.CoverKey = oldKey;
            await db.SaveChangesAsync();
        }

        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/albums/{albumId}/cover", ImageForm("cover", TinyJpeg))).StatusCode);
        Assert.False(await Storage.ExistsAsync(oldKey));
        Assert.True(await Storage.ExistsAsync($"image/album/{albumId}.jpg"));

        // Same owner again with the other format: the .jpg goes, the .png stays, the key follows.
        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/albums/{albumId}/cover", ImageForm("cover", SamplePng))).StatusCode);
        Assert.False(await Storage.ExistsAsync($"image/album/{albumId}.jpg"));
        Assert.True(await Storage.ExistsAsync($"image/album/{albumId}.png"));
        await using var check = factory.CreateDbContext();
        Assert.Equal($"image/album/{albumId}.png", (await check.Albums.SingleAsync(a => a.Id == albumId)).CoverKey);
    }

    [Fact]
    public async Task Genre_image_upload_sets_flag()
    {
        var id = await SeedGenreAsync();
        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/genres/{id}/image", ImageForm("image", SamplePng))).StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.Equal($"image/genre/{id}.png", (await db.Genres.SingleAsync(g => g.Id == id)).ImageKey);
    }

    [Fact]
    public async Task Image_of_hidden_artist_or_album_is_404()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId);
        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/artists/{artistId}/image", ImageForm("image", SamplePng))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/albums/{albumId}/cover", ImageForm("cover", SamplePng))).StatusCode);
        var anon = factory.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/api/images/album/{albumId}")).StatusCode);

        // Hiding the album hides its cover.
        await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/albums/{albumId}", new { isHidden = true });
        var hidden = await anon.GetAsync($"/api/images/album/{albumId}");
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Empty(await hidden.Content.ReadAsByteArrayAsync());
        await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/albums/{albumId}", new { isHidden = false });
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/api/images/album/{albumId}")).StatusCode);

        // Hiding the artist hides the artist image and the covers of its albums.
        await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/artists/{artistId}", new { isHidden = true });
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/api/images/artist/{artistId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anon.GetAsync($"/api/images/album/{albumId}")).StatusCode);
    }

    [Fact]
    public async Task Image_whose_owner_row_is_gone_is_404()
    {
        // A file under a valid key with no owner row (e.g. a deleted genre) is not served.
        var id = Guid.NewGuid();
        await Storage.ReplaceAsync($"image/genre/{id}.png", new MemoryStream(SamplePng));
        Assert.Equal(HttpStatusCode.NotFound, (await factory.NewClient().GetAsync($"/api/images/genre/{id}")).StatusCode);
    }

    // ---------- albums ----------

    [Fact]
    public async Task Album_create_patch_and_list()
    {
        var artistId = await SeedArtistAsync();
        var otherArtist = await SeedArtistAsync();
        var title = $"Album {Tag()}";
        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/albums", new { title, artistId, releaseYear = 2020 }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(2020, created.GetProperty("releaseYear").GetInt32());
        Assert.False(created.GetProperty("hasCover").GetBoolean());
        Assert.False(created.TryGetProperty("coverKey", out _));

        var patched = await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/albums/{id}", new { artistId = otherArtist, isHidden = true, releaseYear = 1999 });
        Assert.Equal(otherArtist, patched.GetProperty("artistId").GetGuid());
        Assert.True(patched.GetProperty("isHidden").GetBoolean());
        Assert.Equal(1999, patched.GetProperty("releaseYear").GetInt32());
        Assert.Equal(title, patched.GetProperty("title").GetString());

        var list = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/albums?q={Uri.EscapeDataString(title)}");
        var item = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(id, item.GetProperty("id").GetGuid());
        Assert.Equal(0, item.GetProperty("trackCount").GetInt32());
    }

    [Fact]
    public async Task Album_with_missing_artist_or_bad_fields_is_400()
    {
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Post, "/api/admin/albums", new { title = "x", artistId = Guid.NewGuid() })).StatusCode);
        var artistId = await SeedArtistAsync();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Post, "/api/admin/albums", new { title = "", artistId })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Post, "/api/admin/albums", new { title = "x", artistId, releaseYear = 99999 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Post, "/api/admin/albums", new { title = "x" })).StatusCode);
        var albumId = await SeedAlbumAsync(artistId);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/albums/{albumId}", new { artistId = Guid.NewGuid() })).StatusCode);
    }

    // ---------- genres ----------

    [Fact]
    public async Task Genre_create_rename_list_and_duplicate_is_409()
    {
        var name = $"Jazz{Tag()}";
        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/genres", new { name = $"  {name} " }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(name, created.GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.Conflict, (await AdminSendAsync(HttpMethod.Post, "/api/admin/genres", new { name = name.ToUpperInvariant() })).StatusCode);

        var other = await SeedGenreAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/genres/{other}", new { name = name.ToLowerInvariant() })).StatusCode);

        // Renaming to a different casing of its own name is allowed.
        var renamed = await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/genres/{id}", new { name = name.ToLowerInvariant() });
        Assert.Equal(name.ToLowerInvariant(), renamed.GetProperty("name").GetString());

        var list = await AdminJsonAsync(HttpMethod.Get, "/api/admin/genres?pageSize=200");
        Assert.Contains(list.GetProperty("items").EnumerateArray(), g => g.GetProperty("id").GetGuid() == id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("tab\tname")]
    [InlineData("nul\u0000")]
    [InlineData("del\u007f")]
    [InlineData("zero\u200Bwidth")]
    [InlineData("rtl\u202E")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 51
    public async Task Genre_invalid_name_is_400(string name)
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Post, "/api/admin/genres", new { name })).StatusCode);
        var id = await SeedGenreAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/genres/{id}", new { name })).StatusCode);
    }

    [Fact]
    public async Task Genre_name_of_50_chars_is_accepted()
    {
        var name = (Tag() + new string('z', 50))[..50];
        await AdminJsonAsync(HttpMethod.Post, "/api/admin/genres", new { name }, HttpStatusCode.Created);
    }

    [Fact]
    public async Task Genre_delete_in_use_is_409_otherwise_204_and_image_removed()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId);
        var used = await SeedGenreAsync();
        await SeedTrackAsync(albumId, artistId, used, deleted: true); // even a soft-deleted track blocks it
        Assert.Equal(HttpStatusCode.Conflict, (await AdminSendAsync(HttpMethod.Delete, $"/api/admin/genres/{used}")).StatusCode);

        var free = await SeedGenreAsync();
        Assert.Equal(HttpStatusCode.OK, (await AdminSendAsync(HttpMethod.Put, $"/api/admin/genres/{free}/image", ImageForm("image", SamplePng))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AdminSendAsync(HttpMethod.Delete, $"/api/admin/genres/{free}")).StatusCode);
        Assert.False(await Storage.ExistsAsync($"image/genre/{free}.png"));
        Assert.Equal(HttpStatusCode.NotFound, (await AdminSendAsync(HttpMethod.Delete, $"/api/admin/genres/{free}")).StatusCode);

        await using var db = factory.CreateDbContext();
        Assert.True(await db.Genres.AnyAsync(g => g.Id == used));
        Assert.False(await db.Genres.AnyAsync(g => g.Id == free));
    }

    // ---------- tracks ----------

    [Fact]
    public async Task Track_list_includes_hidden_and_deleted_with_flags()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId);
        var tag = Tag();
        var hidden = await SeedTrackAsync(albumId, artistId, hidden: true, title: $"TL{tag} hidden");
        var deleted = await SeedTrackAsync(albumId, artistId, deleted: true, title: $"TL{tag} deleted");

        var list = await AdminJsonAsync(HttpMethod.Get, $"/api/admin/tracks?q=TL{tag}");
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);
        var h = items.Single(i => i.GetProperty("id").GetGuid() == hidden);
        var d = items.Single(i => i.GetProperty("id").GetGuid() == deleted);
        Assert.True(h.GetProperty("isHidden").GetBoolean());
        Assert.False(h.GetProperty("isDeleted").GetBoolean());
        Assert.True(d.GetProperty("isDeleted").GetBoolean());
        Assert.Equal(artistId, h.GetProperty("artistIds")[0].GetGuid());
        Assert.False(h.TryGetProperty("fullFileKey", out _));
        Assert.DoesNotContain("full/", list.GetRawText());
    }

    [Fact]
    public async Task Track_patch_rewrites_joins_and_fields()
    {
        var primary = await SeedArtistAsync();
        var featured = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(primary);
        var otherAlbum = await SeedAlbumAsync(primary);
        var g1 = await SeedGenreAsync();
        var g2 = await SeedGenreAsync();
        var trackId = await SeedTrackAsync(albumId, primary, g1);

        var patched = await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/tracks/{trackId}", new
        {
            title = " New title ", trackNumber = 7, albumId = otherAlbum, artistIds = new[] { featured, primary },
            genreIds = new[] { g2 }, isHidden = true,
        });
        Assert.Equal("New title", patched.GetProperty("title").GetString());
        Assert.Equal(7, patched.GetProperty("trackNumber").GetInt32());
        Assert.Equal(otherAlbum, patched.GetProperty("albumId").GetGuid());
        Assert.Equal(primary, patched.GetProperty("artistId").GetGuid());
        Assert.True(patched.GetProperty("isHidden").GetBoolean());

        await using var db = factory.CreateDbContext();
        var artists = await db.TrackArtists.Where(x => x.TrackId == trackId).Select(x => x.ArtistId).ToListAsync();
        Assert.Equal(new[] { featured, primary }.OrderBy(x => x), artists.OrderBy(x => x));
        var genres = await db.TrackGenres.Where(x => x.TrackId == trackId).Select(x => x.GenreId).ToListAsync();
        Assert.Equal([g2], genres);
        var track = await db.Tracks.SingleAsync(t => t.Id == trackId);
        Assert.Equal(primary, track.ArtistId);
        Assert.Equal("full/x.mp3", track.FullFileKey); // file keys untouched
    }

    [Fact]
    public async Task Track_patch_validation()
    {
        var primary = await SeedArtistAsync();
        var other = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(primary);
        var trackId = await SeedTrackAsync(albumId, primary);
        var url = $"/api/admin/tracks/{trackId}";

        Assert.Equal(HttpStatusCode.NotFound, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/tracks/{Guid.NewGuid()}", new { title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { title = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { trackNumber = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { albumId = Guid.NewGuid() })).StatusCode);
        // The primary artist must stay in artistIds.
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { artistIds = new[] { other } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { artistIds = Array.Empty<Guid>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { artistIds = new[] { primary, Guid.NewGuid() } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { genreIds = new[] { Guid.NewGuid() } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, url, new { genreIds = Array.Empty<Guid>() })).StatusCode);

        await using var db = factory.CreateDbContext();
        Assert.Equal([primary], await db.TrackArtists.Where(x => x.TrackId == trackId).Select(x => x.ArtistId).ToListAsync());
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("zero\u200Bwidth", null)]
    [InlineData("rtl\u202E", null)]
    [InlineData("soft\u00ADhyphen", null)]
    [InlineData("bell\u0007", null)]
    [InlineData("  Tiếng Việt  ", "Tiếng Việt")]
    public void CleanName_rejects_control_and_format_characters(string raw, string? expected) =>
        Assert.Equal(expected, MusicWeb.Api.Admin.AdminHttp.CleanName(raw, 100));

    [Fact]
    public void Genre_name_comparison_key_is_culture_invariant()
    {
        var saved = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            // Under tr-TR, "I".ToLower() is dotless "ı", which would not match PostgreSQL lower().
            Assert.Equal("indie", MusicWeb.Api.Admin.AdminGenreTrackEndpoints.NameKey("INDIE"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = saved; }
    }

    /// <summary>
    /// Holds an uncommitted insert of the same join row in another transaction, lets the PATCH block on
    /// the primary key, then commits so the PATCH's insert fails with 23505. The API must answer 409.
    /// </summary>
    private async Task AssertConcurrentDuplicateJoinIs409(Guid trackId, string insertSql, object patchBody)
    {
        await using var other = factory.CreateDbContext();
        await using var tx = await other.Database.BeginTransactionAsync();
        await other.Database.ExecuteSqlRawAsync(insertSql);

        var patch = AdminSendAsync(HttpMethod.Patch, $"/api/admin/tracks/{trackId}", patchBody);

        await using (var probe = factory.CreateDbContext())
        {
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (true)
            {
                Assert.False(patch.IsCompleted, "PATCH finished without waiting on the concurrent insert");
                var waiting = await probe.Database.SqlQueryRaw<int>(
                    "SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND query ILIKE '%INSERT INTO track_%'")
                    .SingleAsync();
                if (waiting > 0) break;
                Assert.True(DateTime.UtcNow < deadline, "PATCH never blocked on the join-table insert");
                await Task.Delay(50);
            }
        }
        await tx.CommitAsync();

        var res = await patch;
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.Conflict, $"expected 409, got {res.StatusCode}: {text}");
    }

    [Fact]
    public async Task Track_patch_concurrent_duplicate_artist_is_409()
    {
        var primary = await SeedArtistAsync();
        var featured = await SeedArtistAsync();
        var trackId = await SeedTrackAsync(await SeedAlbumAsync(primary), primary);
        await AssertConcurrentDuplicateJoinIs409(trackId,
            $"INSERT INTO track_artists (track_id, artist_id) VALUES ('{trackId}', '{featured}')",
            new { artistIds = new[] { primary, featured } });
    }

    [Fact]
    public async Task Track_patch_concurrent_duplicate_genre_is_409()
    {
        var primary = await SeedArtistAsync();
        var genre = await SeedGenreAsync();
        var trackId = await SeedTrackAsync(await SeedAlbumAsync(primary), primary);
        await AssertConcurrentDuplicateJoinIs409(trackId,
            $"INSERT INTO track_genres (track_id, genre_id) VALUES ('{trackId}', '{genre}')",
            new { genreIds = new[] { genre } });
    }

    // ---------- shelves ----------

    [Fact]
    public async Task Shelf_create_patch_replace_items_and_list()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId, hidden: true); // hidden items may be placed; reads skip them
        var trackId = await SeedTrackAsync(albumId, artistId);
        var title = $"Shelf {Tag()}";

        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/shelves", new { title, position = 5 }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(5, created.GetProperty("position").GetInt32());

        var patched = await AdminJsonAsync(HttpMethod.Patch, $"/api/admin/shelves/{id}", new { title = title + "!", position = 2 });
        Assert.Equal(title + "!", patched.GetProperty("title").GetString());
        Assert.Equal(2, patched.GetProperty("position").GetInt32());

        var items = new object[]
        {
            new { itemType = "Album", itemId = albumId },
            new { itemType = "Track", itemId = trackId },
            new { itemType = "Artist", itemId = artistId },
        };
        var replaced = await AdminJsonAsync(HttpMethod.Put, $"/api/admin/shelves/{id}/items", items);
        var got = replaced.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(["Album", "Track", "Artist"], got.Select(i => i.GetProperty("itemType").GetString()));
        Assert.Equal(albumId, got[0].GetProperty("itemId").GetGuid());

        // Replace again with a shorter list: the old rows are gone.
        await AdminJsonAsync(HttpMethod.Put, $"/api/admin/shelves/{id}/items", new object[] { new { itemType = "Artist", itemId = artistId } });
        await using (var db = factory.CreateDbContext())
        {
            var rows = await db.ShelfItems.Where(i => i.ShelfId == id).OrderBy(i => i.Position).ToListAsync();
            Assert.Single(rows);
            Assert.Equal(ShelfItemType.Artist, rows[0].ItemType);
        }

        var list = await AdminJsonAsync(HttpMethod.Get, "/api/admin/shelves?pageSize=200");
        var shelf = list.GetProperty("items").EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == id);
        Assert.Equal(1, shelf.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Shelf_create_without_position_goes_last()
    {
        var first = await AdminJsonAsync(HttpMethod.Post, "/api/admin/shelves", new { title = $"S {Tag()}" }, HttpStatusCode.Created);
        var second = await AdminJsonAsync(HttpMethod.Post, "/api/admin/shelves", new { title = $"S {Tag()}" }, HttpStatusCode.Created);
        Assert.True(second.GetProperty("position").GetInt32() > first.GetProperty("position").GetInt32());
    }

    [Fact]
    public async Task Shelf_items_reject_unknown_type_missing_id_and_duplicates()
    {
        var artistId = await SeedArtistAsync();
        var albumId = await SeedAlbumAsync(artistId);
        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/shelves", new { title = $"Bad {Tag()}" }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var url = $"/api/admin/shelves/{id}/items";
        await AdminJsonAsync(HttpMethod.Put, url, new object[] { new { itemType = "Artist", itemId = artistId } });

        var bad = new object[][]
        {
            [new { itemType = "Playlist", itemId = artistId }],
            [new { itemType = "Genre", itemId = artistId }],
            [new { itemType = "artist", itemId = artistId }],
            [new { itemType = (string?)null, itemId = artistId }],
            [new { itemType = "Artist", itemId = Guid.NewGuid() }],
            [new { itemType = "Album", itemId = artistId }], // id of the wrong kind
            [new { itemType = "Artist", itemId = artistId }, new { itemType = "Album", itemId = albumId }, new { itemType = "Artist", itemId = artistId }],
        };
        foreach (var body in bad)
        {
            var res = await AdminSendAsync(HttpMethod.Put, url, body);
            Assert.True(HttpStatusCode.BadRequest == res.StatusCode, $"{JsonSerializer.Serialize(body)}: {res.StatusCode}");
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Put, url, new { itemType = "Artist" })).StatusCode); // not an array
        Assert.Equal(HttpStatusCode.NotFound,
            (await AdminSendAsync(HttpMethod.Put, $"/api/admin/shelves/{Guid.NewGuid()}/items", Array.Empty<object>())).StatusCode);

        // Nothing changed by the rejected requests.
        await using var db = factory.CreateDbContext();
        var rows = await db.ShelfItems.Where(i => i.ShelfId == id).ToListAsync();
        Assert.Single(rows);
        Assert.Equal(artistId, rows[0].ItemId);
    }

    [Fact]
    public async Task Shelf_items_empty_list_clears_and_invalid_title_is_400()
    {
        var created = await AdminJsonAsync(HttpMethod.Post, "/api/admin/shelves", new { title = $"Clr {Tag()}" }, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var res = await AdminJsonAsync(HttpMethod.Put, $"/api/admin/shelves/{id}/items", Array.Empty<object>());
        Assert.Equal(0, res.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Post, "/api/admin/shelves", new { title = " " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Post, "/api/admin/shelves", new { title = "x", position = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AdminSendAsync(HttpMethod.Patch, $"/api/admin/shelves/{id}", new { title = "" })).StatusCode);
    }
}
