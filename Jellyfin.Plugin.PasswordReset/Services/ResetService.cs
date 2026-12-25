using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Emails password reset links and sets the new password when one is used.</summary>
public class ResetService
{
    /// <summary>Jellyfin's own username and password check. Accounts that use another (LDAP, SSO) can't be reset here.</summary>
    public const string DefaultAuthProvider = "Jellyfin.Server.Implementations.Users.DefaultAuthenticationProvider";

    private readonly IUserManager _users;
    private readonly ISessionManager _sessions;
    private readonly IServerApplicationHost _host;
    private readonly IServerConfigurationManager _serverConfig;
    private readonly UserStore _store;
    private readonly EmailLookup _emails;
    private readonly Mailer _mailer;
    private readonly ILogger<ResetService> _logger;

    public ResetService(
        IUserManager users,
        ISessionManager sessions,
        IServerApplicationHost host,
        IServerConfigurationManager serverConfig,
        UserStore store,
        EmailLookup emails,
        Mailer mailer,
        ILogger<ResetService> logger)
    {
        _users = users;
        _sessions = sessions;
        _host = host;
        _serverConfig = serverConfig;
        _store = store;
        _emails = emails;
        _mailer = mailer;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    public string ServerName => string.IsNullOrWhiteSpace(_host.FriendlyName) ? "Jellyfin" : _host.FriendlyName;

    /// <summary>Jellyfin's base URL setting, e.g. "" or "/jellyfin".</summary>
    public string BaseUrl
    {
        get
        {
            var b = (((NetworkConfiguration)_serverConfig.GetConfiguration("network")).BaseUrl ?? string.Empty).Trim().TrimEnd('/');
            return b.Length == 0 || b.StartsWith('/') ? b : "/" + b;
        }
    }

    /// <summary>
    /// A "Forgot password" request from the sign-in page. Finds the account by username or email and emails it a reset
    /// link. Says nothing about whether the account exists; problems are only logged.
    /// </summary>
    public async Task RequestAsync(string identifier, string fallbackBase, CancellationToken ct)
    {
        var c = Config;
        identifier = (identifier ?? string.Empty).Trim();
        if (identifier.Length == 0 || identifier.Length > 254)
        {
            return;
        }

        var matches = new List<User>();
        var byName = _users.GetUserByName(identifier);
        if (byName is not null)
        {
            matches.Add(byName);
        }
        else if (EmailLookup.LooksLikeEmail(identifier))
        {
            var all = await _emails.AllAsync(c, false, ct).ConfigureAwait(false);
            foreach (var (id, found) in all)
            {
                if (string.Equals(found.Email, identifier, StringComparison.OrdinalIgnoreCase) && _users.GetUserById(id) is User u)
                {
                    matches.Add(u);
                }
            }
        }

        if (matches.Count == 0)
        {
            _logger.LogInformation("Password reset asked for an unknown account");
            return;
        }

        foreach (var user in matches.Take(5))
        {
            try
            {
                await SendAsync(c, user, fallbackBase, true, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning("No reset link sent to {User}: {Reason}", user.Username, ex.Message);
            }
        }
    }

    /// <summary>The Dashboard's "Send reset email" button. Throws with the reason when it can't.</summary>
    public async Task<string> AdminSendAsync(Guid userId, string fallbackBase, CancellationToken ct)
    {
        var user = _users.GetUserById(userId) ?? throw new KeyNotFoundException("User not found.");
        return await SendAsync(Config, user, fallbackBase, false, ct).ConfigureAwait(false);
    }

    /// <summary>Why this account can't use email reset, or null if it can.</summary>
    public string? Ineligible(PluginConfiguration c, User user)
    {
        var policy = _users.GetUserDto(user, null).Policy;
        if (policy?.IsDisabled == true)
        {
            return "the account is disabled";
        }

        if (policy?.IsAdministrator == true && !c.AllowAdmins && !c.AdminResetToLog)
        {
            return "administrators can't reset by email (see the plugin's settings)";
        }

        if (!string.Equals(user.AuthenticationProviderId, DefaultAuthProvider, StringComparison.Ordinal))
        {
            return "the account signs in through another provider, such as LDAP or SSO";
        }

        return null;
    }

    /// <summary>True when this account's reset link goes to the server log instead of email (administrators, by default).</summary>
    public bool UsesLog(PluginConfiguration c, User user) =>
        !c.AllowAdmins && c.AdminResetToLog && _users.GetUserDto(user, null).Policy?.IsAdministrator == true;

    private async Task<string> SendAsync(PluginConfiguration c, User user, string fallbackBase, bool fromSignIn, CancellationToken ct)
    {
        var why = Ineligible(c, user);
        if (why is not null)
        {
            throw new InvalidOperationException(char.ToUpperInvariant(why[0]) + why[1..] + ".");
        }

        var toLog = UsesLog(c, user);
        if (!toLog && !Mailer.IsConfigured(c))
        {
            throw new InvalidOperationException("Email isn't set up in the plugin's settings.");
        }

        var record = _store.Get(user.Id);
        var wait = Math.Max(0, c.ResendMinutes);
        if (fromSignIn && record?.TokenSentUtc is DateTime sent && DateTime.UtcNow - sent < TimeSpan.FromMinutes(wait))
        {
            throw new InvalidOperationException($"a reset link was sent less than {wait} minutes ago");
        }

        if (toLog)
        {
            var logMinutes = LinkMinutes(c);
            var logToken = ResetToken.Generate();
            _store.Update(user.Id, r =>
            {
                r.TokenHash = ResetToken.Hash(logToken);
                r.TokenSentUtc = DateTime.UtcNow;
                r.TokenExpiresUtc = DateTime.UtcNow.AddMinutes(logMinutes);
            });

            // The link itself never goes in the log, because log readers (and anything allowed to read logs) could use it.
            // It goes in an owner-only file instead; the log only says where.
            try
            {
                WriteAdminLink(user.Username, PublicBase(c, fallbackBase) + "/PasswordReset/Reset#" + logToken, logMinutes);
            }
            catch (InvalidOperationException)
            {
                _store.Update(user.Id, r => r.TokenHash = null);
                throw;
            }

            _logger.LogWarning(
                "PASSWORD RESET requested for administrator {User}. The link was written to {File} (readable only by the server's user) and works once for {Minutes} minutes. If you didn't ask for this, ignore it; the current password keeps working.",
                user.Username,
                _store.AdminLinkFile,
                logMinutes);
            return "the server log";
        }

        var found = await _emails.FindAsync(c, user.Id, ct).ConfigureAwait(false);
        if (found.Email is null)
        {
            throw new InvalidOperationException(found.Source == EmailSource.Seerr
                ? "Seerr couldn't be reached to look up the email address."
                : "There's no email address for this account.");
        }

        var minutes = LinkMinutes(c);
        var token = ResetToken.Generate();
        var expires = DateTime.UtcNow.AddMinutes(minutes);
        _store.Update(user.Id, r =>
        {
            r.TokenHash = ResetToken.Hash(token);
            r.TokenSentUtc = DateTime.UtcNow;
            r.TokenExpiresUtc = expires;
        });

        // The token goes after # so it isn't sent to the server when the page loads, and can't end up in logs or proxies.
        var resetUrl = PublicBase(c, fallbackBase) + "/PasswordReset/Reset#" + token;
        var values = new Dictionary<string, string>
        {
            ["username"] = user.Username,
            ["resetUrl"] = resetUrl,
            ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["serverName"] = ServerName,
            ["loginUrl"] = PublicBase(c, fallbackBase) + "/web/#/login",
            ["accentColor"] = _mailer.Accent(c)
        };

        try
        {
            await _mailer.SendAsync(c, found.Email, Mailer.Fill(c.ResetSubject, values, false), Mailer.Fill(c.ResetBody, values, true), ServerName, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _store.Update(user.Id, r => r.TokenHash = null);
            _logger.LogError(ex, "Could not email a reset link to {User}", user.Username);
            throw new InvalidOperationException("The email couldn't be sent: " + ex.Message);
        }

        _logger.LogInformation("Emailed a password reset link to {User} (address from {Source})", user.Username, found.Source);
        return Mask(found.Email);
    }

    private void WriteAdminLink(string username, string link, int minutes)
    {
        var path = _store.AdminLinkFile;
        try
        {
            File.Delete(path);
            using (File.Create(path))
            {
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.WriteAllText(
                path,
                $"Password reset link for administrator {username}, created {DateTime.UtcNow:u}.\nOpen it within {minutes} minutes. It works once; the current password keeps working until a new one is chosen.\n\n{link}\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The reset link couldn't be written to " + path + ": " + ex.Message);
        }
    }

    /// <summary>
    /// True when this plugin gives administrators a way back in (an email reset they're allowed, with email set up and a test email that went through, or the
    /// private file). When false, the reset page points people to Jellyfin's own Forgot password so an admin can't be stuck.
    /// </summary>
    public bool AdminsCanReset(PluginConfiguration c) => c.AdminResetToLog || (c.AllowAdmins && EmailHealth.IsWorking(_store, c));

    public static int LinkMinutes(PluginConfiguration c) => Math.Clamp(c.LinkMinutes, 5, 24 * 60);

    /// <summary>The account a reset link belongs to, if the link is still good.</summary>
    public User? FindByToken(string? token)
    {
        if (!ResetToken.LooksValid(token))
        {
            return null;
        }

        var hash = ResetToken.Hash(token!);
        var record = _store.All().FirstOrDefault(r => r.TokenHash is not null && ResetToken.SameHash(r.TokenHash, hash));
        if (record?.TokenExpiresUtc is not DateTime expires || expires < DateTime.UtcNow)
        {
            return null;
        }

        var user = _users.GetUserById(record.UserId);
        return user is not null && Ineligible(Config, user) is null ? user : null;
    }

    /// <summary>
    /// Sets the new password from the reset link's page. Returns the problems, or an empty list when it was saved.
    /// The link stops working once it's used.
    /// </summary>
    public async Task<List<string>?> CompleteAsync(string? token, string? password, string? confirm)
    {
        var c = Config;
        var user = FindByToken(token);
        if (user is null)
        {
            return null;
        }

        password ??= string.Empty;
        var problems = PasswordRules.Check(c, user.Username, password);
        if (password != (confirm ?? string.Empty))
        {
            problems.Add("The two passwords don't match.");
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        await _users.ChangePassword(user.Id, password).ConfigureAwait(false);
        PasswordChanged(user.Id);
        if (c.SignOutOtherDevices)
        {
            await _sessions.RevokeUserTokens(user.Id, string.Empty).ConfigureAwait(false);
        }

        _logger.LogInformation("{User} set a new password from a reset link", user.Username);
        return problems;
    }

    /// <summary>Version 0.1.0.x only: the new password after a temporary-password sign-in. Returns the problems, or an empty list when it was saved.</summary>
    public async Task<List<string>> ChooseNewPasswordAsync(Guid userId, string? password, string? confirm, string? currentToken)
    {
        var c = Config;
        var user = _users.GetUserById(userId) ?? throw new KeyNotFoundException("User not found.");
        password ??= string.Empty;
        var problems = PasswordRules.Check(c, user.Username, password);
        if (password != (confirm ?? string.Empty))
        {
            problems.Add("The two passwords don't match.");
        }

        var record = _store.Get(userId);
        if (problems.Count == 0 && TempPassword.Verify(password, record?.TempHash, record?.TempSalt))
        {
            problems.Add("Choose a different password from the temporary one.");
        }

        if (problems.Count > 0)
        {
            return problems;
        }

        await _users.ChangePassword(userId, password).ConfigureAwait(false);
        PasswordChanged(userId);
        if (c.SignOutOtherDevices)
        {
            await _sessions.RevokeUserTokens(userId, currentToken ?? string.Empty).ConfigureAwait(false);
        }

        _logger.LogInformation("{User} chose a new password after a reset", user.Username);
        return problems;
    }

    /// <summary>The account's password was changed some other way, so nothing is waiting any more.</summary>
    public void PasswordChanged(Guid userId)
    {
        if (_store.Get(userId) is null)
        {
            return;
        }

        _store.Update(userId, r =>
        {
            r.MustChangePassword = false;
            r.TempHash = r.TempSalt = null;
            r.TempExpiresUtc = null;
            r.TokenHash = null;
            r.TokenExpiresUtc = null;
            r.PasswordChangedUtc = DateTime.UtcNow;
        });
    }

    /// <summary>Cancels a reset link that hasn't been used (and a 0.1.0.x forced password change).</summary>
    public void Cancel(Guid userId)
    {
        if (_store.Get(userId) is null)
        {
            return;
        }

        _store.Update(userId, r =>
        {
            r.MustChangePassword = false;
            r.TempHash = r.TempSalt = null;
            r.TempExpiresUtc = null;
            r.TokenHash = null;
            r.TokenExpiresUtc = null;
        });
    }

    /// <summary>Days the cancel link sent to the previous address works.</summary>
    public const int CancelDays = 7;

    public const string UsedMessage = "That address is already used by another account. Enter a different one.";

    /// <summary>
    /// Starts an email change. The new address gets a link that confirms it, and the address on file, if there is one, is told
    /// and gets a link that cancels it. An address another account already uses is refused. Returns where the confirmation
    /// went, and who was told (null if nobody).
    /// </summary>
    public async Task<(string SentTo, string? Notified)> RequestEmailChangeAsync(User user, string newEmail, string fallbackBase, CancellationToken ct)
    {
        var c = Config;
        CheckCanChange(c, user);
        newEmail = (newEmail ?? string.Empty).Trim();
        if (!EmailLookup.LooksLikeEmail(newEmail))
        {
            throw new InvalidOperationException("Enter a valid email address, like name@example.com.");
        }

        var found = await _emails.FindAsync(c, user.Id, ct).ConfigureAwait(false);
        if (found.Email is null && found.Source == EmailSource.Seerr)
        {
            throw new InvalidOperationException("Your current address couldn't be looked up right now. Try again later.");
        }

        if (string.Equals(found.Email, newEmail, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("That is already your email address.");
        }

        if (await _emails.UsedByOtherAsync(c, user.Id, newEmail, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException(UsedMessage);
        }

        return await SendChangeLinkAsync(c, user, newEmail, found.Email, fallbackBase, ct).ConfigureAwait(false);
    }

    /// <summary>The person picked one of the addresses held for them. Saved straight away unless another account uses it.</summary>
    public async Task ChooseEmailAsync(User user, string email, CancellationToken ct)
    {
        var c = Config;
        CheckCanChange(c, user);
        email = (email ?? string.Empty).Trim();
        var choices = await _emails.ChoicesAsync(c, user.Id, ct).ConfigureAwait(false);
        if (!choices.Any(f => string.Equals(f.Email, email, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("That address isn't one of the options.");
        }

        if (await _emails.UsedByOtherAsync(c, user.Id, email, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException(UsedMessage);
        }

        _store.Update(user.Id, r =>
        {
            r.Email = email;
            r.EmailUpdatedUtc = DateTime.UtcNow;
            r.ClearEmailChange();
        });
    }

    private void CheckCanChange(PluginConfiguration c, User user)
    {
        if (Ineligible(c, user) is not null || UsesLog(c, user))
        {
            throw new InvalidOperationException("This account can't use email reset.");
        }

        if (!Mailer.IsConfigured(c))
        {
            throw new InvalidOperationException("Email isn't set up on this server yet.");
        }
    }

    private async Task<(string SentTo, string? Notified)> SendChangeLinkAsync(PluginConfiguration c, User user, string newEmail, string? oldEmail, string fallbackBase, CancellationToken ct)
    {
        var record = _store.Get(user.Id);
        var wait = Math.Max(1, c.ResendMinutes);
        if (record?.EmailChangeSentUtc is DateTime sent && DateTime.UtcNow - sent < TimeSpan.FromMinutes(wait))
        {
            throw new InvalidOperationException($"A confirmation email was just sent. Check your inbox, or try again in {(wait == 1 ? "a minute" : wait + " minutes")}.");
        }

        // Asking again for the same address only resends the confirmation. The old address already has its notice.
        var again = record?.EmailChangePending() == true && string.Equals(record.EmailChangeNew, newEmail, StringComparison.OrdinalIgnoreCase);
        var token = ResetToken.Generate();
        var cancelToken = oldEmail is null || again ? null : ResetToken.Generate();
        var minutes = LinkMinutes(c);
        var values = new Dictionary<string, string>
        {
            ["username"] = user.Username,
            ["newEmail"] = newEmail,
            ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["days"] = CancelDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["serverName"] = ServerName,
            ["accentColor"] = _mailer.Accent(c),
            ["confirmUrl"] = PublicBase(c, fallbackBase) + "/PasswordReset/ConfirmEmail#" + token,
            ["cancelUrl"] = PublicBase(c, fallbackBase) + "/PasswordReset/CancelEmail#" + cancelToken
        };
        _store.Update(user.Id, r =>
        {
            r.EmailChangeHash = ResetToken.Hash(token);
            r.EmailChangeNew = newEmail;
            r.EmailChangeSentUtc = DateTime.UtcNow;
            r.EmailChangeExpiresUtc = DateTime.UtcNow.AddMinutes(minutes);
            r.EmailCancels.RemoveAll(x => x.ExpiresUtc < DateTime.UtcNow);
            if (cancelToken is not null)
            {
                r.EmailCancels.Add(new EmailCancel { Hash = ResetToken.Hash(cancelToken), Address = oldEmail!, ExpiresUtc = DateTime.UtcNow.AddDays(CancelDays) });
            }
        });

        try
        {
            // The notice goes first: if it can't be sent, the change doesn't go ahead without the old address knowing.
            if (cancelToken is not null)
            {
                await _mailer.SendAsync(c, oldEmail!, Mailer.Fill(PluginConfiguration.ChangeNoticeSubject, values, false), Mailer.Fill(PluginConfiguration.ChangeNoticeBody, values, true), ServerName, ct).ConfigureAwait(false);
            }

            await _mailer.SendAsync(c, newEmail, Mailer.Fill(PluginConfiguration.ConfirmEmailSubject, values, false), Mailer.Fill(PluginConfiguration.ConfirmEmailBody, values, true), ServerName, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _store.Update(user.Id, r =>
            {
                r.ClearEmailChange();
                r.EmailChangeSentUtc = null;
            });
            _logger.LogError(ex, "Could not email an email-change confirmation to {User}", user.Username);
            throw new InvalidOperationException("The confirmation email couldn't be sent. Try again later.");
        }

        return (Mask(newEmail), cancelToken is null ? null : Mask(oldEmail!));
    }

    /// <summary>Applies a confirmed email change. Returns the new address, or null if the link is invalid, used or expired.</summary>
    public async Task<string?> ConfirmEmailChangeAsync(string? token, CancellationToken ct)
    {
        if (!ResetToken.LooksValid(token))
        {
            return null;
        }

        var c = Config;
        var hash = ResetToken.Hash(token!);
        bool Matches(UserRecord r) => r.EmailChangePending() && ResetToken.SameHash(r.EmailChangeHash!, hash);
        var record = _store.All().FirstOrDefault(Matches);
        if (record is null || !EmailLookup.LooksLikeEmail(record.EmailChangeNew)
            || _users.GetUserById(record.UserId) is not { } user || Ineligible(c, user) is not null)
        {
            return null;
        }

        if (await _emails.UsedByOtherAsync(c, user.Id, record.EmailChangeNew!, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("That address is now used by another account. Ask for a different one from your profile.");
        }

        string? email = null;
        _store.Update(user.Id, r =>
        {
            // Checked again under the lock, in case it was cancelled or replaced meanwhile.
            if (Matches(r))
            {
                email = r.EmailChangeNew;
                r.Email = email;
                r.EmailUpdatedUtc = DateTime.UtcNow;
                r.ClearEmailChange();
            }
        });
        if (email is not null)
        {
            _logger.LogInformation("{User} confirmed a new email address", user.Username);
        }

        return email;
    }

    /// <summary>
    /// Cancels an email change from the link sent to the previous address, putting that address back if the change already
    /// went through. Returns the address the account keeps, or null if the link is invalid, used or expired.
    /// </summary>
    public string? CancelEmailChange(string? token)
    {
        if (!ResetToken.LooksValid(token))
        {
            return null;
        }

        var hash = ResetToken.Hash(token!);
        bool Matches(EmailCancel x) => x.ExpiresUtc > DateTime.UtcNow && ResetToken.SameHash(x.Hash, hash);
        var record = _store.All().FirstOrDefault(r => r.EmailCancels.Any(Matches));
        if (record is null)
        {
            return null;
        }

        string? kept = null;
        _store.Update(record.UserId, r =>
        {
            var i = r.EmailCancels.FindIndex(Matches);
            if (i < 0)
            {
                return;
            }

            kept = r.EmailCancels[i].Address;
            r.Email = kept;
            r.EmailUpdatedUtc = DateTime.UtcNow;
            r.ClearEmailChange();

            // Later links belong to changes made after this one, which are undone with it. A reset link may have gone to the
            // address being removed, so that stops working too.
            r.EmailCancels.RemoveRange(i, r.EmailCancels.Count - i);
            r.TokenHash = null;
            r.TokenExpiresUtc = null;
        });
        if (kept is not null)
        {
            _logger.LogWarning("An email address change for {User} was cancelled from the previous address", _users.GetUserById(record.UserId)?.Username ?? "a removed user");
        }

        return kept;
    }

    public static string PublicBase(PluginConfiguration c, string fallbackBase) =>
        (string.IsNullOrWhiteSpace(c.PublicUrl) ? fallbackBase : c.PublicUrl.Trim()).TrimEnd('/');

    /// <summary>j***@e***.com, so the Dashboard can say where an email went without showing it to onlookers.</summary>
    public static string Mask(string email)
    {
        var at = email.LastIndexOf('@');
        if (at < 1)
        {
            return "***";
        }

        var dot = email.LastIndexOf('.');
        var domain = dot > at + 1 ? email[(at + 1)..(at + 2)] + "***" + email[dot..] : "***";
        return email[0] + "***@" + domain;
    }
}
