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

    /// <summary>Add an email box to each user's own page in the Dashboard (Dashboard → Users → a user → Profile).</summary>
    public bool ShowEmailOnUserPage { get; set; } = true;

    /// <summary>Use the email address from the Account Requests plugin's sign-up, when it's installed.</summary>
    public bool UseAccountRequestsEmail { get; set; } = true;

    /// <summary>
    /// Keep email addresses the same here and in Seerr: read a person's address from Seerr when none is held here, and write
    /// addresses changed here to Seerr.
    /// </summary>
    public bool SeerrSync { get; set; }

    /// <summary>
    /// Only read addresses from Seerr. This was the setting before <see cref="SeerrSync"/>, and still works for people who had
    /// it on, so an update never starts writing to Seerr by itself.
    /// </summary>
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

    /// <summary>Send through the Email Hub plugin, with its mail server and look. This plugin's own are used while Email Hub isn't ready.</summary>
    public bool UseEmailHub { get; set; }

    public string SmtpHost { get; set; } = string.Empty;

    public int SmtpPort { get; set; } = 587;

    public bool SmtpUseTls { get; set; } = true;

    public string SmtpUsername { get; set; } = string.Empty;

    public string SmtpPassword { get; set; } = string.Empty;

    public string SmtpFromAddress { get; set; } = string.Empty;

    public string SmtpFromName { get; set; } = "Jellyfin";

    public string ResetSubject { get; set; } = DefaultSubject;

    private string _resetBody = DefaultBody;

    public string ResetBody
    {
        get => _resetBody;
        set => _resetBody = string.IsNullOrWhiteSpace(value) || value.ReplaceLineEndings("\n").Trim() == OldBody ? DefaultBody : value;
    }

    /// <summary>Put emails in a layout: a coloured header with a logo, a card for the message and a footer.</summary>
    public bool EmailStyled { get; set; } = true;

    /// <summary>Use the colours and logo set in the Account Requests plugin, when it's installed, so emails from both match.</summary>
    public bool EmailUseAccountRequestsLook { get; set; } = true;

    /// <summary>Colour of buttons and links, and the {accentColor} placeholder.</summary>
    public string EmailAccentColor { get; set; } = "#00a4dc";

    /// <summary>Header background. Blank uses the accent colour.</summary>
    public string EmailHeaderColor { get; set; } = string.Empty;

    /// <summary>A PNG, JPEG or GIF for the header. Blank shows the server's name.</summary>
    public string EmailLogoUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets CSS added after the plugin's own styles on its pages and sign-in prompts.</summary>
    public string CustomCss { get; set; } = string.Empty;

    public const string DefaultSubject = "Reset your {serverName} password";

    public const string ConfirmEmailSubject = "Confirm your {serverName} email address";

    public const string ChangeNoticeSubject = "Your {serverName} email address is being changed";

    // The default before the emails had a layout. It upgrades to the new default when the settings load, so people who
    // never edited the message get the new one; edited messages are left alone.
    private const string OldBody =
        "<p>Hi {username},</p>\n" +
        "<p>Someone (hopefully you) asked to reset the password for your {serverName} account.</p>\n" +
        "<p><a href=\"{resetUrl}\" style=\"display:inline-block;padding:.7em 1.3em;background:#00a4dc;color:#fff;border-radius:6px;text-decoration:none;font-weight:600\">Choose a new password</a></p>\n" +
        "<p>The link works once and expires in {minutes} minutes. If the button doesn't work, copy this address into your browser:<br><a href=\"{resetUrl}\">{resetUrl}</a></p>\n" +
        "<p>If you didn't ask for this, ignore this email. Your current password keeps working.</p>";

    public const string DefaultBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">Reset your password</h1>\n" +
        "<p style=\"margin:0 0 22px;color:#555\">Someone (hopefully you) asked to reset the password for your <strong>{serverName}</strong> account.</p>\n" +
        "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 26px;background:#f4f7f5;border-radius:12px\"><tr><td style=\"padding:18px 22px;font-size:15px;color:#333\">\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Username</div>\n" +
        "<div style=\"font-size:19px;font-weight:700;margin:2px 0 14px\">{username}</div>\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Link</div>\n" +
        "<div style=\"margin-top:2px\">Works once and expires in {minutes} minutes</div>\n" +
        "</td></tr></table>\n" +
        "<p style=\"margin:0 0 26px\"><a href=\"{resetUrl}\" style=\"display:inline-block;background:{accentColor};color:#ffffff;text-decoration:none;font-weight:700;padding:14px 34px;border-radius:999px\">Choose a new password</a></p>\n" +
        "<p style=\"margin:0 0 14px;color:#777;font-size:14px\">Button not working? Copy this address into your browser:<br><a href=\"{resetUrl}\" style=\"color:{accentColor};word-break:break-all\">{resetUrl}</a></p>\n" +
        "<p style=\"margin:0;color:#777;font-size:14px\">If you didn't ask for this, ignore this email. Your current password keeps working.</p>";

    /// <summary>The "confirm your address" email. {newEmail} and {confirmUrl} are filled in along with the usual ones.</summary>
    public const string ConfirmEmailBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">Confirm your email address</h1>\n" +
        "<p style=\"margin:0 0 22px;color:#555\">Someone (hopefully you) asked to use the address below for your <strong>{serverName}</strong> account.</p>\n" +
        "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 26px;background:#f4f7f5;border-radius:12px\"><tr><td style=\"padding:18px 22px;font-size:15px;color:#333\">\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Username</div>\n" +
        "<div style=\"font-size:19px;font-weight:700;margin:2px 0 14px\">{username}</div>\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">New email address</div>\n" +
        "<div style=\"margin-top:2px;word-break:break-all\">{newEmail}</div>\n" +
        "</td></tr></table>\n" +
        "<p style=\"margin:0 0 26px\"><a href=\"{confirmUrl}\" style=\"display:inline-block;background:{accentColor};color:#ffffff;text-decoration:none;font-weight:700;padding:14px 34px;border-radius:999px\">Confirm this address</a></p>\n" +
        "<p style=\"margin:0 0 14px;color:#777;font-size:14px\">The link works once and expires in {minutes} minutes. Button not working? Copy this address into your browser:<br><a href=\"{confirmUrl}\" style=\"color:{accentColor};word-break:break-all\">{confirmUrl}</a></p>\n" +
        "<p style=\"margin:0;color:#777;font-size:14px\">If you didn't ask for this, ignore this email. Nothing changes on your account.</p>";

    /// <summary>Tells the address on file about a change, with a link that cancels it.</summary>
    public const string ChangeNoticeBody =
        "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">Your email address is being changed</h1>\n" +
        "<p style=\"margin:0 0 22px;color:#555\">Someone (hopefully you) asked to change the email address of your <strong>{serverName}</strong> account. It changes once the new address is confirmed.</p>\n" +
        "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:0 0 26px;background:#f4f7f5;border-radius:12px\"><tr><td style=\"padding:18px 22px;font-size:15px;color:#333\">\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">Username</div>\n" +
        "<div style=\"font-size:19px;font-weight:700;margin:2px 0 14px\">{username}</div>\n" +
        "<div style=\"color:#777;font-size:12px;letter-spacing:.06em;text-transform:uppercase\">New email address</div>\n" +
        "<div style=\"margin-top:2px;word-break:break-all\">{newEmail}</div>\n" +
        "</td></tr></table>\n" +
        "<p style=\"margin:0 0 18px;color:#333\"><strong>If this was you,</strong> there's nothing to do here.</p>\n" +
        "<p style=\"margin:0 0 18px;color:#333\"><strong>If it wasn't,</strong> cancel it, then change your password, because someone may be signed in to your account.</p>\n" +
        "<p style=\"margin:0 0 26px\"><a href=\"{cancelUrl}\" style=\"display:inline-block;background:{accentColor};color:#ffffff;text-decoration:none;font-weight:700;padding:14px 34px;border-radius:999px\">Cancel the change</a></p>\n" +
        "<p style=\"margin:0;color:#777;font-size:14px\">The link works for {days} days, even after the new address is confirmed: it puts this address back. Button not working? Copy this address into your browser:<br><a href=\"{cancelUrl}\" style=\"color:{accentColor};word-break:break-all\">{cancelUrl}</a></p>";
}
