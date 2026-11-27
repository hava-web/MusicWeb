using System.Text.Json.Serialization;
using Google.Apis.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

/// <summary>The claims MusicWeb uses from a validated Google ID token.</summary>
public sealed record GoogleIdentity(string Sub, string Email, bool EmailVerified, string? Name);

/// <summary>Thrown by <see cref="IGoogleTokenValidator"/> for any token that fails validation.</summary>
public sealed class InvalidGoogleTokenException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Bound from the "Google" configuration section. Values are never committed.</summary>
public sealed class GoogleOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>
    /// The redirect URI registered with Google. When unset it is {Auth:PublicBaseUrl}/api/auth/google/callback
    /// (the web app proxies /api to this server).
    /// </summary>
    public string? RedirectUri { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>Validates a Google ID token: signature against Google's JWKS, <c>iss</c>, <c>aud</c> and <c>exp</c>.</summary>
public interface IGoogleTokenValidator
{
    /// <exception cref="InvalidGoogleTokenException">The token is not a valid Google ID token for this client.</exception>
    Task<GoogleIdentity> ValidateAsync(string idToken);
}

/// <summary>Redeems an authorization code (with its PKCE verifier) at Google's token endpoint.</summary>
public interface IGoogleCodeExchanger
{
    /// <returns>The ID token, or null when Google refuses the code or cannot be reached.</returns>
    Task<string?> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken ct);
}

/// <summary>
/// Google.Apis.Auth's <see cref="GoogleJsonWebSignature"/> checks the RS256 signature against Google's
/// published keys, that <c>iss</c> is accounts.google.com (with or without https://), that <c>aud</c>
/// is our client ID, and <c>exp</c>/<c>iat</c>.
/// </summary>
public sealed class GoogleJwtTokenValidator(IOptions<GoogleOptions> options) : IGoogleTokenValidator
{
    public async Task<GoogleIdentity> ValidateAsync(string idToken)
    {
        var clientId = options.Value.ClientId;
        if (string.IsNullOrWhiteSpace(clientId)) throw new InvalidGoogleTokenException("Google:ClientId is not configured");
        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(idToken,
                new GoogleJsonWebSignature.ValidationSettings { Audience = [clientId] });
        }
        catch (InvalidJwtException e)
        {
            throw new InvalidGoogleTokenException("Google ID token failed validation", e);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // Google's signing keys could not be fetched (network failure or timeout).
            throw new InvalidGoogleTokenException("Could not fetch Google's signing keys", e);
        }
        return new GoogleIdentity(payload.Subject ?? "", payload.Email ?? "", payload.EmailVerified, payload.Name);
    }
}

public sealed class GoogleCodeExchanger(HttpClient http, IOptions<GoogleOptions> options, ILogger<GoogleCodeExchanger> logger)
    : IGoogleCodeExchanger
{
    public const string TokenEndpoint = "https://oauth2.googleapis.com/token";

    private sealed record TokenResponse([property: JsonPropertyName("id_token")] string? IdToken);

    public async Task<string?> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken ct)
    {
        var o = options.Value;
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = o.ClientId ?? "",
            ["client_secret"] = o.ClientSecret ?? "",
        });
        try
        {
            using var res = await http.PostAsync(TokenEndpoint, body, ct);
            if (!res.IsSuccessStatusCode)
            {
                logger.LogWarning("Google token endpoint refused the code: {Status}", (int)res.StatusCode);
                return null;
            }
            var token = await res.Content.ReadFromJsonAsync<TokenResponse>(ct);
            return string.IsNullOrEmpty(token?.IdToken) ? null : token.IdToken;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(e, "Google token exchange failed");
            return null;
        }
    }
}

public enum GoogleSignInStatus { SignedIn, Unverified, Invalid }

public sealed record GoogleSignInResult(GoogleSignInStatus Status, User? User = null);

/// <summary>
/// Google accounts (spec 5.2, 5.3): identified by (Google, sub), separate from any password account
/// with the same email. The email is refreshed on every sign-in. Nothing is read or written for an
/// identity whose email Google has not verified.
/// </summary>
public sealed class GoogleAuthService(AppDbContext db, TimeProvider clock, ILogger<GoogleAuthService> logger)
{
    public const int MaxSubjectLength = 255;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<GoogleSignInResult> SignInAsync(GoogleIdentity identity)
    {
        // Checked before any database access: an unverified identity never creates or updates an account.
        if (!identity.EmailVerified) return new(GoogleSignInStatus.Unverified);

        var sub = identity.Sub ?? "";
        var email = PasswordAuthService.NormalizeEmail(identity.Email);
        if (sub.Length is 0 or > MaxSubjectLength || email.Length is 0 or > PasswordAuthService.MaxEmailLength)
            return new(GoogleSignInStatus.Invalid);

        var user = await FindAsync(sub);
        if (user is null)
        {
            user = new User
            {
                Id = Guid.NewGuid(),
                Email = email,
                ProviderSubject = sub,
                DisplayName = DisplayNameFor(identity.Name, email),
                AuthProvider = AuthProvider.Google,
                PasswordHash = null,
                EmailVerifiedAt = Now,
                Role = UserRole.Listener,
                CreatedAt = Now,
            };
            db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync();
                return new(GoogleSignInStatus.SignedIn, user);
            }
            catch (DbUpdateException)
            {
                // A concurrent first sign-in with the same sub created the row: use that one.
                db.ChangeTracker.Clear();
                logger.LogInformation("Concurrent first Google sign-in resolved to the existing account");
                user = await FindAsync(sub);
                if (user is null) throw;
            }
        }

        user.Email = email;
        user.EmailVerifiedAt ??= Now;
        await db.SaveChangesAsync();
        return new(GoogleSignInStatus.SignedIn, user);
    }

    private Task<User?> FindAsync(string sub) =>
        db.Users.SingleOrDefaultAsync(u => u.AuthProvider == AuthProvider.Google && u.ProviderSubject == sub);

    private static string DisplayNameFor(string? name, string email)
    {
        var value = (name ?? "").Trim();
        if (value.Length == 0) value = email.Split('@')[0];
        if (value.Length == 0) value = "Google";
        if (value.Length > PasswordAuthService.MaxDisplayNameLength)
        {
            value = value[..PasswordAuthService.MaxDisplayNameLength];
            if (char.IsHighSurrogate(value[^1])) value = value[..^1];
        }
        return value;
    }
}
