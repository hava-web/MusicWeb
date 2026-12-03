using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Tests;

/// <summary>B3: genres, tracks by genre, image URLs in catalog DTOs, shelf images, play counting.</summary>
public class PublicCatalogTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static readonly PasswordHashing Hasher = new();
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static (Artist artist, Album album) NewArtistAlbum(AppDbContext db, string tag, bool artistHidden = false, bool albumHidden = false)
    {
        var artist = new Artist { Id = Guid.NewGuid(), Name = $"Artist {tag}", IsHidden = artistHidden, CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = $"Album {tag}", ArtistId = artist.Id, IsHidden = albumHidden, ReleaseYear = 2020, CreatedAt = DateTime.UtcNow };
        db.Artists.Add(artist);
        db.Albums.Add(album);
        return (artist, album);
    }

    private static Track NewTrack(AppDbContext db, Artist artist, Album album, string title, Genre? genre = null,
        long plays = 0, bool hidden = false, bool deleted = false)
    {
        var t = new Track
        {
            Id = Guid.NewGuid(), Title = title, AlbumId = album.Id, ArtistId = artist.Id, DurationMs = 185_000,
            FullFileKey = "f", PreviewFileKey = "p", PlaysCount = plays, IsHidden = hidden,
            DeletedAt = deleted ? DateTime.UtcNow : null, CreatedAt = DateTime.UtcNow,
        };
        db.Tracks.Add(t);
        db.TrackArtists.Add(new TrackArtist { TrackId = t.Id, ArtistId = artist.Id });
        if (genre is not null) db.TrackGenres.Add(new TrackGenre { TrackId = t.Id, GenreId = genre.Id });
        return t;
    }

    private async Task<JsonElement> GetJson(string url)
    {
        var res = await factory.NewClient().GetAsync(url);
        var text = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"GET {url}: {res.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static void AssertNoKeys(string json)
    {
        Assert.DoesNotContain("coverKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("imageKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("image/album/", json, StringComparison.Ordinal);
        Assert.DoesNotContain("image/artist/", json, StringComparison.Ordinal);
        Assert.DoesNotContain("image/genre/", json, StringComparison.Ordinal);
    }

    // ---------- genres ----------

    [Fact]
    public async Task Genres_list_only_genres_with_visible_tracks_sorted_unless_all()
    {
        var tag = Tag();
        Genre withTrack, onlyHidden, empty, second;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            var (har, hal) = NewArtistAlbum(db, tag + "h", artistHidden: true);
            withTrack = new Genre { Id = Guid.NewGuid(), Name = $"aa {tag} B", ImageKey = $"image/genre/x.png" };
            second = new Genre { Id = Guid.NewGuid(), Name = $"aa {tag} A" };
            onlyHidden = new Genre { Id = Guid.NewGuid(), Name = $"aa {tag} C" };
            empty = new Genre { Id = Guid.NewGuid(), Name = $"aa {tag} D" };
            db.Genres.AddRange(withTrack, second, onlyHidden, empty);
            NewTrack(db, ar, al, "visible", withTrack);
            NewTrack(db, ar, al, "visible2", second);
            NewTrack(db, ar, al, "hidden", onlyHidden, hidden: true);
            NewTrack(db, ar, al, "deleted", onlyHidden, deleted: true);
            NewTrack(db, har, hal, "hidden artist", onlyHidden);
            await db.SaveChangesAsync();
        }

        var res = await factory.NewClient().GetAsync("/api/genres");
        var text = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        AssertNoKeys(text);
        var mine = JsonDocument.Parse(text).RootElement.EnumerateArray()
            .Where(g => g.GetProperty("name").GetString()!.Contains(tag)).ToList();
        Assert.Equal([$"aa {tag} A", $"aa {tag} B"], mine.Select(g => g.GetProperty("name").GetString()!));
        Assert.False(mine[0].GetProperty("hasImage").GetBoolean());
        Assert.True(mine[1].GetProperty("hasImage").GetBoolean());
        Assert.Equal(withTrack.Id, mine[1].GetProperty("id").GetGuid());

        var all = (await GetJson("/api/genres?all=true")).EnumerateArray()
            .Where(g => g.GetProperty("name").GetString()!.Contains(tag)).Select(g => g.GetProperty("name").GetString()!);
        Assert.Equal([$"aa {tag} A", $"aa {tag} B", $"aa {tag} C", $"aa {tag} D"], all);
    }

    [Fact]
    public async Task Genres_list_is_capped_at_200()
    {
        await using (var db = factory.CreateDbContext())
        {
            for (var i = 0; i < 205; i++) db.Genres.Add(new Genre { Id = Guid.NewGuid(), Name = $"cap {Tag()} {i}" });
            await db.SaveChangesAsync();
        }
        Assert.Equal(200, (await GetJson("/api/genres?all=true")).GetArrayLength());
    }

    [Fact]
    public async Task Genre_tracks_are_paged_visible_only_and_404_for_unknown()
    {
        var tag = Tag();
        Guid genreId;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            var g = new Genre { Id = Guid.NewGuid(), Name = $"paged {tag}" };
            genreId = g.Id;
            db.Genres.Add(g);
            for (var i = 0; i < 5; i++) NewTrack(db, ar, al, $"T{i}", g, plays: i);
            NewTrack(db, ar, al, "Hidden", g, plays: 100, hidden: true);
            NewTrack(db, ar, al, "Deleted", g, plays: 100, deleted: true);
            NewTrack(db, ar, al, "Other genre", plays: 100);
            await db.SaveChangesAsync();
        }

        var page1 = await GetJson($"/api/genres/{genreId}/tracks?page=1&pageSize=2");
        Assert.Equal(5, page1.GetProperty("total").GetInt32());
        Assert.Equal(1, page1.GetProperty("page").GetInt32());
        Assert.Equal(2, page1.GetProperty("pageSize").GetInt32());
        Assert.Equal(["T4", "T3"], page1.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("title").GetString()!));
        var page3 = await GetJson($"/api/genres/{genreId}/tracks?page=3&pageSize=2");
        Assert.Equal(["T0"], page3.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("title").GetString()!));
        var first = page3.GetProperty("items")[0];
        Assert.Equal(185_000, first.GetProperty("durationMs").GetInt32());
        Assert.Equal($"Artist {tag}", first.GetProperty("artistName").GetString());

        var defaults = await GetJson($"/api/genres/{genreId}/tracks");
        Assert.Equal(50, defaults.GetProperty("pageSize").GetInt32());
        Assert.Equal(5, defaults.GetProperty("items").GetArrayLength());
        Assert.Equal(200, (await GetJson($"/api/genres/{genreId}/tracks?pageSize=200")).GetProperty("pageSize").GetInt32());

        var c = factory.NewClient();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/genres/{Guid.NewGuid()}/tracks")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/api/genres/{genreId}/tracks?pageSize=201")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.GetAsync($"/api/genres/{genreId}/tracks?page=0")).StatusCode);
    }

    // ---------- image URLs ----------

    [Fact]
    public async Task Artist_and_album_dtos_carry_image_urls_or_null_and_verified_flag()
    {
        var tag = Tag();
        Guid withId, withoutId, coveredAlbum, bareAlbum;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            ar.IsVerified = true;
            ar.ImageKey = $"image/artist/{ar.Id}.png";
            al.CoverKey = $"image/album/{al.Id}.jpg";
            var bare = new Album { Id = Guid.NewGuid(), Title = $"Bare {tag}", ArtistId = ar.Id, CreatedAt = DateTime.UtcNow };
            db.Albums.Add(bare);
            var plain = new Artist { Id = Guid.NewGuid(), Name = $"Plain {tag}", CreatedAt = DateTime.UtcNow };
            db.Artists.Add(plain);
            NewTrack(db, ar, al, $"Song {tag}");
            NewTrack(db, ar, bare, $"Bare song {tag}");
            await db.SaveChangesAsync();
            (withId, withoutId, coveredAlbum, bareAlbum) = (ar.Id, plain.Id, al.Id, bare.Id);
        }

        var artistRes = await factory.NewClient().GetAsync($"/api/artists/{withId}");
        var artistText = await artistRes.Content.ReadAsStringAsync();
        AssertNoKeys(artistText);
        var artist = JsonDocument.Parse(artistText).RootElement;
        Assert.True(artist.GetProperty("isVerified").GetBoolean());
        Assert.Equal($"/api/images/artist/{withId}", artist.GetProperty("imageUrl").GetString());
        var albums = artist.GetProperty("albums").EnumerateArray().ToDictionary(a => a.GetProperty("id").GetGuid());
        Assert.Equal($"/api/images/album/{coveredAlbum}", albums[coveredAlbum].GetProperty("coverUrl").GetString());
        Assert.Equal(JsonValueKind.Null, albums[bareAlbum].GetProperty("coverUrl").ValueKind);
        var top = artist.GetProperty("topTracks").EnumerateArray().ToDictionary(t => t.GetProperty("title").GetString()!);
        Assert.Equal($"/api/images/album/{coveredAlbum}", top[$"Song {tag}"].GetProperty("coverUrl").GetString());
        Assert.Equal(JsonValueKind.Null, top[$"Bare song {tag}"].GetProperty("coverUrl").ValueKind);

        var plain2 = await GetJson($"/api/artists/{withoutId}");
        Assert.False(plain2.GetProperty("isVerified").GetBoolean());
        Assert.Equal(JsonValueKind.Null, plain2.GetProperty("imageUrl").ValueKind);

        var album = await GetJson($"/api/albums/{coveredAlbum}");
        Assert.Equal($"/api/images/album/{coveredAlbum}", album.GetProperty("coverUrl").GetString());
        Assert.Equal(JsonValueKind.Null, (await GetJson($"/api/albums/{bareAlbum}")).GetProperty("coverUrl").ValueKind);

        var searchRes = await factory.NewClient().GetAsync($"/api/search?q={tag}");
        var searchText = await searchRes.Content.ReadAsStringAsync();
        AssertNoKeys(searchText);
        var search = JsonDocument.Parse(searchText).RootElement;
        var foundArtists = search.GetProperty("artists").EnumerateArray().ToDictionary(a => a.GetProperty("id").GetGuid());
        Assert.Equal($"/api/images/artist/{withId}", foundArtists[withId].GetProperty("imageUrl").GetString());
        Assert.True(foundArtists[withId].GetProperty("isVerified").GetBoolean());
        Assert.Equal(JsonValueKind.Null, foundArtists[withoutId].GetProperty("imageUrl").ValueKind);
    }

    [Fact]
    public async Task Legacy_non_image_cover_key_yields_null_url()
    {
        var tag = Tag();
        Guid albumId;
        await using (var db = factory.CreateDbContext())
        {
            var (_, al) = NewArtistAlbum(db, tag);
            al.CoverKey = $"cover/{Guid.NewGuid()}.png"; // pre-B3 upload key: not served by /api/images
            albumId = al.Id;
            await db.SaveChangesAsync();
        }
        Assert.Equal(JsonValueKind.Null, (await GetJson($"/api/albums/{albumId}")).GetProperty("coverUrl").ValueKind);
    }

    [Fact]
    public async Task Home_filters_return_newest_albums_or_most_played_tracks_and_reject_unknown()
    {
        var tag = Tag();
        Guid newestAlbumId, topTrackId;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            // Far-future timestamp and play count so these rank first regardless of other test data.
            al.CreatedAt = DateTime.UtcNow.AddYears(50);
            newestAlbumId = al.Id;
            var t = NewTrack(db, ar, al, $"Chart {tag}", plays: 1_000_000_000_000L);
            topTrackId = t.Id;
            await db.SaveChangesAsync();
        }

        var newJson = await GetJson("/api/home?filter=new");
        var newShelf = newJson.GetProperty("shelves").EnumerateArray().Single();
        Assert.Equal("Mới phát hành", newShelf.GetProperty("title").GetString());
        var firstNew = newShelf.GetProperty("items")[0];
        Assert.Equal("album", firstNew.GetProperty("type").GetString());
        Assert.Equal(newestAlbumId, firstNew.GetProperty("id").GetGuid());

        var chartJson = await GetJson("/api/home?filter=chart");
        var chartShelf = chartJson.GetProperty("shelves").EnumerateArray().Single();
        Assert.Equal("Bảng xếp hạng", chartShelf.GetProperty("title").GetString());
        var firstChart = chartShelf.GetProperty("items")[0];
        Assert.Equal("track", firstChart.GetProperty("type").GetString());
        Assert.Equal(topTrackId, firstChart.GetProperty("id").GetGuid());

        var bad = await factory.NewClient().GetAsync("/api/home?filter=mood");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Shelf_items_carry_image_urls_and_track_names_and_skip_hidden()
    {
        var tag = Tag();
        Guid shelfId, artistId, albumId, trackId, bareAlbumId;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            ar.ImageKey = $"image/artist/{ar.Id}.png";
            al.CoverKey = $"image/album/{al.Id}.png";
            var bare = new Album { Id = Guid.NewGuid(), Title = $"Bare {tag}", ArtistId = ar.Id, CreatedAt = DateTime.UtcNow };
            db.Albums.Add(bare);
            var t = NewTrack(db, ar, al, $"Song {tag}");
            var hidden = NewTrack(db, ar, al, $"Hidden {tag}", hidden: true);
            var shelf = new Shelf { Id = Guid.NewGuid(), Title = $"Shelf {tag}", Position = 5000 };
            db.Shelves.Add(shelf);
            (ShelfItemType, Guid)[] items =
            [
                (ShelfItemType.Track, t.Id), (ShelfItemType.Track, hidden.Id), (ShelfItemType.Album, al.Id),
                (ShelfItemType.Album, bare.Id), (ShelfItemType.Artist, ar.Id), (ShelfItemType.Artist, Guid.NewGuid()),
            ];
            for (var i = 0; i < items.Length; i++)
                db.ShelfItems.Add(new ShelfItem { Id = Guid.NewGuid(), ShelfId = shelf.Id, ItemType = items[i].Item1, ItemId = items[i].Item2, Position = i });
            await db.SaveChangesAsync();
            (shelfId, artistId, albumId, trackId, bareAlbumId) = (shelf.Id, ar.Id, al.Id, t.Id, bare.Id);
        }

        var res = await factory.NewClient().GetAsync("/api/home");
        var text = await res.Content.ReadAsStringAsync();
        AssertNoKeys(text);
        var shelfJson = JsonDocument.Parse(text).RootElement.GetProperty("shelves").EnumerateArray()
            .Single(s => s.GetProperty("id").GetGuid() == shelfId);
        var items2 = shelfJson.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(4, items2.Count);

        var track = items2[0];
        Assert.Equal("track", track.GetProperty("type").GetString());
        Assert.Equal(trackId, track.GetProperty("id").GetGuid());
        Assert.Equal($"/api/images/album/{albumId}", track.GetProperty("imageUrl").GetString());
        Assert.Equal($"Album {tag}", track.GetProperty("albumTitle").GetString());
        Assert.Equal($"Artist {tag}", track.GetProperty("artistName").GetString());
        Assert.Equal(artistId, track.GetProperty("artistId").GetGuid());
        Assert.Equal(albumId, track.GetProperty("albumId").GetGuid());

        Assert.Equal($"/api/images/album/{albumId}", items2[1].GetProperty("imageUrl").GetString());
        Assert.Equal($"Artist {tag}", items2[1].GetProperty("artistName").GetString());
        Assert.Equal(bareAlbumId, items2[2].GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, items2[2].GetProperty("imageUrl").ValueKind);
        Assert.Equal("artist", items2[3].GetProperty("type").GetString());
        Assert.Equal($"/api/images/artist/{artistId}", items2[3].GetProperty("imageUrl").GetString());
    }

    // ---------- plays ----------

    private static async Task<string> CsrfAsync(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/csrf");
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    /// <summary>A signed-in client, its anti-forgery token and (cookie-less clients only) the Cookie header to send.</summary>
    private async Task<(HttpClient c, string token, string? cookie)> SignedInAsync(bool verified = true)
    {
        var email = $"plays-{Guid.NewGuid():N}@mail.com";
        const string password = "listener password 1";
        var user = new User
        {
            Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "P",
            AuthProvider = AuthProvider.Password, PasswordHash = Hasher.Hash(password),
            EmailVerifiedAt = verified ? DateTime.UtcNow : null, Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
        };
        await using (var db = factory.CreateDbContext()) { db.Users.Add(user); await db.SaveChangesAsync(); }
        if (verified)
        {
            var c = factory.NewClient();
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
            req.Headers.Add(AntiForgeryConfig.HeaderName, await CsrfAsync(c));
            Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(req)).StatusCode);
            return (c, await CsrfAsync(c), null);
        }
        // Unverified password accounts cannot log in: create the session directly and carry cookies by hand.
        string session;
        await using (var scope = factory.Services.CreateAsyncScope())
            (session, _) = await scope.ServiceProvider.GetRequiredService<SessionService>().CreateAsync(user.Id);
        var raw = factory.NewClient(handleCookies: false);
        var sessionCookie = $"{SessionService.CookieName}={session}";
        var csrf = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        csrf.Headers.Add("Cookie", sessionCookie);
        var csrfRes = await raw.SendAsync(csrf);
        var token = (await csrfRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var xsrf = csrfRes.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_xsrf=")).Split(';')[0];
        return (raw, token, $"{sessionCookie}; {xsrf}");
    }

    private static Task<HttpResponseMessage> PlayAsync(HttpClient c, string? token, Guid trackId, string? cookie = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/tracks/{trackId}/plays");
        if (token is not null) req.Headers.Add(AntiForgeryConfig.HeaderName, token);
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return c.SendAsync(req);
    }

    private async Task<long> PlaysAsync(Guid trackId)
    {
        await using var db = factory.CreateDbContext();
        return await db.Tracks.Where(t => t.Id == trackId).Select(t => t.PlaysCount).SingleAsync();
    }

    private async Task<(Guid visible, Guid hidden, Guid onHiddenAlbum)> SeedPlayTracksAsync()
    {
        var tag = Tag();
        await using var db = factory.CreateDbContext();
        var (ar, al) = NewArtistAlbum(db, tag);
        var (ar2, hal) = NewArtistAlbum(db, tag + "h", albumHidden: true);
        var v = NewTrack(db, ar, al, "Play me", plays: 10);
        var h = NewTrack(db, ar, al, "Hidden", hidden: true);
        var ha = NewTrack(db, ar2, hal, "On hidden album");
        await db.SaveChangesAsync();
        return (v.Id, h.Id, ha.Id);
    }

    [Fact]
    public async Task Plays_anonymous_is_401_and_count_unchanged()
    {
        var (visible, _, _) = await SeedPlayTracksAsync();
        var c = factory.NewClient();
        var res = await PlayAsync(c, await CsrfAsync(c), visible);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(10, await PlaysAsync(visible));
    }

    [Fact]
    public async Task Plays_unverified_user_is_401()
    {
        var (visible, _, _) = await SeedPlayTracksAsync();
        var (c, token, cookie) = await SignedInAsync(verified: false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PlayAsync(c, token, visible, cookie)).StatusCode);
        Assert.Equal(10, await PlaysAsync(visible));
    }

    [Fact]
    public async Task Plays_hidden_or_missing_track_is_404()
    {
        var (_, hidden, onHiddenAlbum) = await SeedPlayTracksAsync();
        var (c, token, _) = await SignedInAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await PlayAsync(c, token, hidden)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PlayAsync(c, token, onHiddenAlbum)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PlayAsync(c, token, Guid.NewGuid())).StatusCode);
        Assert.Equal(0, await PlaysAsync(hidden));
    }

    [Fact]
    public async Task Plays_without_xsrf_token_is_rejected()
    {
        var (visible, _, _) = await SeedPlayTracksAsync();
        var (c, _, _) = await SignedInAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await PlayAsync(c, null, visible)).StatusCode);
        Assert.Equal(10, await PlaysAsync(visible));
    }

    [Fact]
    public async Task Plays_count_once_per_user_per_track_per_30_seconds()
    {
        var (visible, _, _) = await SeedPlayTracksAsync();
        var (a, tokenA, _) = await SignedInAsync();
        var (b, tokenB, _) = await SignedInAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(a, tokenA, visible)).StatusCode);
        Assert.Equal(11, await PlaysAsync(visible));
        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(a, tokenA, visible)).StatusCode); // within 30 s: not counted
        Assert.Equal(11, await PlaysAsync(visible));
        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(b, tokenB, visible)).StatusCode); // another user counts
        Assert.Equal(12, await PlaysAsync(visible));

        factory.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(a, tokenA, visible)).StatusCode);
        Assert.Equal(12, await PlaysAsync(visible));

        factory.Clock.Advance(TimeSpan.FromSeconds(11)); // > 30 s since the last counted play
        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(a, tokenA, visible)).StatusCode);
        Assert.Equal(13, await PlaysAsync(visible));
        Assert.Equal(HttpStatusCode.NoContent, (await PlayAsync(a, tokenA, visible)).StatusCode);
        Assert.Equal(13, await PlaysAsync(visible));
    }

    [Fact]
    public async Task Plays_concurrent_calls_count_once()
    {
        var (visible, _, _) = await SeedPlayTracksAsync();
        var (a, token, _) = await SignedInAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PlayAsync(a, token, visible)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        Assert.Equal(11, await PlaysAsync(visible));
    }
}
