using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

public sealed record SessionValidation(Session Session, User User);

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

    /// <summary>
    /// Returns the live (unrevoked, unexpired) session for a raw token. Read only: sliding renewal is
    /// a separate step (<see cref="RenewIfDueAsync"/>) so a request can be rejected without extending it.
    /// </summary>
    public async Task<SessionValidation?> FindAsync(string? token)
    {
        if (!SecureTokens.LooksValid(token)) return null;
        var hash = SecureTokens.Hash(token!);
        var now = Now;
        var session = await db.Sessions.AsNoTracking().Include(s => s.User)
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.RevokedAt == null && s.ExpiresAt > now);
        return session?.User is null ? null : new SessionValidation(session, session.User);
    }

    /// <summary>
    /// Pushes the sliding expiry to now + <see cref="Lifetime"/> when the last renewal is more than
    /// <see cref="RenewInterval"/> old. Returns the new expiry, or null when nothing was renewed. The
    /// update is conditional, so a session revoked or expired meanwhile is never revived.
    /// </summary>
    public async Task<DateTime?> RenewIfDueAsync(Session session)
    {
        var now = Now;
        if (session.ExpiresAt - now >= Lifetime - RenewInterval) return null;
        var expires = now + Lifetime;
        var updated = await db.Sessions
            .Where(s => s.Id == session.Id && s.RevokedAt == null && s.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.ExpiresAt, expires));
        return updated == 1 ? expires : null;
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
