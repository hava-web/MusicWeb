using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using static MusicWeb.Api.Admin.AdminHttp;

namespace MusicWeb.Api.Admin;

/// <summary>
/// Admin home-page shelves (B2). Items are replaced as a whole with <c>PUT /shelves/{id}/items</c>: the
/// body is the complete ordered list, positions are its indexes, and the old rows are deleted in the same
/// transaction. Item types are exactly <c>Track</c>, <c>Album</c>, <c>Artist</c> (case-sensitive; the
/// legacy <c>Playlist</c> value is not accepted). Hidden targets may be placed (the public read skips
/// them); missing targets, soft-deleted tracks and duplicates are rejected.
/// </summary>
public static class AdminShelfEndpoints
{
    public const int MaxTitleLength = 100;
    public const int MaxPosition = 100_000;
    public const int MaxItems = 200;

    public static RouteGroupBuilder MapAdminShelves(this RouteGroupBuilder admin)
    {
        admin.MapGet("/shelves", ListAsync);
        admin.MapPost("/shelves", CreateAsync);
        admin.MapPatch("/shelves/{id:guid}", PatchAsync);
        admin.MapPut("/shelves/{id:guid}/items", ReplaceItemsAsync);
        return admin;
    }

    private static readonly Dictionary<string, ShelfItemType> ItemTypes = new(StringComparer.Ordinal)
    {
        ["Track"] = ShelfItemType.Track,
        ["Album"] = ShelfItemType.Album,
        ["Artist"] = ShelfItemType.Artist,
    };

    private static async Task<List<AdminShelfDto>> ToDtosAsync(AppDbContext db, List<Shelf> shelves, CancellationToken ct)
    {
        var shelfIds = shelves.Select(s => s.Id).ToList();
        var items = await db.ShelfItems.AsNoTracking().Where(i => shelfIds.Contains(i.ShelfId))
            .OrderBy(i => i.Position).ThenBy(i => i.Id).ToListAsync(ct);

        List<Guid> Ids(ShelfItemType type) => items.Where(i => i.ItemType == type).Select(i => i.ItemId).Distinct().ToList();
        var trackIds = Ids(ShelfItemType.Track);
        var albumIds = Ids(ShelfItemType.Album);
        var artistIds = Ids(ShelfItemType.Artist);
        var titles = new Dictionary<(ShelfItemType, Guid), string>();
        foreach (var t in await db.Tracks.AsNoTracking().Where(t => trackIds.Contains(t.Id)).Select(t => new { t.Id, t.Title }).ToListAsync(ct))
            titles[(ShelfItemType.Track, t.Id)] = t.Title;
        foreach (var a in await db.Albums.AsNoTracking().Where(a => albumIds.Contains(a.Id)).Select(a => new { a.Id, a.Title }).ToListAsync(ct))
            titles[(ShelfItemType.Album, a.Id)] = a.Title;
        foreach (var a in await db.Artists.AsNoTracking().Where(a => artistIds.Contains(a.Id)).Select(a => new { a.Id, a.Name }).ToListAsync(ct))
            titles[(ShelfItemType.Artist, a.Id)] = a.Name;

        var byShelf = items.GroupBy(i => i.ShelfId).ToDictionary(g => g.Key, g => g.ToList());
        return shelves.Select(s => new AdminShelfDto(s.Id, s.Title, s.Position,
            (byShelf.TryGetValue(s.Id, out var list) ? list : [])
                .Select(i => new AdminShelfItemDto(i.ItemType.ToString(), i.ItemId, i.Position, titles.GetValueOrDefault((i.ItemType, i.ItemId))))
                .ToList())).ToList();
    }

    private static async Task<AdminShelfDto> LoadAsync(AppDbContext db, Guid id, CancellationToken ct) =>
        (await ToDtosAsync(db, [await db.Shelves.AsNoTracking().SingleAsync(s => s.Id == id, ct)], ct))[0];

