namespace MusicWeb.Api.Domain;

public enum AuthTokenPurpose { EmailVerification, PasswordReset }

/// <summary>
/// A single-use emailed token. Only the SHA-256 hash of the token is stored; the raw value exists
/// only in the link sent to the user.
/// </summary>
public class AuthToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public AuthTokenPurpose Purpose { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}
