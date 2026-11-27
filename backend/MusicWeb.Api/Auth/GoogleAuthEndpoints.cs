using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace MusicWeb.Api.Auth;

/// <summary>
/// Remembers which OAuth states have been redeemed, for the state's lifetime, so a captured
/// <c>mw_oauth</c> cookie and state cannot be replayed. In-process only (single instance).
/// </summary>
public sealed class ConsumedOAuthStates(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new();
    private DateTimeOffset _lastPurge = DateTimeOffset.MinValue;

    /// <summary>True the first time a state is seen; false on every later attempt.</summary>
    public bool TryConsume(string state)
    {
        var now = clock.GetUtcNow();
        if (now - _lastPurge > TimeSpan.FromMinutes(1))
        {
            _lastPurge = now;
            foreach (var (key, expires) in _used)
                if (expires <= now) _used.TryRemove(key, out _);
        }
        // Kept a little past the state lifetime so clock skew cannot reopen the window.
        return _used.TryAdd(SecureTokens.Hash(state), now + GoogleAuthEndpoints.StateLifetime * 2);
    }
}

/// <summary>
/// Google sign-in, OAuth 2.0 authorization code flow with PKCE (spec 5.2).
///
/// <c>start</c> creates a random state and PKCE verifier and keeps them in the short-lived
/// <c>mw_oauth</c> cookie (httpOnly, Secure, SameSite=Lax, 10 minutes, scoped to /api/auth/google),
/// sealed with ASP.NET Core Data Protection so it can be neither read nor forged by the client.
/// <c>callback</c> clears that cookie, requires the query state to match it (else 400, before Google
/// is contacted or a session exists), redeems the state once, exchanges the code with the verifier,
/// validates the ID token, and only then signs in. Both are GETs: they are not subject to the
/// anti-forgery header check, and the state check is what protects the callback from login CSRF.
/// </summary>
public static class GoogleAuthEndpoints
{
    public const string CookieName = "mw_oauth";
    public const string CookiePath = "/api/auth/google";
    public static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    public const string AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string SuccessRedirect = "/";
    public const string UnverifiedRedirect = "/login?error=google_unverified";
    public const string FailedRedirect = "/login?error=google_failed";
    public const string InvalidStateMessage = "Phiên đăng nhập Google không hợp lệ hoặc đã hết hạn. Vui lòng thử lại.";

    private const string ProtectorPurpose = "MusicWeb.Auth.GoogleOAuthState.v1";

