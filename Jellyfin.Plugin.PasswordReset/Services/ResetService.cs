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

/// <summary>Sends temporary passwords, swaps one in when it's used to sign in, and takes the new password afterwards.</summary>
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
    /// A "Forgot password" request from the sign-in page. Finds the account by username or email and emails it a temporary
    /// password. Says nothing about whether the account exists; problems are only logged.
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
                _logger.LogWarning("No temporary password sent to {User}: {Reason}", user.Username, ex.Message);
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

        if (policy?.IsAdministrator == true && !c.AllowAdmins)
        {
            return "administrators can't reset by email (see the plugin's settings)";
        }

        if (!string.Equals(user.AuthenticationProviderId, DefaultAuthProvider, StringComparison.Ordinal))
        {
            return "the account signs in through another provider, such as LDAP or SSO";
        }

        return null;
    }

    private async Task<string> SendAsync(PluginConfiguration c, User user, string fallbackBase, bool fromSignIn, CancellationToken ct)
    {
        var why = Ineligible(c, user);
        if (why is not null)
        {
            throw new InvalidOperationException(char.ToUpperInvariant(why[0]) + why[1..] + ".");
        }

        if (!Mailer.IsConfigured(c))
        {
            throw new InvalidOperationException("Email isn't set up in the plugin's settings.");
        }

        var record = _store.Get(user.Id);
        var wait = Math.Max(0, c.ResendMinutes);
        if (fromSignIn && record?.TempSentUtc is DateTime sent && DateTime.UtcNow - sent < TimeSpan.FromMinutes(wait))
        {
            throw new InvalidOperationException($"a temporary password was sent less than {wait} minutes ago");
        }

        var found = await _emails.FindAsync(c, user.Id, ct).ConfigureAwait(false);
        if (found.Email is null)
        {
            throw new InvalidOperationException(found.Source == EmailSource.Seerr
                ? "Seerr couldn't be reached to look up the email address."
                : "There's no email address for this account.");
        }

        var minutes = Math.Clamp(c.TempPasswordMinutes, 5, 7 * 24 * 60);
        var temp = TempPassword.Generate(c.TempPasswordLength);
        var (hash, salt) = TempPassword.Hash(temp);
        var expires = DateTime.UtcNow.AddMinutes(minutes);
        _store.Update(user.Id, r =>
        {
            r.TempHash = hash;
            r.TempSalt = salt;
            r.TempSentUtc = DateTime.UtcNow;
            r.TempExpiresUtc = expires;
        });

        var values = new Dictionary<string, string>
        {
            ["username"] = user.Username,
            ["password"] = temp,
            ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["serverName"] = ServerName,
            ["loginUrl"] = PublicBase(c, fallbackBase) + "/web/#/login"
        };

        try
        {
            await _mailer.SendAsync(c, found.Email, Mailer.Fill(c.ResetSubject, values, false), Mailer.Fill(c.ResetBody, values, true), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _store.Update(user.Id, r => r.TempHash = r.TempSalt = null);
            _logger.LogError(ex, "Could not email a temporary password to {User}", user.Username);
            throw new InvalidOperationException("The email couldn't be sent: " + ex.Message);
        }

        _logger.LogInformation("Emailed a temporary password to {User} (address from {Source})", user.Username, found.Source);
        return Mask(found.Email);
    }

    /// <summary>
    /// Called for every sign-in. If the password is the account's unused, unexpired temporary password, it becomes the
    /// account's Jellyfin password so the sign-in goes through, and the person is then asked for a new one.
    /// </summary>
    public async Task<bool> TryRedeemAsync(string? username, string? password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        var user = _users.GetUserByName(username.Trim());
        var record = user is null ? null : _store.Get(user.Id);
        if (user is null || record?.TempHash is null || record.TempExpiresUtc is not DateTime expires)
        {
            return false;
        }

        if (expires < DateTime.UtcNow)
        {
            _store.Update(user.Id, r => r.TempExpiresUtc = null);
            return false;
        }

        if (!TempPassword.Verify(password, record.TempHash, record.TempSalt) || Ineligible(Config, user) is not null)
        {
            return false;
        }

        await _users.ChangePassword(user.Id, password).ConfigureAwait(false);
        // The hash is kept (without an expiry) so the new password can't be the temporary one.
        _store.Update(user.Id, r =>
        {
            r.TempExpiresUtc = null;
            r.TempUsedUtc = DateTime.UtcNow;
            r.MustChangePassword = true;
        });
        _logger.LogInformation("{User} signed in with a temporary password", user.Username);
        return true;
    }

    /// <summary>The new password after a temporary sign-in. Returns the problems, or an empty list when it was saved.</summary>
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
            r.PasswordChangedUtc = DateTime.UtcNow;
        });
    }

    /// <summary>Cancels a temporary password that hasn't been used and stops asking for a new password.</summary>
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
        });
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
