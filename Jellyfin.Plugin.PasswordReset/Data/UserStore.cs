using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Data;

/// <summary>What the plugin keeps for one Jellyfin user. Passwords are never stored; reset links are kept only as a hash.</summary>
public class UserRecord
{
    public Guid UserId { get; set; }

    /// <summary>Email address the person or an administrator gave the plugin.</summary>
    public string? Email { get; set; }

    public DateTime? EmailUpdatedUtc { get; set; }

    /// <summary>The address changed here and hasn't been written to Seerr yet. Only set while Seerr sync is on.</summary>
    public bool SeerrPending { get; set; }

    /// <summary>Sets (or clears) the address, and marks it to be written to Seerr if that's on.</summary>
    public void SetEmail(string? email)
    {
        Email = email;
        EmailUpdatedUtc = DateTime.UtcNow;
        SeerrPending = email is not null && Plugin.Instance?.Configuration.SeerrSync == true;
    }

    /// <summary>SHA-256 of the reset link's token while it's waiting to be used.</summary>
    public string? TokenHash { get; set; }

    public DateTime? TokenSentUtc { get; set; }

    public DateTime? TokenExpiresUtc { get; set; }

    /// <summary>Hash of a temporary password from version 0.1.0.x (before reset links). Only kept so its forced change still works.</summary>
    public string? TempHash { get; set; }

    public string? TempSalt { get; set; }

    public DateTime? TempSentUtc { get; set; }

    public DateTime? TempExpiresUtc { get; set; }

    /// <summary>Set by version 0.1.0.x when the person signed in with a temporary password and hasn't chosen a new one yet.</summary>
    public bool MustChangePassword { get; set; }

    public DateTime? TempUsedUtc { get; set; }

    public DateTime? PasswordChangedUtc { get; set; }

    /// <summary>SHA-256 of the token in the link sent to the new address. Cleared once that link is opened.</summary>
    public string? EmailChangeHash { get; set; }

    /// <summary>The address the person asked to switch to, applied once the link is opened.</summary>
    public string? EmailChangeNew { get; set; }

    public DateTime? EmailChangeSentUtc { get; set; }

    public DateTime? EmailChangeExpiresUtc { get; set; }

    /// <summary>Whether an email change is still waiting for its link to be opened.</summary>
    public bool EmailChangePending() =>
        EmailChangeNew is not null && EmailChangeExpiresUtc > DateTime.UtcNow && EmailChangeHash is not null;

    /// <summary>Cancel links sent to earlier addresses, oldest first. Each can still undo the change it was sent about.</summary>
    public List<EmailCancel> EmailCancels { get; set; } = new();

    public void ClearEmailChange()
    {
        EmailChangeHash = null;
        EmailChangeNew = null;
        EmailChangeExpiresUtc = null;
    }
}

/// <summary>A cancel link sent to an address when a change away from it was asked for.</summary>
public class EmailCancel
{
    /// <summary>SHA-256 of the link's token.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>The address the link was sent to, put back if the change already went through.</summary>
    public string Address { get; set; } = string.Empty;

    public DateTime ExpiresUtc { get; set; }
}

/// <summary>Keeps the user records in users.json in the plugin's data folder.</summary>
public class UserStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _lock = new();
    private readonly string _path;
    private readonly ILogger<UserStore> _logger;
    private readonly Dictionary<Guid, UserRecord> _items;

    public UserStore(IApplicationPaths paths, ILogger<UserStore> logger)
    {
        _logger = logger;
        var dir = Path.Combine(paths.PluginConfigurationsPath, "PasswordReset");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "users.json");
        ConfigurationsPath = paths.PluginConfigurationsPath;
        AdminLinkFile = Path.Combine(dir, "admin-reset-link.txt");
        EmailTestFile = Path.Combine(dir, "email-tested.txt");
        PrivateFile.RestrictAll(_path);
        PrivateFile.Restrict(EmailTestFile);
        _items = Load().ToDictionary(x => x.UserId);
    }

    /// <summary>Raised after someone's saved address changes.</summary>
    public event Action? EmailChanged;

    /// <summary>Holds a fingerprint of the mail settings a test email last succeeded with.</summary>
    public string EmailTestFile { get; }

    /// <summary>Where an administrator's reset link is written when that setting is on (owner-only file).</summary>
    public string AdminLinkFile { get; }

    /// <summary>Jellyfin's plugin configurations folder, where other plugins keep their data too.</summary>
    public string ConfigurationsPath { get; }

    public UserRecord? Get(Guid userId)
    {
        lock (_lock)
        {
            return _items.TryGetValue(userId, out var r) ? Clone(r) : null;
        }
    }

    public List<UserRecord> All()
    {
        lock (_lock)
        {
            return _items.Values.Select(Clone).ToList();
        }
    }

    /// <summary>Changes one user's record under the lock and saves it.</summary>
    public UserRecord Update(Guid userId, Action<UserRecord> change)
    {
        UserRecord result;
        bool changed;
        lock (_lock)
        {
            if (!_items.TryGetValue(userId, out var r))
            {
                r = new UserRecord { UserId = userId };
                _items[userId] = r;
            }

            var before = r.Email;
            change(r);
            Save();
            changed = before != r.Email;
            result = Clone(r);
        }

        if (changed)
        {
            EmailChanged?.Invoke();
        }

        return result;
    }

    /// <summary>Forgets everyone the test says no longer has an account, and returns how many.</summary>
    public int RemoveWhere(Func<Guid, bool> gone)
    {
        lock (_lock)
        {
            var ids = _items.Keys.Where(gone).ToList();
            ids.ForEach(id => _items.Remove(id));
            if (ids.Count > 0)
            {
                Save();
            }

            return ids.Count;
        }
    }

    private static UserRecord Clone(UserRecord r) => JsonSerializer.Deserialize<UserRecord>(JsonSerializer.Serialize(r))!;

    private List<UserRecord> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<List<UserRecord>>(File.ReadAllText(_path)) ?? new();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _logger.LogError(ex, "Could not read {Path}; starting with no saved email addresses", _path);
            try
            {
                File.Copy(_path, _path + ".broken-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss"), true);
            }
            catch (IOException)
            {
            }
        }

        return new();
    }

    private void Save()
    {
        PrivateFile.Write(_path, JsonSerializer.Serialize(_items.Values.ToList(), JsonOptions));
    }
}