    public static IServiceCollection AddGoogleAuth(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<GoogleOptions>(config.GetSection("Google"));
        services.AddDataProtection();
        services.AddSingleton<ConsumedOAuthStates>();
        services.AddSingleton<IGoogleTokenValidator, GoogleJwtTokenValidator>();
        services.AddHttpClient<IGoogleCodeExchanger, GoogleCodeExchanger>(c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddScoped<GoogleAuthService>();
        return services;
    }

    public static IEndpointRouteBuilder MapGoogleAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth/google");

        g.MapGet("/start", (HttpContext http, IOptions<GoogleOptions> google, IOptions<AuthOptions> auth,
            IDataProtectionProvider dp, TimeProvider clock, ILogger<GoogleSignInLog> logger) =>
        {
            var o = google.Value;
            if (!o.IsConfigured)
            {
                logger.LogError("Google sign-in requested but Google:ClientId / Google:ClientSecret are not configured");
                return Results.Redirect(FailedRedirect);
            }

            var state = SecureTokens.NewToken();
            var verifier = SecureTokens.NewToken(); // 43 chars of [A-Za-z0-9-_]: a valid RFC 7636 verifier.
            var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var issued = clock.GetUtcNow();
            var sealedValue = Protector(dp).Protect($"{state}|{verifier}|{issued.ToUnixTimeMilliseconds()}");
            http.Response.Cookies.Append(CookieName, sealedValue, CookieOptions(issued + StateLifetime));

            var url = QueryHelpers.AddQueryString(AuthorizationEndpoint, new Dictionary<string, string?>
            {
                ["client_id"] = o.ClientId,
                ["redirect_uri"] = RedirectUri(o, auth.Value),
                ["response_type"] = "code",
                ["scope"] = "openid email profile",
                ["state"] = state,
                ["code_challenge"] = challenge,
                ["code_challenge_method"] = "S256",
                ["prompt"] = "select_account",
            });
            return Results.Redirect(url);
        }); // Not rate limited: writes nothing server side, and limiting it would halve the callback budget.

        g.MapGet("/callback", async (HttpContext http, string? code, string? state, string? error,
            IOptions<GoogleOptions> google, IOptions<AuthOptions> auth, IDataProtectionProvider dp,
            TimeProvider clock, ConsumedOAuthStates consumed, IGoogleCodeExchanger exchanger,
            IGoogleTokenValidator validator, GoogleAuthService service, SessionService sessions,
            ILogger<GoogleSignInLog> logger) =>
        {
            // Single use on this browser: the cookie goes whatever the outcome.
            var cookie = http.Request.Cookies.TryGetValue(CookieName, out var c) ? c : null;
            http.Response.Cookies.Delete(CookieName, CookieOptions(DateTimeOffset.UnixEpoch));

            var verifier = ReadVerifier(Protector(dp), cookie, state, clock.GetUtcNow());
            if (verifier is null || !consumed.TryConsume(state!))
                return Results.BadRequest(new MessageResponse(InvalidStateMessage));

            if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
                return Results.Redirect(FailedRedirect);

            var idToken = await exchanger.ExchangeCodeAsync(code, verifier, RedirectUri(google.Value, auth.Value), http.RequestAborted);
            if (idToken is null) return Results.Redirect(FailedRedirect);

            GoogleIdentity identity;
            try
            {
                identity = await validator.ValidateAsync(idToken);
            }
            catch (Exception e) when (e is InvalidGoogleTokenException or HttpRequestException or TaskCanceledException)
            {
                // Includes Google being unreachable while validating (no 500 for a network failure).
                logger.LogWarning(e, "Rejected Google ID token");
                return Results.Redirect(FailedRedirect);
            }

            var result = await service.SignInAsync(identity);
            switch (result.Status)
            {
                case GoogleSignInStatus.Unverified: return Results.Redirect(UnverifiedRedirect);
                case GoogleSignInStatus.Invalid: return Results.Redirect(FailedRedirect);
            }

            // One session per browser (spec 5.4): replace any session this browser already holds.
            await sessions.RevokeAsync(SessionService.ReadCookie(http.Request));
            var (token, expires) = await sessions.CreateAsync(result.User!.Id);
            SessionService.WriteCookie(http.Response, token, expires);
            return Results.Redirect(SuccessRedirect);
        }).RequireRateLimiting(AuthEndpoints.AuthIpPolicy);

        return app;
    }

    /// <summary>Returns the PKCE verifier when the cookie is genuine, unexpired and matches the query state.</summary>
    private static string? ReadVerifier(IDataProtector protector, string? cookie, string? state, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(cookie) || !SecureTokens.LooksValid(state)) return null;
        string plain;
        try
        {
            plain = protector.Unprotect(cookie);
        }
        catch (CryptographicException)
        {
            return null;
        }
        var parts = plain.Split('|');
        if (parts.Length != 3 || !long.TryParse(parts[2], out var issuedMs)) return null;
        var issued = DateTimeOffset.FromUnixTimeMilliseconds(issuedMs);
        if (now < issued - TimeSpan.FromMinutes(1) || now > issued + StateLifetime) return null;
        var expected = Encoding.ASCII.GetBytes(parts[0]);
        var actual = Encoding.ASCII.GetBytes(state!);
        return CryptographicOperations.FixedTimeEquals(expected, actual) ? parts[1] : null;
    }

    private static IDataProtector Protector(IDataProtectionProvider dp) => dp.CreateProtector(ProtectorPurpose);

    private static string RedirectUri(GoogleOptions google, AuthOptions auth) =>
        string.IsNullOrWhiteSpace(google.RedirectUri)
            ? auth.PublicBaseUrl.TrimEnd('/') + CookiePath + "/callback"
            : google.RedirectUri;

    private static CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        // Lax, not Strict: the callback is a top-level navigation coming back from accounts.google.com.
        SameSite = SameSiteMode.Lax,
        Path = CookiePath,
        Expires = expires,
        IsEssential = true,
    };
}

/// <summary>Logger category for the Google endpoints.</summary>
public sealed class GoogleSignInLog;
