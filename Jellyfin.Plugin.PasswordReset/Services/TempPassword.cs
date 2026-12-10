using System.Security.Cryptography;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Checks temporary passwords sent by version 0.1.0.x, which kept a salted PBKDF2 hash.</summary>
public static class TempPassword
{
    private const int Iterations = 100_000;

    public static bool Verify(string password, string? hash, string? salt)
    {
        if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        try
        {
            return CryptographicOperations.FixedTimeEquals(Derive(password, Convert.FromBase64String(salt)), Convert.FromBase64String(hash));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
}
