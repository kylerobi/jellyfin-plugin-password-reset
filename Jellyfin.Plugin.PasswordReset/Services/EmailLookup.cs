using System.Net.Mail;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Services;

public enum EmailSource
{
    None,
    Plugin,
    AccountRequests,
    Seerr
}

public record FoundEmail(string? Email, EmailSource Source);

/// <summary>
/// Finds a person's email address. In order: the address saved in this plugin, the one they gave the Account Requests
/// plugin when they signed up, then the one on their Seerr account.
/// </summary>
public class EmailLookup
{
    private static readonly TimeSpan SeerrCacheFor = TimeSpan.FromMinutes(10);

    private readonly UserStore _store;
    private readonly SeerrClient _seerr;
    private readonly ILogger<EmailLookup> _logger;
    private readonly SemaphoreSlim _seerrLock = new(1, 1);
    private readonly object _arLock = new();

    private Dictionary<Guid, string> _seerrEmails = new();
    private DateTime _seerrLoaded = DateTime.MinValue;
    private string _seerrKey = string.Empty;

    private Dictionary<Guid, string> _arEmails = new();
    private DateTime _arStamp = DateTime.MinValue;

    public EmailLookup(UserStore store, SeerrClient seerr, ILogger<EmailLookup> logger)
    {
        _store = store;
        _seerr = seerr;
        _logger = logger;
    }

    /// <summary>The last problem reading Seerr, or null.</summary>
    public string? SeerrError { get; private set; }

    public static bool LooksLikeEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 254 || value.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        var at = value.LastIndexOf('@');
        if (at < 1 || value.IndexOf('.', at) < at + 2 || value.EndsWith('.'))
        {
            return false;
        }

