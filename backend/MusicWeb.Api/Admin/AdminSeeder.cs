using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Admin;

/// <summary>
/// Creates or promotes the single configured admin from <c>ADMIN_EMAIL</c> / <c>ADMIN_PASSWORD</c>.
/// Idempotent: an existing account is only ever raised to verified admin, never demoted. An existing
/// verified account keeps its password hash; an unverified account's hash IS replaced with the hash of
/// <c>ADMIN_PASSWORD</c> (and its pending verification links are revoked). The password is stored only
/// as a <see cref="PasswordHashing"/> hash.
/// Missing configuration: Development logs a warning and does nothing; any other environment throws
/// so a deployment cannot silently run without an admin.
/// </summary>
public static class AdminSeeder
{
    public const string EmailKey = "ADMIN_EMAIL";
    public const string PasswordKey = "ADMIN_PASSWORD";

    public static async Task EnsureAdminAsync(
        AppDbContext db, IConfiguration config, PasswordHashing hasher, TimeProvider clock, ILogger logger, bool isDevelopment)
    {
        var email = PasswordAuthService.NormalizeEmail(config[EmailKey]);
        var password = config[PasswordKey];

        var missing = new List<string>();
        if (email.Length == 0) missing.Add(EmailKey);
        if (string.IsNullOrEmpty(password)) missing.Add(PasswordKey);
        if (missing.Count > 0)
        {
            var message = $"Admin account not seeded: {string.Join(" and ", missing)} not set.";
            if (!isDevelopment) throw new InvalidOperationException(message + " Set both outside Development.");
            logger.LogWarning("{Message}", message);
            return;
        }
        if (!PasswordAuthService.IsValidEmail(email))
            throw new InvalidOperationException($"{EmailKey} is not a valid email address.");
        if (!PasswordHashing.IsAcceptable(password))
            throw new InvalidOperationException(
                $"{PasswordKey} must be {PasswordHashing.MinLength} to {PasswordHashing.MaxLength} characters.");

        var now = clock.GetUtcNow().UtcDateTime;
        var user = await db.Users.SingleOrDefaultAsync(u => u.AuthProvider == AuthProvider.Password && u.Email == email);
        if (user is null)
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = email,
                ProviderSubject = email,
                DisplayName = "Admin",
                AuthProvider = AuthProvider.Password,
                PasswordHash = hasher.Hash(password!),
                EmailVerifiedAt = now,
                Role = UserRole.Admin,
                CreatedAt = now,
            });
            logger.LogInformation("Admin account created.");
        }
        else
        {
            if (user.EmailVerifiedAt is null)
            {
                // Someone registered this address but never proved they own it: the operator's
                // password replaces theirs and any pending verification link (which carries the
                // registrant's password hash) is revoked.
                user.PasswordHash = hasher.Hash(password!);
                user.EmailVerifiedAt = now;
                await db.AuthTokens
                    .Where(t => t.UserId == user.Id && t.Purpose == AuthTokenPurpose.EmailVerification && t.UsedAt == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.UsedAt, now));
            }
            user.Role = UserRole.Admin;
        }
        await db.SaveChangesAsync();
    }
}
