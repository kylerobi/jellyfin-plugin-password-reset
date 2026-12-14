using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.PasswordReset.Configuration;

public class PluginConfiguration : BasePluginConfiguration
{
    // ---- Reset ----

    /// <summary>Send the "Forgot password" button on the sign-in page to this plugin's reset page.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Let administrator accounts reset their password by email too.</summary>
    public bool AllowAdmins { get; set; }

    /// <summary>
    /// When administrators can't reset by email, write their reset link to a private file in the plugin's data folder instead
    /// (the log only says that one was written), so someone with access to the server can still get back in. Off by default:
    /// anyone can ask for a reset link, so this is only for servers where that file is better protected than the admin password.
    /// </summary>
    public bool AdminResetToLog { get; set; }

    /// <summary>Set once version 1.0.1 has switched AdminResetToLog off on an existing install.</summary>
    public bool AdminResetLogMigrated { get; set; }

    /// <summary>Minutes a reset link works for.</summary>
    public int LinkMinutes { get; set; } = 30;

    /// <summary>Reset requests per hour from one IP address (0 = no limit).</summary>
    public int MaxRequestsPerHour { get; set; } = 5;

    /// <summary>Minutes before another reset link can be sent to the same account.</summary>
    public int ResendMinutes { get; set; } = 2;

    /// <summary>Sign the person out everywhere else once they choose their new password.</summary>
    public bool SignOutOtherDevices { get; set; } = true;

    /// <summary>The address people open Jellyfin on, used for the reset link. Blank = the address the request came in on.</summary>
    public string PublicUrl { get; set; } = string.Empty;

    // ---- Email addresses ----

    /// <summary>After sign-in, ask people the plugin has no email address for to add one.</summary>
    public bool RequireEmailAtLogin { get; set; } = true;

    /// <summary>Use the email address from the Account Requests plugin's sign-up, when it's installed.</summary>
    public bool UseAccountRequestsEmail { get; set; } = true;

    /// <summary>Use the email address on the person's Seerr account.</summary>
    public bool UseSeerrEmail { get; set; }

    public string SeerrUrl { get; set; } = string.Empty;

    public string SeerrApiKey { get; set; } = string.Empty;

    // ---- Password rules ----

    public int MinLength { get; set; } = 8;

    public bool RequireUppercase { get; set; } = true;

    public bool RequireLowercase { get; set; } = true;

    public bool RequireNumber { get; set; } = true;

    public bool RequireSymbol { get; set; }

    public bool DisallowUsername { get; set; } = true;

    public bool BlockCommonPasswords { get; set; } = true;

    /// <summary>Check the rules on every password change in Jellyfin too (profile page and the Dashboard).</summary>
    public bool EnforceEverywhere { get; set; } = true;

    // ---- SMTP ----

    public string SmtpHost { get; set; } = string.Empty;

    public int SmtpPort { get; set; } = 587;

    public bool SmtpUseTls { get; set; } = true;

    public string SmtpUsername { get; set; } = string.Empty;

    public string SmtpPassword { get; set; } = string.Empty;

    public string SmtpFromAddress { get; set; } = string.Empty;

    public string SmtpFromName { get; set; } = "Jellyfin";

    public string ResetSubject { get; set; } = DefaultSubject;

    public string ResetBody { get; set; } = DefaultBody;

    /// <summary>Gets or sets CSS added after the plugin's own styles on its pages and sign-in prompts.</summary>
    public string CustomCss { get; set; } = string.Empty;

    public const string DefaultSubject = "Reset your {serverName} password";

    public const string DefaultBody =
        "<p>Hi {username},</p>\n" +
        "<p>Someone (hopefully you) asked to reset the password for your {serverName} account.</p>\n" +
        "<p><a href=\"{resetUrl}\" style=\"display:inline-block;padding:.7em 1.3em;background:#00a4dc;color:#fff;border-radius:6px;text-decoration:none;font-weight:600\">Choose a new password</a></p>\n" +
        "<p>The link works once and expires in {minutes} minutes. If the button doesn't work, copy this address into your browser:<br><a href=\"{resetUrl}\">{resetUrl}</a></p>\n" +
        "<p>If you didn't ask for this, ignore this email. Your current password keeps working.</p>";
}
