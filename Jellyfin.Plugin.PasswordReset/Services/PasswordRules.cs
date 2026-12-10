using Jellyfin.Plugin.PasswordReset.Configuration;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>The administrator's password rules.</summary>
public static class PasswordRules
{
    // The most used passwords that still pass simple length and character rules.
    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "password1", "password12", "password123", "password1!", "passw0rd", "p@ssw0rd", "p@ssword", "pa$$word",
        "12345678", "123456789", "1234567890", "12341234", "11111111", "00000000", "87654321", "qwerty123", "qwertyuiop",
        "qwerty12", "qwerty1!", "1q2w3e4r", "1q2w3e4r5t", "1qaz2wsx", "zaq12wsx", "abc12345", "abcd1234", "abcdefg1",
        "iloveyou", "iloveyou1", "letmein", "letmein1", "letmein!", "welcome", "welcome1", "welcome123", "welcome1!",
        "sunshine", "sunshine1", "princess", "princess1", "football", "football1", "baseball", "baseball1", "dragon123",
        "monkey123", "superman", "superman1", "trustno1", "starwars", "starwars1", "whatever", "whatever1", "changeme",
        "changeme1", "admin123", "admin1234", "administrator", "jellyfin", "jellyfin1", "jellyfin123", "jellyfin1!",
        "netflix1", "plex1234", "movies123", "summer2024", "summer2025", "summer2026", "winter2024", "winter2025",
        "winter2026", "spring2025", "spring2026", "autumn2025", "autumn2026", "Password1!", "Qwerty123!", "Welcome1!"
    };

    /// <summary>What's wrong with the password, in words people can act on. Empty when it's fine.</summary>
    public static List<string> Check(PluginConfiguration c, string? username, string password)
    {
        var problems = new List<string>();
        password ??= string.Empty;
        var min = Math.Clamp(c.MinLength, 1, 128);
        if (password.Length < min)
        {
            problems.Add($"Use at least {min} characters.");
        }

        if (c.RequireUppercase && !password.Any(char.IsUpper))
        {
            problems.Add("Add a capital letter.");
        }

        if (c.RequireLowercase && !password.Any(char.IsLower))
        {
            problems.Add("Add a lowercase letter.");
        }

        if (c.RequireNumber && !password.Any(char.IsDigit))
        {
            problems.Add("Add a number.");
        }

        if (c.RequireSymbol && password.All(char.IsLetterOrDigit))
        {
            problems.Add("Add a symbol, such as ! or #.");
        }

        if (c.DisallowUsername && !string.IsNullOrWhiteSpace(username) && username.Trim().Length >= 3
            && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Don't include your username.");
        }

        if (c.BlockCommonPasswords && Common.Contains(password))
        {
            problems.Add("That password is too common. Pick something harder to guess.");
        }

        return problems;
    }

    /// <summary>The rules, for the page that asks for a new password.</summary>
    public static object Describe(PluginConfiguration c) => new
    {
        minLength = Math.Clamp(c.MinLength, 1, 128),
        requireUppercase = c.RequireUppercase,
        requireLowercase = c.RequireLowercase,
        requireNumber = c.RequireNumber,
        requireSymbol = c.RequireSymbol,
        disallowUsername = c.DisallowUsername,
        blockCommon = c.BlockCommonPasswords
    };
}