    private static async Task<IResult> ListAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        if (!TryReadListQuery(request, out var page, out var size, out var like)) return BadRequest(BadPagingMessage);
        var query = db.Shelves.AsNoTracking();
        if (like is not null) query = query.Where(s => EF.Functions.ILike(s.Title, like, "\\"));
        var total = await query.CountAsync(ct);
        var shelves = await query.OrderBy(s => s.Position).ThenBy(s => s.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new PagedResponse<AdminShelfDto>(await ToDtosAsync(db, shelves, ct), page, size, total));
    }

    private static bool ValidPosition(int? position) => position is null or (>= 0 and <= MaxPosition);

    private static async Task<IResult> CreateAsync(HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<ShelfRequest>(request, ct);
        if (error is not null) return error;
        if (CleanName(body!.Title, MaxTitleLength) is not { } title) return BadRequest("Tiêu đề shelf phải dài 1–100 ký tự.");
        if (!ValidPosition(body.Position)) return BadRequest("Vị trí không hợp lệ (0–100000).");

        // Without a position the shelf goes last.
        var position = body.Position ?? Math.Min(MaxPosition, (await db.Shelves.MaxAsync(s => (int?)s.Position, ct) ?? -1) + 1);
        var shelf = new Shelf { Id = Guid.NewGuid(), Title = title, Position = position };
        db.Shelves.Add(shelf);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/admin/shelves/{shelf.Id}", await LoadAsync(db, shelf.Id, ct));
    }

    private static async Task<IResult> PatchAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<ShelfRequest>(request, ct);
        if (error is not null) return error;
        var shelf = await db.Shelves.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (shelf is null) return NotFound();
        if (body!.Title is not null)
        {
            if (CleanName(body.Title, MaxTitleLength) is not { } title) return BadRequest("Tiêu đề shelf phải dài 1–100 ký tự.");
            shelf.Title = title;
        }
        if (body.Position is { } position)
        {
            if (!ValidPosition(position)) return BadRequest("Vị trí không hợp lệ (0–100000).");
            shelf.Position = position;
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(await LoadAsync(db, id, ct));
    }

    private static async Task<IResult> ReplaceItemsAsync(Guid id, HttpRequest request, AppDbContext db, CancellationToken ct)
    {
        var (body, error) = await ReadJsonAsync<List<ShelfItemRequest>>(request, ct);
        if (error is not null) return error;
        if (body!.Count > MaxItems) return BadRequest("Shelf có tối đa 200 mục.");

        var parsed = new List<(ShelfItemType type, Guid id)>(body.Count);
        foreach (var item in body)
        {
            if (item is null || item.ItemType is null || !ItemTypes.TryGetValue(item.ItemType, out var type))
                return BadRequest("Loại mục không hợp lệ (Track, Album hoặc Artist).");
            if (item.ItemId is not { } itemId || itemId == Guid.Empty) return BadRequest("itemId không hợp lệ.");
            if (parsed.Contains((type, itemId))) return BadRequest("Mục bị trùng trong shelf.");
            parsed.Add((type, itemId));
        }

        if (!await db.Shelves.AnyAsync(s => s.Id == id, ct)) return NotFound();

        List<Guid> Ids(ShelfItemType t) => parsed.Where(p => p.type == t).Select(p => p.id).ToList();
        var trackIds = Ids(ShelfItemType.Track);
        var albumIds = Ids(ShelfItemType.Album);
        var artistIds = Ids(ShelfItemType.Artist);
        if (await db.Tracks.CountAsync(t => trackIds.Contains(t.Id) && t.DeletedAt == null, ct) != trackIds.Count
            || await db.Albums.CountAsync(a => albumIds.Contains(a.Id), ct) != albumIds.Count
            || await db.Artists.CountAsync(a => artistIds.Contains(a.Id), ct) != artistIds.Count)
            return BadRequest("Mục không tồn tại.");

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Lock the shelf so two concurrent replaces cannot interleave their delete and insert.
            var locked = await db.Shelves.FromSqlInterpolated($"SELECT * FROM shelves WHERE id = {id} FOR UPDATE")
                .AsNoTracking().ToListAsync(ct); // not composed, so FOR UPDATE stays top-level
            if (locked.Count == 0) return NotFound();
            await db.ShelfItems.Where(i => i.ShelfId == id).ExecuteDeleteAsync(ct);
            db.ShelfItems.AddRange(parsed.Select((p, i) => new ShelfItem
            {
                Id = Guid.NewGuid(), ShelfId = id, ItemType = p.type, ItemId = p.id, Position = i,
            }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        return Results.Ok(await LoadAsync(db, id, ct));
    }
}
