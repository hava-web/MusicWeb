using System.Security.Cryptography;
using BCryptNet = BCrypt.Net.BCrypt;
using HashType = BCrypt.Net.HashType;

namespace MusicWeb.Api.Auth;

/// <summary>
/// bcrypt (BCrypt.Net-Next), work factor 12. Uses the "enhanced" mode, which pre-hashes the password
/// with SHA-384 so passwords longer than bcrypt's 72-byte limit are not silently truncated.
/// Anything that writes users.password_hash (e.g. the admin seeder) must use this class.
/// </summary>
public sealed class PasswordHashing
{
    public const int WorkFactor = 12;
    public const int MinLength = 8;
    public const int MaxLength = 256;

    private const HashType PreHash = HashType.SHA384;

    // Hash of a random secret, used to spend the same time on unknown emails as on real ones.
    private readonly string _dummyHash = BCryptNet.EnhancedHashPassword(
        RandomNumberGenerator.GetHexString(32), PreHash, WorkFactor);

    public static bool IsAcceptable(string? password) =>
        password is not null && password.Length >= MinLength && password.Length <= MaxLength;

    public string Hash(string password) => BCryptNet.EnhancedHashPassword(password, PreHash, WorkFactor);

    /// <summary>
    /// Verifies <paramref name="password"/> against <paramref name="hash"/>. With a null or malformed
    /// hash it still runs one full bcrypt verification so the caller's timing does not change.
    /// </summary>
    public bool Verify(string password, string? hash)
    {
        if (hash is not null)
        {
            try
            {
                return BCryptNet.EnhancedVerify(password, hash, PreHash);
            }
            catch (BCrypt.Net.SaltParseException) { }
        }
        BCryptNet.EnhancedVerify(password, _dummyHash, PreHash);
        return false;
    }

    /// <summary>Spends one bcrypt hash's worth of time and discards the result.</summary>
    public void SpendHashTime(string password) => Hash(password);
}
