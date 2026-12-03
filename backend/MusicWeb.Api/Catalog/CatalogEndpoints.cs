using MusicWeb.Api.Admin;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Library;

namespace MusicWeb.Api.Catalog;

public static class CatalogEndpoints
{
    public static IServiceCollection AddCatalog(this IServiceCollection services) =>
        services.AddScoped<CatalogQueries>().AddScoped<PlayCounter>();

    /// <summary>Public (anonymous) read endpoints, plus play counting for signed-in users. Responses are DTOs only.</summary>
    public static IEndpointRouteBuilder MapCatalog(this IEndpointRouteBuilder app)
    {
        // GET /api/home[?filter=all|new|chart]: curated shelves (default), or one "new" / "chart" shelf.
        app.MapGet("/api/home", async (HttpRequest request, CatalogQueries q, CancellationToken ct) =>
        {
            var filter = request.Query["filter"].FirstOrDefault() ?? "all";
            if (filter is not ("all" or "new" or "chart"))
                return AdminHttp.BadRequest("Bộ lọc trang chủ không hợp lệ.");
            return Results.Ok(await q.GetHomeAsync(filter, ct));
        });

        app.MapGet("/api/search", async (string? q, CatalogQueries queries, CancellationToken ct) =>
            Results.Ok(await queries.SearchAsync(q, ct)));

        app.MapGet("/api/artists/{id:guid}", async (Guid id, CatalogQueries q, CancellationToken ct) =>
            await q.GetArtistAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        app.MapGet("/api/albums/{id:guid}", async (Guid id, CatalogQueries q, CancellationToken ct) =>
            await q.GetAlbumAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        // GET /api/genres[?all=true]: genres sorted by name (at most 200); without all=true only genres
        // that have a visible track.
        app.MapGet("/api/genres", async (HttpRequest request, CatalogQueries q, CancellationToken ct) =>
        {
            var all = false;
            if (request.Query["all"] is { Count: > 0 } v && (v.Count > 1 || !bool.TryParse(v[0], out all)))
                return AdminHttp.BadRequest("Tham số all không hợp lệ.");
            return Results.Ok(await q.GetGenresAsync(all, ct));
        });

        // GET /api/genres/{id}/tracks?page&pageSize: paged { items, page, pageSize, total } of TrackDto.
        app.MapGet("/api/genres/{id:guid}/tracks", async (Guid id, HttpRequest request, CatalogQueries q, CancellationToken ct) =>
        {
            if (!AdminHttp.TryReadPaging(request, out var page, out var size)) return AdminHttp.BadRequest(AdminHttp.BadPagingMessage);
            return await q.GetGenreTracksAsync(id, page, size, ct) is { } dto ? Results.Ok(dto) : Results.NotFound();
        });

        // POST /api/tracks/{id}/plays: verified users only (401), visible tracks only (404), 204 always
        // otherwise, whether or not this call was counted.
        app.MapPost("/api/tracks/{id:guid}/plays", async (Guid id, CurrentUser user, CatalogQueries q, PlayCounter plays, CancellationToken ct) =>
        {
            if (!await q.IsTrackVisibleAsync(id, ct)) return Results.NotFound();
            await plays.RecordAsync(user.User!.Id, id, ct);
            return Results.NoContent();
        }).RequireVerifiedUser();

        return app;
    }
}
