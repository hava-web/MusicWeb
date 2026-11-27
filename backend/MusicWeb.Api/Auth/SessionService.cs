using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

public sealed record SessionValidation(Session Session, User User, bool Renewed);

/// <summary>
/// Server-side sessions. The raw token is only ever in the client's cookie; the database stores its
/// SHA-256 hash, so a database leak does not yield usable sessions.
/// </summary>
public sealed class SessionService(AppDbContext db, TimeProvider clock)
{
    public const string CookieName = "mw_session";
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    /// <summary>Sliding expiry is pushed forward at most this often, to avoid a write per request.</summary>
    public static readonly TimeSpan RenewInterval = TimeSpan.FromDays(1);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<(string Token, DateTime ExpiresAt)> CreateAsync(Guid userId)
    {
        var token = SecureTokens.NewToken();
        var now = Now;
        var session = new Session
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = SecureTokens.Hash(token),
            CreatedAt = now,
            ExpiresAt = now + Lifetime,
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();
        return (token, session.ExpiresAt);
    }

    /// <summary>Returns the live session for a raw token, renewing its sliding expiry when due.</summary>
    public async Task<SessionValidation?> ValidateAsync(string? token)
    {
        if (!SecureTokens.LooksValid(token)) return null;
        var hash = SecureTokens.Hash(token!);
        var now = Now;
        var session = await db.Sessions.Include(s => s.User)
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.RevokedAt == null && s.ExpiresAt > now);
        if (session?.User is null) return null;

        var renewed = false;
        if (session.ExpiresAt - now < Lifetime - RenewInterval)
        {
            session.ExpiresAt = now + Lifetime;
            await db.SaveChangesAsync();
            renewed = true;
        }
        return new SessionValidation(session, session.User, renewed);
    }

    public async Task RevokeAsync(string? token)
    {
        if (!SecureTokens.LooksValid(token)) return;
        var hash = SecureTokens.Hash(token!);
        var now = Now;
        await db.Sessions.Where(s => s.TokenHash == hash && s.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAt, now));
    }

    public async Task RevokeAllForUserAsync(Guid userId)
    {
        var now = Now;
        await db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAt, now));
    }

    private static CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expires,
        IsEssential = true,
    };

    public static void WriteCookie(HttpResponse response, string token, DateTime expiresAtUtc) =>
        response.Cookies.Append(CookieName, token, CookieOptions(new DateTimeOffset(expiresAtUtc, TimeSpan.Zero)));

    public static void ClearCookie(HttpResponse response) =>
        response.Cookies.Delete(CookieName, CookieOptions(DateTimeOffset.UnixEpoch));

    public static string? ReadCookie(HttpRequest request) =>
        request.Cookies.TryGetValue(CookieName, out var v) ? v : null;
}
