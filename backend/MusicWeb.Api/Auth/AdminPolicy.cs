using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

/// <summary>
/// The "Admin" policy (spec 4). The app has no ASP.NET authentication scheme (sessions are resolved by
/// <see cref="CurrentUserMiddleware"/>), so <c>RequireAuthorization()</c> cannot be used; this endpoint
/// filter reads <see cref="CurrentUser"/> instead: anonymous 401, signed in but not an admin 403.
/// </summary>
public static class AdminPolicy
{
    public const string Name = "Admin";

    public static TBuilder RequireAdmin<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var current = ctx.HttpContext.RequestServices.GetRequiredService<CurrentUser>();
            if (!current.IsAuthenticated) return Results.Unauthorized();
            if (current.User!.Role != UserRole.Admin) return Results.StatusCode(StatusCodes.Status403Forbidden);
            return await next(ctx);
        });
}
