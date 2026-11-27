using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MusicWeb.Api.Auth;

public static class SecureTokens
{
    /// <summary>32 random bytes from the OS CSPRNG, base64url without padding (43 chars).</summary>
    public static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Lowercase hex SHA-256. Tokens are high-entropy, so a fast unsalted hash is sufficient.</summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Rejects values that cannot be one of our tokens before touching the database.</summary>
    public static bool LooksValid(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
