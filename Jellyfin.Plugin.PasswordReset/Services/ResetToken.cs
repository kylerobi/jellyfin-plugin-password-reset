using System.Security.Cryptography;
using System.Text;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Reset link tokens: 32 random bytes, URL-safe. Only their SHA-256 is stored.</summary>
public static class ResetToken
{
    public static string Generate() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool LooksValid(string? token) =>
        token is { Length: >= 40 and <= 64 } && token.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool SameHash(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
}
