using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using MusicWeb.Api.Email;

namespace MusicWeb.Api.Auth;

public enum RegisterOutcome { Accepted, InvalidEmail, InvalidPassword, InvalidDisplayName }

public enum ResetOutcome { Done, InvalidPassword, InvalidToken }

/// <summary>
/// Email and password accounts (spec 5.1, 5.3). Responses never reveal whether an email is registered:
/// registration and forgot-password always succeed outwardly, and login fails with one generic result.
/// </summary>
public sealed class PasswordAuthService(
    AppDbContext db,
    PasswordHashing hasher,
    IEmailSender email,
    TimeProvider clock,
    IOptions<AuthOptions> options,
    SessionService sessions,
    ILogger<PasswordAuthService> logger)
{
    public static readonly TimeSpan VerificationLifetime = TimeSpan.FromHours(24);
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromMinutes(60);
    public const int MaxEmailLength = 320;
    public const int MaxDisplayNameLength = 100;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private string BaseUrl => options.Value.PublicBaseUrl.TrimEnd('/');

    /// <summary>Trim + lowercase. Used on every write and every lookup of a password account's email.</summary>
    public static string NormalizeEmail(string? value) => (value ?? "").Trim().ToLowerInvariant();

    public static bool IsValidEmail(string normalized) =>
        normalized.Length is > 0 and <= MaxEmailLength
        && MailAddress.TryCreate(normalized, out var addr)
        && addr.Address == normalized
        && string.IsNullOrEmpty(addr.DisplayName);

    private Task<User?> FindPasswordUser(string normalizedEmail) =>
        db.Users.SingleOrDefaultAsync(u => u.AuthProvider == AuthProvider.Password && u.Email == normalizedEmail);

    public async Task<RegisterOutcome> RegisterAsync(string? rawEmail, string? password, string? rawDisplayName)
    {
        var normalized = NormalizeEmail(rawEmail);
        var displayName = (rawDisplayName ?? "").Trim();
        if (!IsValidEmail(normalized)) return RegisterOutcome.InvalidEmail;
        if (!PasswordHashing.IsAcceptable(password)) return RegisterOutcome.InvalidPassword;
        if (displayName.Length is 0 or > MaxDisplayNameLength) return RegisterOutcome.InvalidDisplayName;

        var existing = await FindPasswordUser(normalized);
        if (existing is not null)
        {
            // Same cost as the new-account path, so timing does not reveal that the email is taken.
            hasher.SpendHashTime(password!);
            await NotifyExistingAsync(existing);
            return RegisterOutcome.Accepted;
        }

        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = normalized,
            ProviderSubject = normalized,
            DisplayName = displayName,
            AuthProvider = AuthProvider.Password,
            PasswordHash = hasher.Hash(password!),
            Role = UserRole.Listener,
            CreatedAt = Now,
        };
        db.Users.Add(user);
        var raw = AddToken(user.Id, AuthTokenPurpose.EmailVerification, VerificationLifetime);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Lost a race with a concurrent registration of the same email: same outward result.
            db.ChangeTracker.Clear();
            logger.LogInformation("Concurrent registration for an existing email ignored");
            return RegisterOutcome.Accepted;
        }

        await email.SendAsync(normalized, "Xác minh email MusicWeb",
            $"Chào {displayName},\n\nHãy xác minh email của bạn bằng liên kết sau (hiệu lực 24 giờ):\n{BaseUrl}/verify-email?token={raw}\n");
        return RegisterOutcome.Accepted;
    }

    /// <summary>
    /// Someone registered with an email that already has a password account. Unverified owners get a
    /// fresh verification link (the original password is kept); verified owners get a notice.
    /// The existing account is never modified with the new request's password or name.
    /// </summary>
    private async Task NotifyExistingAsync(User existing)
    {
        if (existing.EmailVerifiedAt is null)
        {
            await InvalidateTokensAsync(existing.Id, AuthTokenPurpose.EmailVerification);
            var raw = AddToken(existing.Id, AuthTokenPurpose.EmailVerification, VerificationLifetime);
            await db.SaveChangesAsync();
            await email.SendAsync(existing.Email, "Xác minh email MusicWeb",
                $"Hãy xác minh email của bạn bằng liên kết sau (hiệu lực 24 giờ):\n{BaseUrl}/verify-email?token={raw}\n");
        }
        else
        {
            await email.SendAsync(existing.Email, "Yêu cầu đăng ký MusicWeb",
                $"Có người vừa thử đăng ký MusicWeb bằng email này. Bạn đã có tài khoản, hãy đăng nhập. " +
                $"Nếu quên mật khẩu, hãy đặt lại tại {BaseUrl}/forgot-password\n");
        }
    }

    public async Task<bool> VerifyEmailAsync(string? token)
    {
        var userId = await ConsumeTokenAsync(token, AuthTokenPurpose.EmailVerification);
        if (userId is null) return false;
        var now = Now;
        await db.Users.Where(u => u.Id == userId && u.EmailVerifiedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailVerifiedAt, now));
        return true;
    }

    /// <summary>
    /// Returns the user only for a verified password account with a matching password. Every failure
    /// (unknown email, wrong password, unverified, invalid input) returns null after one bcrypt verify.
    /// </summary>
    public async Task<User?> LoginAsync(string normalizedEmail, string? password)
    {
        password ??= "";
        var user = IsValidEmail(normalizedEmail) && password.Length <= PasswordHashing.MaxLength
            ? await FindPasswordUser(normalizedEmail)
            : null;
        var ok = hasher.Verify(password.Length <= PasswordHashing.MaxLength ? password : "", user?.PasswordHash);
        return ok && user is { EmailVerifiedAt: not null } ? user : null;
    }

    public async Task ForgotPasswordAsync(string? rawEmail)
    {
        var normalized = NormalizeEmail(rawEmail);
        if (!IsValidEmail(normalized)) return;
        var user = await FindPasswordUser(normalized);
        if (user is null) return;

        await InvalidateTokensAsync(user.Id, AuthTokenPurpose.PasswordReset);
        var raw = AddToken(user.Id, AuthTokenPurpose.PasswordReset, ResetLifetime);
        await db.SaveChangesAsync();
        await email.SendAsync(user.Email, "Đặt lại mật khẩu MusicWeb",
            $"Đặt lại mật khẩu bằng liên kết sau (hiệu lực 60 phút, dùng một lần):\n{BaseUrl}/reset-password?token={raw}\n" +
            "Nếu bạn không yêu cầu, hãy bỏ qua email này.\n");
    }

    public async Task<ResetOutcome> ResetPasswordAsync(string? token, string? newPassword)
    {
        // Validate the password first so a rejected password does not burn the token.
        if (!PasswordHashing.IsAcceptable(newPassword)) return ResetOutcome.InvalidPassword;
        var userId = await ConsumeTokenAsync(token, AuthTokenPurpose.PasswordReset);
        if (userId is null) return ResetOutcome.InvalidToken;

        var hash = hasher.Hash(newPassword!);
        var now = Now;
        // Completing a reset proves control of the mailbox, so it also verifies the email.
        await db.Users.Where(u => u.Id == userId && u.AuthProvider == AuthProvider.Password)
            .ExecuteUpdateAsync(u => u
                .SetProperty(x => x.PasswordHash, hash)
                .SetProperty(x => x.EmailVerifiedAt, x => x.EmailVerifiedAt ?? now));
        await sessions.RevokeAllForUserAsync(userId.Value);
        return ResetOutcome.Done;
    }

    private string AddToken(Guid userId, AuthTokenPurpose purpose, TimeSpan lifetime)
    {
        var raw = SecureTokens.NewToken();
        var now = Now;
        db.AuthTokens.Add(new AuthToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Purpose = purpose,
            TokenHash = SecureTokens.Hash(raw),
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        });
        return raw;
    }

    private Task InvalidateTokensAsync(Guid userId, AuthTokenPurpose purpose)
    {
        var now = Now;
        return db.AuthTokens.Where(t => t.UserId == userId && t.Purpose == purpose && t.UsedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now));
    }

    /// <summary>
    /// Atomically marks a live token as used and returns its user. The conditional UPDATE guarantees
    /// single use even when two requests race with the same token.
    /// </summary>
    private async Task<Guid?> ConsumeTokenAsync(string? token, AuthTokenPurpose purpose)
    {
        if (!SecureTokens.LooksValid(token)) return null;
        var hash = SecureTokens.Hash(token!);
        var now = Now;
        var row = await db.AuthTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash && t.Purpose == purpose)
            .Select(t => new { t.Id, t.UserId })
            .SingleOrDefaultAsync();
        if (row is null) return null;
        var claimed = await db.AuthTokens
            .Where(t => t.Id == row.Id && t.UsedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now));
        return claimed == 1 ? row.UserId : null;
    }
}
