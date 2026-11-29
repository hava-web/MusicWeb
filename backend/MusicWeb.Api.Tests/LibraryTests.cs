using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Tests;

public class LibraryTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string Password = "library password 1";
    private static readonly PasswordHashing Hasher = new();

    private static async Task<string> CsrfAsync(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/csrf");
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient c, HttpMethod m, string url, object? body = null, bool csrf = true)
    {
        var req = new HttpRequestMessage(m, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (csrf) req.Headers.Add("X-XSRF-TOKEN", await CsrfAsync(c));
        return await c.SendAsync(req);
    }

    private async Task<(User User, HttpClient Client)> SignedInAsync(bool verified = true)
    {
        var email = $"lib-{Guid.NewGuid():N}@mail.com";
        var user = new User
        {
            Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "L",
            AuthProvider = AuthProvider.Password, PasswordHash = Hasher.Hash(Password),
            EmailVerifiedAt = verified ? DateTime.UtcNow : null, Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
        };
        await using (var db = factory.CreateDbContext()) { db.Users.Add(user); await db.SaveChangesAsync(); }
        if (verified)
        {
            var c = factory.NewClient();
            Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Post, "/api/auth/login", new { email, password = Password })).StatusCode);
            return (user, c);
        }
        string token;
        await using (var scope = factory.Services.CreateAsyncScope())
            (token, _) = await scope.ServiceProvider.GetRequiredService<SessionService>().CreateAsync(user.Id);
        var raw = factory.NewClient(handleCookies: false);
        raw.DefaultRequestHeaders.Add("Cookie", $"{SessionService.CookieName}={token}");
        return (user, raw);
    }

    private async Task<(Guid Artist, Guid Album, List<Guid> Tracks)> SeedTracksAsync(int count, bool hiddenAlbum = false)
    {
        await using var db = factory.CreateDbContext();
        var artist = new Artist { Id = Guid.NewGuid(), Name = "Lib Artist", CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = "Lib Album", ArtistId = artist.Id, IsHidden = hiddenAlbum, CreatedAt = DateTime.UtcNow };
        db.AddRange(artist, album);
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var t = new Track
            {
                Id = Guid.NewGuid(), Title = $"Lib Track {i}", AlbumId = album.Id, ArtistId = artist.Id, DurationMs = 1000,
                FullFileKey = "f", PreviewFileKey = "p", CreatedAt = DateTime.UtcNow,
            };
            db.Tracks.Add(t);
            ids.Add(t.Id);
        }
        await db.SaveChangesAsync();
        return (artist.Id, album.Id, ids);
    }

    private static async Task<Guid> CreatePlaylistAsync(HttpClient c, string name = "Mine")
    {
        var res = await SendAsync(c, HttpMethod.Post, "/api/me/playlists", new { name });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> AddTrack(HttpClient c, Guid playlist, Guid track, int? position = null) =>
        SendAsync(c, HttpMethod.Post, $"/api/me/playlists/{playlist}/tracks", new { trackId = track, position });

    private static async Task<JsonElement> ReadPlaylist(HttpClient c, Guid id)
    {
        var res = await c.GetAsync($"/api/me/playlists/{id}");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Playlist_501stTrack_Returns409()
    {
        var (user, c) = await SignedInAsync();
        var (_, _, tracks) = await SeedTracksAsync(501);
        var playlistId = await CreatePlaylistAsync(c);
        await using (var db = factory.CreateDbContext())
        {
            for (var i = 0; i < 500; i++)
                db.PlaylistTracks.Add(new PlaylistTrack { PlaylistId = playlistId, TrackId = tracks[i], Position = i, AddedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await AddTrack(c, playlistId, tracks[500])).StatusCode);
        Assert.Equal(500, (await ReadPlaylist(c, playlistId)).GetProperty("tracks").GetArrayLength());
    }

    [Fact]
    public async Task Playlist_201stPlaylist_Returns409()
    {
        var (user, c) = await SignedInAsync();
        await using (var db = factory.CreateDbContext())
        {
            for (var i = 0; i < 200; i++)
                db.Playlists.Add(new Playlist { Id = Guid.NewGuid(), UserId = user.Id, Name = $"P{i}", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(c, HttpMethod.Post, "/api/me/playlists", new { name = "one too many" })).StatusCode);
        var list = await (await c.GetAsync("/api/me/playlists")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(200, list.GetArrayLength());
    }

    [Fact]
    public async Task Playlist_ContainingHiddenTrack_ListsItWithoutCrashing_AndSkipsItInPlayback()
    {
        var (_, c) = await SignedInAsync();
        var (_, _, tracks) = await SeedTracksAsync(2);
        var playlistId = await CreatePlaylistAsync(c);
        foreach (var t in tracks) Assert.Equal(HttpStatusCode.NoContent, (await AddTrack(c, playlistId, t)).StatusCode);
        await using (var db = factory.CreateDbContext())
            await db.Tracks.Where(t => t.Id == tracks[0]).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsHidden, true));

        var pl = await ReadPlaylist(c, playlistId);
        var rows = pl.GetProperty("tracks").EnumerateArray().ToList();
        Assert.Equal(2, rows.Count);
        Assert.False(rows[0].GetProperty("isAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("title").ValueKind);
        Assert.True(rows[1].GetProperty("isAvailable").GetBoolean());
        // Playback skips it: the stream endpoint 404s the hidden track.
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/tracks/{tracks[0]}/stream")).StatusCode);
    }

    [Fact]
    public async Task Library_RequiresSignIn_Returns401ForGuest()
    {
        var guest = factory.NewClient();
        var id = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync("/api/me/playlists")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await guest.GetAsync($"/api/me/liked/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(guest, HttpMethod.Put, $"/api/me/follows/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(guest, HttpMethod.Post, "/api/me/playlists", new { name = "x" })).StatusCode);

        var (_, unverified) = await SignedInAsync(verified: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await unverified.GetAsync("/api/me/playlists")).StatusCode);
    }

    [Fact]
    public async Task Library_StateChange_WithoutAntiForgeryToken_Returns400()
    {
        var (_, c) = await SignedInAsync();
        var res = await SendAsync(c, HttpMethod.Post, "/api/me/playlists", new { name = "x" }, csrf: false);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Follow_Twice_IsIdempotent()
    {
        var (user, c) = await SignedInAsync();
        var (artistId, albumId, tracks) = await SeedTracksAsync(1);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/follows/{artistId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/follows/{artistId}")).StatusCode);
        await using (var db = factory.CreateDbContext())
            Assert.Equal(1, await db.FollowedArtists.CountAsync(f => f.UserId == user.Id));
        Assert.True((await (await c.GetAsync($"/api/me/follows/{artistId}")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("active").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Delete, $"/api/me/follows/{artistId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Delete, $"/api/me/follows/{artistId}")).StatusCode);

        // Same for liked songs and saved albums.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/liked/{tracks[0]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/liked/{tracks[0]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/saved-albums/{albumId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/saved-albums/{albumId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Delete, $"/api/me/liked/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Playlist_AnotherUsersPlaylist_Returns404_ForEveryOperation()
    {
        var (_, owner) = await SignedInAsync();
        var (_, other) = await SignedInAsync();
        var (_, _, tracks) = await SeedTracksAsync(2);
        var id = await CreatePlaylistAsync(owner, "Private");
        Assert.Equal(HttpStatusCode.NoContent, (await AddTrack(owner, id, tracks[0])).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/me/playlists/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(other, HttpMethod.Patch, $"/api/me/playlists/{id}", new { name = "Hacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AddTrack(other, id, tracks[1])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(other, HttpMethod.Delete, $"/api/me/playlists/{id}/tracks/{tracks[0]}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(other, HttpMethod.Put, $"/api/me/playlists/{id}/order", new { trackIds = new[] { tracks[0] } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(other, HttpMethod.Delete, $"/api/me/playlists/{id}")).StatusCode);

        var after = await ReadPlaylist(owner, id);
        Assert.Equal("Private", after.GetProperty("name").GetString());
        Assert.Equal(1, after.GetProperty("tracks").GetArrayLength());
        var theirs = await (await other.GetAsync("/api/me/playlists")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(theirs.EnumerateArray(), p => p.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Playlist_PositionsStayContiguous_AfterInsertRemoveAndReorder()
    {
        var (_, c) = await SignedInAsync();
        var (_, _, t) = await SeedTracksAsync(4);
        var id = await CreatePlaylistAsync(c);
        foreach (var x in t.Take(3)) await AddTrack(c, id, x);
        Assert.Equal(HttpStatusCode.NoContent, (await AddTrack(c, id, t[3], position: 1)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await AddTrack(c, id, t[3])).StatusCode); // duplicate

        async Task<(int[] Positions, Guid[] Ids)> Read()
        {
            var rows = (await ReadPlaylist(c, id)).GetProperty("tracks").EnumerateArray().ToList();
            return (rows.Select(r => r.GetProperty("position").GetInt32()).ToArray(), rows.Select(r => r.GetProperty("trackId").GetGuid()).ToArray());
        }
        var (pos, ids) = await Read();
        Assert.Equal([0, 1, 2, 3], pos);
        Assert.Equal([t[0], t[3], t[1], t[2]], ids);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Delete, $"/api/me/playlists/{id}/tracks/{t[3]}")).StatusCode);
        (pos, ids) = await Read();
        Assert.Equal([0, 1, 2], pos);
        Assert.Equal([t[0], t[1], t[2]], ids);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(c, HttpMethod.Put, $"/api/me/playlists/{id}/order", new { trackIds = new[] { t[2], t[0], t[1] } })).StatusCode);
        (pos, ids) = await Read();
        Assert.Equal([0, 1, 2], pos);
        Assert.Equal([t[2], t[0], t[1]], ids);

        // Order must be exactly the current set.
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(c, HttpMethod.Put, $"/api/me/playlists/{id}/order", new { trackIds = new[] { t[2], t[0] } })).StatusCode);
    }

    [Fact]
    public async Task Playlist_AddingHiddenOrDeletedTrack_Returns400()
    {
        var (_, c) = await SignedInAsync();
        var id = await CreatePlaylistAsync(c);
        var (_, _, onHiddenAlbum) = await SeedTracksAsync(1, hiddenAlbum: true);
        var (_, _, normal) = await SeedTracksAsync(2);
        await using (var db = factory.CreateDbContext())
        {
            await db.Tracks.Where(t => t.Id == normal[0]).ExecuteUpdateAsync(s => s.SetProperty(t => t.IsHidden, true));
            await db.Tracks.Where(t => t.Id == normal[1]).ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, DateTime.UtcNow));
        }
        foreach (var t in new[] { onHiddenAlbum[0], normal[0], normal[1], Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.BadRequest, (await AddTrack(c, id, t)).StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\u0007name")]
    public async Task Playlist_InvalidName_Returns400(string name)
    {
        var (_, c) = await SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(c, HttpMethod.Post, "/api/me/playlists", new { name })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(c, HttpMethod.Post, "/api/me/playlists", new { name = new string('a', 101) })).StatusCode);
        var id = await CreatePlaylistAsync(c, "  trimmed  ");
        Assert.Equal("trimmed", (await ReadPlaylist(c, id)).GetProperty("name").GetString());
    }

    [Fact]
    public async Task Liked_List_ReturnsOnlyCallersRows_NewestFirst_FlagsUnavailable_AndIsCapped()
    {
        var (user, c) = await SignedInAsync();
        var (other, _) = await SignedInAsync();
        var (_, _, t) = await SeedTracksAsync(503);
        await using (var db = factory.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            for (var i = 0; i < 502; i++)
                db.LikedTracks.Add(new LikedTrack { UserId = user.Id, TrackId = t[i], LikedAt = now.AddSeconds(i) });
            db.LikedTracks.Add(new LikedTrack { UserId = other.Id, TrackId = t[502], LikedAt = now });
            await db.SaveChangesAsync();
            await db.Tracks.Where(x => x.Id == t[501]).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsHidden, true));
        }
        var res = await c.GetAsync("/api/me/liked");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(500, json.GetArrayLength());
        Assert.Equal(t[501], json[0].GetProperty("id").GetGuid());
        Assert.False(json[0].GetProperty("isAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json[0].GetProperty("title").ValueKind);
        Assert.Equal(t[500], json[1].GetProperty("id").GetGuid());
        Assert.True(json[1].GetProperty("isAvailable").GetBoolean());
        Assert.Equal("Lib Artist", json[1].GetProperty("artistName").GetString());
        Assert.DoesNotContain(json.EnumerateArray(), e => e.GetProperty("id").GetGuid() == t[502]);
        Assert.False(json[1].TryGetProperty("userId", out _));
    }

    [Fact]
    public async Task SavedAlbums_List_ReturnsOnlyCallersRows_NewestFirst_OmitsHidden()
    {
        var (user, c) = await SignedInAsync();
        var (other, _) = await SignedInAsync();
        var (_, a1, _) = await SeedTracksAsync(0);
        var (_, a2, _) = await SeedTracksAsync(0);
        var (_, a3, _) = await SeedTracksAsync(0, hiddenAlbum: true);
        await using (var db = factory.CreateDbContext())
        {
            var now = DateTime.UtcNow;
            db.SavedAlbums.AddRange(
                new SavedAlbum { UserId = user.Id, AlbumId = a1, SavedAt = now },
                new SavedAlbum { UserId = user.Id, AlbumId = a2, SavedAt = now.AddMinutes(1) },
                new SavedAlbum { UserId = user.Id, AlbumId = a3, SavedAt = now.AddMinutes(2) },
                new SavedAlbum { UserId = other.Id, AlbumId = a1, SavedAt = now });
            await db.SaveChangesAsync();
        }
        var json = await (await c.GetAsync("/api/me/saved-albums")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([a2, a1], json.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToArray());
        Assert.Equal("Lib Artist", json[0].GetProperty("artistName").GetString());
        Assert.False(json[0].TryGetProperty("userId", out _));
    }

    [Fact]
    public async Task Follows_List_ReturnsOnlyCallersRows_NewestFirst_OmitsHidden()
    {
        var (user, c) = await SignedInAsync();
        var (other, _) = await SignedInAsync();
        var (a1, _, _) = await SeedTracksAsync(0);
        var (a2, _, _) = await SeedTracksAsync(0);
        var hidden = Guid.NewGuid();
        await using (var db = factory.CreateDbContext())
        {
            db.Artists.Add(new Artist { Id = hidden, Name = "Hidden", IsHidden = true, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            var now = DateTime.UtcNow;
            db.FollowedArtists.AddRange(
                new FollowedArtist { UserId = user.Id, ArtistId = a1, FollowedAt = now },
                new FollowedArtist { UserId = user.Id, ArtistId = a2, FollowedAt = now.AddMinutes(1) },
                new FollowedArtist { UserId = user.Id, ArtistId = hidden, FollowedAt = now.AddMinutes(2) },
                new FollowedArtist { UserId = other.Id, ArtistId = a1, FollowedAt = now });
            await db.SaveChangesAsync();
        }
        var json = await (await c.GetAsync("/api/me/follows")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal([a2, a1], json.EnumerateArray().Select(e => e.GetProperty("id").GetGuid()).ToArray());
        Assert.False(json[0].TryGetProperty("userId", out _));
    }

    private static void AssertNoKeys(string json)
    {
        Assert.DoesNotContain("coverKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("imageKey", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SavedAlbums_ReturnCoverUrl_NotKey()
    {
        var (user, c) = await SignedInAsync();
        var (_, withImg, _) = await SeedTracksAsync(0);
        var (_, without, _) = await SeedTracksAsync(0);
        await using (var db = factory.CreateDbContext())
        {
            (await db.Albums.SingleAsync(a => a.Id == withImg)).CoverKey = $"image/album/{withImg}.png";
            var now = DateTime.UtcNow;
            db.SavedAlbums.AddRange(new SavedAlbum { UserId = user.Id, AlbumId = withImg, SavedAt = now.AddMinutes(1) },
                new SavedAlbum { UserId = user.Id, AlbumId = without, SavedAt = now });
            await db.SaveChangesAsync();
        }
        var text = await (await c.GetAsync("/api/me/saved-albums")).Content.ReadAsStringAsync();
        AssertNoKeys(text);
        var json = JsonDocument.Parse(text).RootElement;
        Assert.Equal($"/api/images/album/{withImg:D}", json[0].GetProperty("coverUrl").GetString());
        Assert.Equal(JsonValueKind.Null, json[1].GetProperty("coverUrl").ValueKind);
    }

    [Fact]
    public async Task Follows_ReturnImageUrl_NotKey()
    {
        var (user, c) = await SignedInAsync();
        var (withImg, _, _) = await SeedTracksAsync(0);
        var (without, _, _) = await SeedTracksAsync(0);
        await using (var db = factory.CreateDbContext())
        {
            (await db.Artists.SingleAsync(a => a.Id == withImg)).ImageKey = $"image/artist/{withImg}.png";
            var now = DateTime.UtcNow;
            db.FollowedArtists.AddRange(new FollowedArtist { UserId = user.Id, ArtistId = withImg, FollowedAt = now.AddMinutes(1) },
                new FollowedArtist { UserId = user.Id, ArtistId = without, FollowedAt = now });
            await db.SaveChangesAsync();
        }
        var text = await (await c.GetAsync("/api/me/follows")).Content.ReadAsStringAsync();
        AssertNoKeys(text);
        var json = JsonDocument.Parse(text).RootElement;
        Assert.Equal($"/api/images/artist/{withImg:D}", json[0].GetProperty("imageUrl").GetString());
        Assert.Equal(JsonValueKind.Null, json[1].GetProperty("imageUrl").ValueKind);
    }

    [Fact]
    public async Task PlaylistTracks_ReturnCoverUrl_NotKey_AndLikedHasNoKeys()
    {
        var (user, c) = await SignedInAsync();
        var (_, withImg, t1) = await SeedTracksAsync(1);
        var (_, _, t2) = await SeedTracksAsync(1);
        await using (var db = factory.CreateDbContext())
        {
            (await db.Albums.SingleAsync(a => a.Id == withImg)).CoverKey = $"image/album/{withImg}.png";
            db.LikedTracks.Add(new LikedTrack { UserId = user.Id, TrackId = t1[0], LikedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var pid = await CreatePlaylistAsync(c);
        Assert.Equal(HttpStatusCode.NoContent, (await AddTrack(c, pid, t1[0])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AddTrack(c, pid, t2[0])).StatusCode);
        var text = await (await c.GetAsync($"/api/me/playlists/{pid}")).Content.ReadAsStringAsync();
        AssertNoKeys(text);
        var tracks = JsonDocument.Parse(text).RootElement.GetProperty("tracks");
        Assert.Equal($"/api/images/album/{withImg:D}", tracks[0].GetProperty("coverUrl").GetString());
        Assert.Equal(JsonValueKind.Null, tracks[1].GetProperty("coverUrl").ValueKind);
        AssertNoKeys(await (await c.GetAsync("/api/me/liked")).Content.ReadAsStringAsync());
        AssertNoKeys(await (await c.GetAsync("/api/me/playlists")).Content.ReadAsStringAsync());
    }
}
