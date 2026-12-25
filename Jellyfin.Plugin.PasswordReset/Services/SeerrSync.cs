using System.Text.Json;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;
using MediaBrowser.Model.Plugins;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>
/// Keeps Seerr's email addresses in step while <see cref="PluginConfiguration.SeerrSync"/> is on: an address changed here is
/// written to the person's Seerr account, and Seerr accounts with no real address get the one held here. Addresses that
/// already differed are left for the administrator to settle on the settings page.
/// </summary>
public sealed class SeerrSync : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);

    private readonly SeerrClient _seerr;
    private readonly EmailLookup _emails;
    private readonly UserStore _store;
    private readonly ILogger<SeerrSync> _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);

    public SeerrSync(SeerrClient seerr, EmailLookup emails, UserStore store, ILogger<SeerrSync> logger)
    {
        _seerr = seerr;
        _emails = emails;
        _store = store;
        _logger = logger;
        _store.EmailChanged += Wake;
    }

    /// <summary>When Seerr was last read and updated without a problem.</summary>
    public DateTime? LastSyncUtc { get; private set; }

    /// <summary>What went wrong last time, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>Changes still waiting to reach Seerr.</summary>
    public int Waiting => _store.All().Count(r => r.SeerrPending);

    private static bool IsOn(PluginConfiguration? c) => c is { SeerrSync: true } && SeerrClient.HasCredentials(c);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += OnConfigurationChanged;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var reached = true;
                if (Plugin.Instance?.Configuration is { } c && IsOn(c))
                {
                    try
                    {
                        reached = await RunAsync(c, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                    {
                        // Anything that got past here would end the timer, and .NET then shuts the whole server down.
                        reached = false;
                        Report("Couldn't finish: " + ex.Message);
                    }
                }

                await _wake.WaitAsync(reached ? Every : RetryAfter, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Jellyfin is stopping.
        }
        finally
        {
            if (Plugin.Instance is { } p)
            {
                p.ConfigurationChanged -= OnConfigurationChanged;
            }
        }
    }

    public override void Dispose()
    {
        _store.EmailChanged -= Wake;
        _wake.Dispose();
        base.Dispose();
    }

    private void OnConfigurationChanged(object? sender, BasePluginConfiguration e) => Wake();

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException)
        {
            // Already about to run, or stopping.
        }
    }

    /// <summary>One pass over Seerr's accounts. False if Seerr couldn't be reached, so it's tried again sooner.</summary>
    private async Task<bool> RunAsync(PluginConfiguration c, CancellationToken ct)
    {
        List<SeerrUser> accounts;
        try
        {
            accounts = await _seerr.GetUsersAsync(c, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsSeerrProblem(ex, ct))
        {
            Report("Couldn't reach Seerr: " + ex.Message);
            return false;
        }

        var held = _emails.LocalEmails(c);
        var pending = _store.All().Where(r => r.SeerrPending).Select(r => r.UserId).ToHashSet();
        string? problem = null;
        var wrote = 0;
        foreach (var account in accounts)
        {
            var changed = pending.Remove(account.JellyfinUserId);
            if (!held.TryGetValue(account.JellyfinUserId, out var email))
            {
                // The address here was cleared. Seerr's stays.
                Done(account.JellyfinUserId, null, changed);
                continue;
            }

            if (Same(account.Email, email))
            {
                Done(account.JellyfinUserId, email, changed);
                continue;
            }

            // An address two people here share is left for the administrator too: Seerr takes each address once.
            if (!changed && (EmailLookup.LooksLikeEmail(account.Email) || held.Count(h => Same(h.Value, email)) > 1))
            {
                continue;
            }

            if (accounts.Any(a => a.Id != account.Id && Same(a.Email, email)))
            {
                problem = $"{account.Name}'s address is already used by another Seerr account.";
                continue;
            }

            try
            {
                await _seerr.SetEmailAsync(c, account.Id, email, ct).ConfigureAwait(false);
                wrote++;
                Done(account.JellyfinUserId, email, changed);
            }
            catch (Exception ex) when (IsSeerrProblem(ex, ct))
            {
                problem = $"Couldn't update {account.Name} in Seerr: {ex.Message}";
            }
        }

        // People with no Seerr account have nothing to update. If they get one later, it starts without an address and is filled in.
        foreach (var id in pending)
        {
            Done(id, held.GetValueOrDefault(id), true);
        }

        if (wrote > 0)
        {
            _emails.ClearCache();
            _logger.LogInformation("Updated {Count} email address(es) in Seerr", wrote);
        }

        Report(problem);
        if (problem is null)
        {
            LastSyncUtc = DateTime.UtcNow;
        }

        return true;
    }

    /// <summary>Marks a change as written, unless the address was changed again meanwhile.</summary>
    private void Done(Guid userId, string? email, bool changed)
    {
        if (changed)
        {
            _store.Update(userId, r =>
            {
                if (email is null ? string.IsNullOrWhiteSpace(r.Email) : string.IsNullOrWhiteSpace(r.Email) || Same(r.Email, email))
                {
                    r.SeerrPending = false;
                }
            });
        }
    }

    private void Report(string? problem)
    {
        if (problem is not null && problem.TrimEnd('.') + "." != Error)
        {
            _logger.LogWarning("Seerr email sync: {Problem}", problem);
        }

        Error = problem is null ? null : problem.TrimEnd('.') + ".";
    }

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsSeerrProblem(Exception ex, CancellationToken ct) =>
        ex is HttpRequestException or InvalidOperationException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested);
}
