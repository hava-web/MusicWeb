namespace MusicWeb.Api.Catalog;

public static class CatalogEndpoints
{
    public static IServiceCollection AddCatalog(this IServiceCollection services) =>
        services.AddScoped<CatalogQueries>();

    /// <summary>Public (anonymous) read endpoints. Responses are DTOs only.</summary>
    public static IEndpointRouteBuilder MapCatalog(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/home", async (CatalogQueries q, CancellationToken ct) =>
            Results.Ok(await q.GetHomeAsync(ct)));

        app.MapGet("/api/search", async (string? q, CatalogQueries queries, CancellationToken ct) =>
            Results.Ok(await queries.SearchAsync(q, ct)));

        app.MapGet("/api/artists/{id:guid}", async (Guid id, CatalogQueries q, CancellationToken ct) =>
            await q.GetArtistAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        app.MapGet("/api/albums/{id:guid}", async (Guid id, CatalogQueries q, CancellationToken ct) =>
            await q.GetAlbumAsync(id, ct) is { } dto ? Results.Ok(dto) : Results.NotFound());

        return app;
    }
}
