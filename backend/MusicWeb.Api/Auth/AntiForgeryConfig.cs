using Microsoft.AspNetCore.Antiforgery;

namespace MusicWeb.Api.Auth;

/// <summary>Endpoint metadata: this unsafe-method endpoint may be called without an anti-forgery header.</summary>
public sealed class SkipAntiForgeryCheckAttribute : Attribute;

/// <summary>
/// Endpoint metadata: this endpoint does not act on the caller's session (account recovery, which is
/// authorised by an emailed token). It still needs the anti-forgery header, but a dead session cookie
/// does not turn it into a 401, so a browser left with a revoked cookie can still recover the account.
/// </summary>
public sealed class NotSessionBoundAttribute : Attribute;

/// <summary>
/// Anti-forgery (spec 5.4) via ASP.NET Core <see cref="IAntiforgery"/>, double-submit style: the
/// cookie half lives in <see cref="CookieName"/>, the request half is fetched from
/// <c>GET /api/auth/csrf</c> and sent back in the <see cref="HeaderName"/> header.
///
/// Default deny: every request whose method is not GET, HEAD, OPTIONS or TRACE must carry a valid
/// header, whatever its path (and so whatever its path casing). The only exemptions are endpoints
/// marked with <see cref="SkipAntiForgeryCheckAttribute"/>, resolved from the routed endpoint rather
/// than by string-matching the path.
///
/// Tokens are bound to the signed-in user (see <see cref="CurrentUserMiddleware"/>), so a client must
/// fetch a new token after login and after logout.
/// </summary>
public static class AntiForgeryConfig
{
    public const string HeaderName = "X-XSRF-TOKEN";
    public const string CookieName = "mw_xsrf";
    public const string RejectedMessage = "Yêu cầu không hợp lệ: thiếu hoặc sai mã chống giả mạo (X-XSRF-TOKEN).";

    public static IServiceCollection AddMusicWebAntiForgery(this IServiceCollection services)
    {
        services.AddAntiforgery(o =>
        {
            o.HeaderName = HeaderName;
            o.Cookie.Name = CookieName;
            o.Cookie.HttpOnly = true;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.Path = "/";
            o.Cookie.IsEssential = true;
        });
        // With Always, IAntiforgery throws on every plain-HTTP request, and the dev stack runs the API on
        // http://localhost:5080 behind the Vite proxy. Development only: the cookie is still Secure over HTTPS.
        services.AddOptions<AntiforgeryOptions>().Configure<IHostEnvironment>((o, env) =>
        {
            if (env.IsDevelopment()) o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });
        return services;
    }

    /// <summary>Methods that must not change state; everything else (including unknown verbs) is checked.</summary>
    public static bool IsSafeMethod(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);

    /// <summary>Must run after routing (to see exemption metadata) and after <see cref="CurrentUserMiddleware"/>.</summary>
    public static IApplicationBuilder UseAntiForgeryCheck(this IApplicationBuilder app) =>
        app.Use(async (http, next) =>
        {
            if (IsSafeMethod(http.Request.Method)
                || http.GetEndpoint()?.Metadata.GetMetadata<SkipAntiForgeryCheckAttribute>() is not null)
            {
                await next(http);
                return;
            }
            // A session cookie that no longer resolves (expired, revoked, garbage) means the user was
            // signed out: answer 401 like every other unauthenticated call, not a token error, so the
            // client shows the login prompt (spec 10), and clear the dead cookie so the browser goes
            // back to being a guest. Requests without the cookie, and endpoints not bound to the
            // session, are unaffected.
            if (SessionService.ReadCookie(http.Request) is not null
                && http.GetEndpoint()?.Metadata.GetMetadata<NotSessionBoundAttribute>() is null
                && !http.RequestServices.GetRequiredService<CurrentUser>().IsAuthenticated)
            {
                SessionService.ClearCookie(http.Response);
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            if (!await IsValidAsync(http))
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                await http.Response.WriteAsJsonAsync(new MessageResponse(RejectedMessage));
                return;
            }
            await next(http);
        });

    private static async Task<bool> IsValidAsync(HttpContext http)
    {
        // Insist on the header: without this, IAntiforgery would fall back to a form field.
        var header = http.Request.Headers[HeaderName];
        if (header.Count != 1 || string.IsNullOrEmpty(header[0])) return false;
        try
        {
            await http.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(http);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    public static RouteHandlerBuilder MapCsrfToken(this IEndpointRouteBuilder group) =>
        group.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
            Results.Ok(new { token = antiforgery.GetAndStoreTokens(http).RequestToken }));
}
