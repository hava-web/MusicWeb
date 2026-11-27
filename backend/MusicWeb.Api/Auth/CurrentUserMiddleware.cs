using System.Security.Claims;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

/// <summary>The signed-in user for this request, resolved once from the session cookie.</summary>
public sealed class CurrentUser
{
    public User? User { get; private set; }
    public bool IsAuthenticated => User is not null;

    internal Session? Session { get; private set; }

    internal void Set(SessionValidation found)
    {
        User = found.User;
        Session = found.Session;
    }
}

/// <summary>
/// Resolves the <c>mw_session</c> cookie into <see cref="CurrentUser"/> and <c>HttpContext.User</c>
/// (the latter binds anti-forgery tokens to the user). Sliding renewal is deferred to the moment the
/// response starts and only happens for responses below 400, so a request rejected anywhere later in
/// the pipeline (anti-forgery 400, 401, 403, ...) never extends the session.
/// </summary>
public sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public const string AuthenticationType = "mw_session";

    public async Task InvokeAsync(HttpContext http, SessionService sessions, CurrentUser current)
    {
        var token = SessionService.ReadCookie(http.Request);
        var found = await sessions.FindAsync(token);
        if (found is not null)
        {
            current.Set(found);
            http.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, found.User.Id.ToString())], AuthenticationType));
            http.Response.OnStarting(() => RenewAsync(http, sessions, found.Session, token!));
        }
        await next(http);
    }

    private static async Task RenewAsync(HttpContext http, SessionService sessions, Session session, string token)
    {
        if (http.Response.StatusCode >= StatusCodes.Status400BadRequest) return;
        // The endpoint already replaced or cleared the cookie (login, logout): leave it alone.
        if (http.Response.Headers.SetCookie.Any(h => h?.StartsWith(SessionService.CookieName + "=", StringComparison.Ordinal) == true))
            return;
        var expires = await sessions.RenewIfDueAsync(session);
        if (expires is not null) SessionService.WriteCookie(http.Response, token, expires.Value);
    }
}
