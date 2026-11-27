using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Tests;

public class CatalogTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static (Artist artist, Album album) NewArtistAlbum(AppDbContext db, string tag)
    {
        var artist = new Artist { Id = Guid.NewGuid(), Name = $"Artist {tag}", CreatedAt = DateTime.UtcNow };
        var album = new Album { Id = Guid.NewGuid(), Title = $"Album {tag}", ArtistId = artist.Id, ReleaseYear = 2020, CreatedAt = DateTime.UtcNow };
        db.Artists.Add(artist);
        db.Albums.Add(album);
        return (artist, album);
    }

    private static Track NewTrack(AppDbContext db, Artist artist, Album album, string title,
        long plays = 0, bool hidden = false, bool deleted = false, DateTime? createdAt = null, int? trackNumber = null)
    {
        var t = new Track
        {
            Id = Guid.NewGuid(), Title = title, AlbumId = album.Id, ArtistId = artist.Id, DurationMs = 185_000,
            FullFileKey = "f", PreviewFileKey = "p", PlaysCount = plays, TrackNumber = trackNumber, IsHidden = hidden,
            DeletedAt = deleted ? DateTime.UtcNow : null, CreatedAt = createdAt ?? DateTime.UtcNow,
        };
        db.Tracks.Add(t);
        db.TrackArtists.Add(new TrackArtist { TrackId = t.Id, ArtistId = artist.Id });
        return t;
    }

    private async Task<JsonElement> GetJson(string url)
    {
        var res = await factory.NewClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Titles(JsonElement arr, string prop = "title") =>
        arr.EnumerateArray().Select(e => e.GetProperty(prop).GetString()!).ToArray();

    [Fact]
    public async Task Search_IsCaseInsensitive()
    {
        var tag = Tag();
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            NewTrack(db, ar, al, $"Sunrise {tag}");
            await db.SaveChangesAsync();
        }
        var json = await GetJson($"/api/search?q={tag.ToUpperInvariant()}");
        Assert.Contains($"Sunrise {tag}", Titles(json.GetProperty("tracks")));
        Assert.Contains($"Album {tag}", Titles(json.GetProperty("albums")));
        Assert.Contains($"Artist {tag}", Titles(json.GetProperty("artists"), "name"));
        Assert.Equal(185_000, json.GetProperty("tracks")[0].GetProperty("durationMs").GetInt32());
    }

    [Fact]
    public async Task Search_ExcludesHiddenTracks()
    {
        var tag = Tag();
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            NewTrack(db, ar, al, $"Visible {tag}");
            NewTrack(db, ar, al, $"Hidden {tag}", hidden: true);
            NewTrack(db, ar, al, $"Deleted {tag}", deleted: true);
            var hiddenAlbum = new Album { Id = Guid.NewGuid(), Title = $"HiddenAlbum {tag}", ArtistId = ar.Id, IsHidden = true, CreatedAt = DateTime.UtcNow };
            db.Albums.Add(hiddenAlbum);
            db.Artists.Add(new Artist { Id = Guid.NewGuid(), Name = $"HiddenArtist {tag}", IsHidden = true, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var json = await GetJson($"/api/search?q={tag}");
        var tracks = Titles(json.GetProperty("tracks"));
        Assert.Equal([$"Visible {tag}"], tracks);
        Assert.Equal([$"Album {tag}"], Titles(json.GetProperty("albums")));
        Assert.Equal([$"Artist {tag}"], Titles(json.GetProperty("artists"), "name"));
    }

    [Fact]
    public async Task Search_EscapesLikeWildcards_AndCapsAt20()
    {
        var tag = Tag();
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            NewTrack(db, ar, al, $"100% {tag}");
            NewTrack(db, ar, al, $"1000 {tag}");
            for (var i = 0; i < 25; i++) NewTrack(db, ar, al, $"many {tag} {i}");
            await db.SaveChangesAsync();
        }
        var pct = await GetJson($"/api/search?q={Uri.EscapeDataString("0% " + tag)}");
        Assert.Equal([$"100% {tag}"], Titles(pct.GetProperty("tracks")));
        var under = await GetJson($"/api/search?q={Uri.EscapeDataString("_" + tag)}");
        Assert.Empty(under.GetProperty("tracks").EnumerateArray());
        var many = await GetJson($"/api/search?q=many%20{tag}");
        Assert.Equal(20, many.GetProperty("tracks").GetArrayLength());
        var empty = await GetJson("/api/search?q=%20");
        Assert.Empty(empty.GetProperty("tracks").EnumerateArray());
    }

    [Fact]
    public async Task ArtistPage_TopTracksOrderedByPlaysDesc()
    {
        var tag = Tag();
        Guid id;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            id = ar.Id;
            for (var i = 1; i <= 7; i++) NewTrack(db, ar, al, $"T{i}", plays: i * 10);
            NewTrack(db, ar, al, "HiddenTop", plays: 9999, hidden: true);
            NewTrack(db, ar, al, "DeletedTop", plays: 9998, deleted: true);
            db.Albums.Add(new Album { Id = Guid.NewGuid(), Title = "Secret", ArtistId = ar.Id, IsHidden = true, CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        var json = await GetJson($"/api/artists/{id}");
        Assert.Equal($"Artist {tag}", json.GetProperty("name").GetString());
        Assert.Equal(["T7", "T6", "T5", "T4", "T3"], Titles(json.GetProperty("topTracks")));
        Assert.Equal([$"Album {tag}"], Titles(json.GetProperty("albums")));
    }

    [Fact]
    public async Task ArtistPage_HiddenOrMissing_Is404()
    {
        Guid id;
        await using (var db = factory.CreateDbContext())
        {
            var a = new Artist { Id = Guid.NewGuid(), Name = "Gone", IsHidden = true, CreatedAt = DateTime.UtcNow };
            db.Artists.Add(a);
            await db.SaveChangesAsync();
            id = a.Id;
        }
        Assert.Equal(HttpStatusCode.NotFound, (await factory.NewClient().GetAsync($"/api/artists/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.NewClient().GetAsync($"/api/artists/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.NewClient().GetAsync($"/api/albums/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task AlbumPage_TracksWithoutNumber_FallBackToCreationOrder()
    {
        var tag = Tag();
        Guid id;
        var t0 = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            id = al.Id;
            NewTrack(db, ar, al, "Third", createdAt: t0.AddMinutes(3));
            NewTrack(db, ar, al, "First", createdAt: t0.AddMinutes(1));
            NewTrack(db, ar, al, "Hidden", hidden: true, createdAt: t0.AddMinutes(2));
            NewTrack(db, ar, al, "Second", createdAt: t0.AddMinutes(2));
            await db.SaveChangesAsync();
        }
        var json = await GetJson($"/api/albums/{id}");
        Assert.Equal(["First", "Second", "Third"], Titles(json.GetProperty("tracks")));
        Assert.Equal(185_000, json.GetProperty("tracks")[0].GetProperty("durationMs").GetInt32());
        Assert.Equal($"Artist {tag}", json.GetProperty("artistName").GetString());
    }

    [Fact]
    public async Task Home_ShelfItemsHiddenAreOmitted()
    {
        var tag = Tag();
        Guid shelfId;
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            var ok = NewTrack(db, ar, al, $"Ok {tag}");
            var hidden = NewTrack(db, ar, al, $"Hid {tag}", hidden: true);
            var del = NewTrack(db, ar, al, $"Del {tag}", deleted: true);
            var hAlbum = new Album { Id = Guid.NewGuid(), Title = $"HA {tag}", ArtistId = ar.Id, IsHidden = true, CreatedAt = DateTime.UtcNow };
            var hArtist = new Artist { Id = Guid.NewGuid(), Name = $"HR {tag}", IsHidden = true, CreatedAt = DateTime.UtcNow };
            db.Albums.Add(hAlbum);
            db.Artists.Add(hArtist);
            var shelf = new Shelf { Id = Guid.NewGuid(), Title = $"Shelf {tag}", Position = 1000 };
            shelfId = shelf.Id;
            db.Shelves.Add(shelf);
            (ShelfItemType, Guid)[] items =
            [
                (ShelfItemType.Track, hidden.Id), (ShelfItemType.Track, ok.Id), (ShelfItemType.Track, del.Id),
                (ShelfItemType.Album, hAlbum.Id), (ShelfItemType.Album, al.Id),
                (ShelfItemType.Artist, hArtist.Id), (ShelfItemType.Artist, ar.Id),
                (ShelfItemType.Track, Guid.NewGuid()), // dangling
                (ShelfItemType.Playlist, Guid.NewGuid()),
            ];
            for (var i = 0; i < items.Length; i++)
                db.ShelfItems.Add(new ShelfItem { Id = Guid.NewGuid(), ShelfId = shelf.Id, ItemType = items[i].Item1, ItemId = items[i].Item2, Position = i });
            await db.SaveChangesAsync();
        }
        var json = await GetJson("/api/home");
        var shelf2 = json.GetProperty("shelves").EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == shelfId);
        Assert.Equal($"Shelf {tag}", shelf2.GetProperty("title").GetString());
        var got = Titles(shelf2.GetProperty("items"));
        Assert.Equal([$"Ok {tag}", $"Album {tag}", $"Artist {tag}"], got);
    }

    [Fact]
    public async Task AlbumPage_TracksInTrackNumberOrder()
    {
        var tag = Tag();
        Guid id;
        var t0 = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await using (var db = factory.CreateDbContext())
        {
            var (ar, al) = NewArtistAlbum(db, tag);
            id = al.Id;
            NewTrack(db, ar, al, "NoNumber", createdAt: t0);
            NewTrack(db, ar, al, "Two", createdAt: t0.AddMinutes(1), trackNumber: 2);
            NewTrack(db, ar, al, "One", createdAt: t0.AddMinutes(2), trackNumber: 1);
            NewTrack(db, ar, al, "Three", createdAt: t0.AddMinutes(3), trackNumber: 3);
            await db.SaveChangesAsync();
        }
        var json = await GetJson($"/api/albums/{id}");
        Assert.Equal(["One", "Two", "Three", "NoNumber"], Titles(json.GetProperty("tracks")));
    }
}
