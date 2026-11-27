namespace MusicWeb.Api.Domain;

public enum AuthProvider { Password, Google }

public enum UserRole { Listener, Admin }

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public AuthProvider AuthProvider { get; set; }
    public string ProviderSubject { get; set; } = "";
    public string? PasswordHash { get; set; }
    public DateTime? EmailVerifiedAt { get; set; }
    public UserRole Role { get; set; }
    public DateTime CreatedAt { get; set; }
}
