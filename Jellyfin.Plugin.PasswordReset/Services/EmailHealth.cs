using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>
/// Remembers that a test email went through with the current mail settings. Changing any of them means it needs testing again.
/// Kept in its own file, so saving the settings page can't overwrite it.
/// </summary>
public static class EmailHealth
{
    private static string Fingerprint(PluginConfiguration c) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
            "\n", c.SmtpHost, c.SmtpPort, c.SmtpUseTls, c.SmtpUsername, c.SmtpPassword, c.SmtpFromAddress))));

    public static void MarkWorking(UserStore store, PluginConfiguration c)
    {
        try
        {
            File.WriteAllText(store.EmailTestFile, Fingerprint(c));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember a test only means the fallback link stays on.
        }
    }

    public static bool IsWorking(UserStore store, PluginConfiguration c)
    {
        try
        {
            return Mailer.IsConfigured(c) && File.Exists(store.EmailTestFile) && File.ReadAllText(store.EmailTestFile) == Fingerprint(c);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