        return MailAddress.TryCreate(value.Trim(), out var parsed) && parsed.Address == value.Trim();
    }

    public async Task<FoundEmail> FindAsync(PluginConfiguration c, Guid userId, CancellationToken ct)
    {
        var own = _store.Get(userId)?.Email;
        if (LooksLikeEmail(own))
        {
            return new FoundEmail(own, EmailSource.Plugin);
        }

        if (c.UseAccountRequestsEmail && AccountRequestsEmails().TryGetValue(userId, out var ar))
        {
            return new FoundEmail(ar, EmailSource.AccountRequests);
        }

        if (SeerrClient.IsConfigured(c))
        {
            var seerr = await SeerrEmailsAsync(c, false, ct).ConfigureAwait(false);
            if (seerr is not null && seerr.TryGetValue(userId, out var s))
            {
                return new FoundEmail(s, EmailSource.Seerr);
            }

            if (seerr is null)
            {
                // Seerr couldn't be read, so we don't know.
                return new FoundEmail(null, EmailSource.Seerr);
            }
        }

        return new FoundEmail(null, EmailSource.None);
    }

    /// <summary>Every known address for every user, for the Dashboard and for finding a user by email.</summary>
    public async Task<Dictionary<Guid, FoundEmail>> AllAsync(PluginConfiguration c, bool refreshSeerr, CancellationToken ct)
    {
        var result = new Dictionary<Guid, FoundEmail>();
        if (SeerrClient.IsConfigured(c))
        {
            var seerr = await SeerrEmailsAsync(c, refreshSeerr, ct).ConfigureAwait(false);
            foreach (var (id, email) in seerr ?? new())
            {
                result[id] = new FoundEmail(email, EmailSource.Seerr);
            }
        }

        if (c.UseAccountRequestsEmail)
        {
            foreach (var (id, email) in AccountRequestsEmails())
            {
                result[id] = new FoundEmail(email, EmailSource.AccountRequests);
            }
        }

        foreach (var r in _store.All())
        {
            if (LooksLikeEmail(r.Email))
            {
                result[r.UserId] = new FoundEmail(r.Email, EmailSource.Plugin);
            }
        }

        return result;
    }

    /// <summary>Addresses held by this plugin or Account Requests (not Seerr), by Jellyfin user id.</summary>
    public Dictionary<Guid, string> LocalEmails(PluginConfiguration c)
    {
        var result = new Dictionary<Guid, string>();
        if (c.UseAccountRequestsEmail)
        {
            foreach (var (id, email) in AccountRequestsEmails())
            {
                result[id] = email;
            }
        }

        foreach (var r in _store.All())
        {
            if (LooksLikeEmail(r.Email))
            {
                result[r.UserId] = r.Email!.Trim();
            }
        }

        return result;
    }

    /// <summary>Every different address held here for a user (saved in the plugin first, then Account Requests).</summary>
    public Dictionary<Guid, List<FoundEmail>> Candidates(PluginConfiguration c)
    {
        var result = new Dictionary<Guid, List<FoundEmail>>();
        void Add(Guid id, string email, EmailSource src)
        {
            if (!result.TryGetValue(id, out var list))
            {
                result[id] = list = new List<FoundEmail>();
            }

            if (!list.Any(f => string.Equals(f.Email, email, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(new FoundEmail(email, src));
            }
        }

        foreach (var r in _store.All())
        {
            if (LooksLikeEmail(r.Email))
            {
                Add(r.UserId, r.Email!.Trim(), EmailSource.Plugin);
            }
        }

        if (c.UseAccountRequestsEmail)
        {
            foreach (var (id, email) in AccountRequestsEmails())
            {
                Add(id, email, EmailSource.AccountRequests);
            }
        }

        return result;
    }

    /// <summary>
    /// The different addresses held for this person (saved here, from Account Requests, on their Seerr account), for them to
    /// choose between.
    /// </summary>
    public async Task<List<FoundEmail>> ChoicesAsync(PluginConfiguration c, Guid userId, CancellationToken ct)
    {
        var list = Candidates(c).TryGetValue(userId, out var local) ? new List<FoundEmail>(local) : new List<FoundEmail>();
        if (SeerrClient.IsConfigured(c))
        {
            var seerr = await SeerrEmailsAsync(c, false, ct).ConfigureAwait(false);
            if (seerr is not null && seerr.TryGetValue(userId, out var s)
                && !list.Any(f => string.Equals(f.Email, s, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(new FoundEmail(s, EmailSource.Seerr));
            }
        }

        return list;
    }

    /// <summary>True when another Jellyfin user (or their Seerr account) already has this address.</summary>
    public async Task<bool> UsedByOtherAsync(PluginConfiguration c, Guid userId, string email, CancellationToken ct)
    {
        foreach (var (id, list) in Candidates(c))
        {
            if (id != userId && list.Any(f => string.Equals(f.Email, email, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        if (SeerrClient.IsConfigured(c))
        {
            var seerr = await SeerrEmailsAsync(c, false, ct).ConfigureAwait(false);
            if (seerr is not null && seerr.Any(kv => kv.Key != userId && string.Equals(kv.Value, email, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Forgets the cached Seerr list, e.g. after the settings change.</summary>
    public void ClearCache()
    {
        _seerrLoaded = DateTime.MinValue;
    }

    private async Task<Dictionary<Guid, string>?> SeerrEmailsAsync(PluginConfiguration c, bool refresh, CancellationToken ct)
    {
        var key = c.SeerrUrl.Trim() + "|" + c.SeerrApiKey.Trim();
        if (!refresh && key == _seerrKey && DateTime.UtcNow - _seerrLoaded < SeerrCacheFor)
        {
            return SeerrError is null ? _seerrEmails : null;
        }

        await _seerrLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!refresh && key == _seerrKey && DateTime.UtcNow - _seerrLoaded < SeerrCacheFor)
            {
                return SeerrError is null ? _seerrEmails : null;
            }

            try
            {
                _seerrEmails = await _seerr.GetEmailsAsync(c, ct).ConfigureAwait(false);
                SeerrError = null;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
            {
                SeerrError = ex.Message;
                _logger.LogWarning("Could not read email addresses from Seerr: {Message}", ex.Message);
            }

            _seerrKey = key;
            _seerrLoaded = DateTime.UtcNow;
            return SeerrError is null ? _seerrEmails : null;
        }
        finally
        {
            _seerrLock.Release();
        }
    }

    /// <summary>Approved requests from the Account Requests plugin (AccountRequests/requests.json), if it's installed.</summary>
    private Dictionary<Guid, string> AccountRequestsEmails()
    {
        var path = Path.Combine(_store.ConfigurationsPath, "AccountRequests", "requests.json");
        lock (_arLock)
        {
            try
            {
                if (!File.Exists(path))
                {
                    _arEmails = new();
                    _arStamp = DateTime.MinValue;
                    return _arEmails;
                }

                var stamp = File.GetLastWriteTimeUtc(path);
                if (stamp == _arStamp)
                {
                    return _arEmails;
                }

                var found = new Dictionary<Guid, string>();
                if (JsonNode.Parse(File.ReadAllText(path)) is JsonArray list)
                {
                    foreach (var r in list)
                    {
                        if (r?["Status"]?.ToString() == "Approved"
                            && Guid.TryParse(r["JellyfinUserId"]?.ToString(), out var id)
                            && LooksLikeEmail(r["Email"]?.ToString()))
                        {
                            found[id] = r["Email"]!.ToString().Trim();
                        }
                    }
                }

                _arEmails = found;
                _arStamp = stamp;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Could not read the Account Requests sign-ups: {Message}", ex.Message);
            }

            return _arEmails;
        }
    }
}
