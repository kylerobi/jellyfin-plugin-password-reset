using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.PasswordReset.Configuration;

namespace Jellyfin.Plugin.PasswordReset.Services;

public record SeerrUser(int Id, Guid JellyfinUserId, string Email, string Name);

/// <summary>Reads Seerr (or Jellyseerr) users with its API key, to find people's email addresses.</summary>
public class SeerrClient
{
    private readonly IHttpClientFactory _httpFactory;

    public SeerrClient(IHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    /// <summary>True when the address and API key are filled in (for sending emails to Seerr, whether or not Seerr is used for lookups).</summary>
    public static bool HasCredentials(PluginConfiguration c) =>
        !string.IsNullOrWhiteSpace(c.SeerrUrl) && !string.IsNullOrWhiteSpace(c.SeerrApiKey);

    /// <summary>True when people's addresses are read from Seerr.</summary>
    public static bool IsConfigured(PluginConfiguration c) => (c.SeerrSync || c.UseSeerrEmail) && HasCredentials(c);

    /// <summary>Checks the address and key. Returns the Seerr version or throws with a readable reason.</summary>
    public async Task<string> TestAsync(PluginConfiguration config, CancellationToken ct)
    {
        using var client = Create(config);
        using (var me = await client.GetAsync("api/v1/auth/me", ct).ConfigureAwait(false))
        {
            await EnsureOk(me, "checking the API key", ct).ConfigureAwait(false);
        }

        var status = await client.GetFromJsonAsync<JsonObject>("api/v1/settings/about", ct).ConfigureAwait(false);
        return status?["version"]?.GetValue<string>() ?? "unknown";
    }

    /// <summary>Email address of every Seerr user linked to a Jellyfin user, keyed by Jellyfin user id.</summary>
    public async Task<Dictionary<Guid, string>> GetEmailsAsync(PluginConfiguration config, CancellationToken ct)
    {
        using var client = Create(config);
        var result = new Dictionary<Guid, string>();
        for (var skip = 0; skip < 20000; skip += 100)
        {
            using var resp = await client.GetAsync($"api/v1/user?take=100&skip={skip}", ct).ConfigureAwait(false);
            await EnsureOk(resp, "listing users", ct).ConfigureAwait(false);
            var page = await resp.Content.ReadFromJsonAsync<JsonObject>(ct).ConfigureAwait(false);
            var results = page?["results"]?.AsArray();
            if (results is null || results.Count == 0)
            {
                break;
            }

            foreach (var u in results)
            {
                var jfId = u?["jellyfinUserId"]?.GetValue<string>();
                var email = u?["email"]?.GetValue<string>();
                if (jfId is not null && Guid.TryParse(jfId, out var id) && EmailLookup.LooksLikeEmail(email))
                {
                    result[id] = email!.Trim();
                }
            }

            if (results.Count < 100)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>Every Seerr user linked to a Jellyfin account, with the email Seerr has for them (may be a placeholder).</summary>
    public async Task<List<SeerrUser>> GetUsersAsync(PluginConfiguration config, CancellationToken ct)
    {
        using var client = Create(config);
        var result = new List<SeerrUser>();
        for (var skip = 0; skip < 20000; skip += 100)
        {
            using var resp = await client.GetAsync($"api/v1/user?take=100&skip={skip}", ct).ConfigureAwait(false);
            await EnsureOk(resp, "listing users", ct).ConfigureAwait(false);
            var page = await resp.Content.ReadFromJsonAsync<JsonObject>(ct).ConfigureAwait(false);
            var results = page?["results"]?.AsArray();
            if (results is null || results.Count == 0)
            {
                break;
            }

            foreach (var u in results)
            {
                if (u?["id"] is JsonNode idNode && Guid.TryParse(u["jellyfinUserId"]?.ToString(), out var jf))
                {
                    result.Add(new SeerrUser(
                        idNode.GetValue<int>(),
                        jf,
                        u["email"]?.ToString() ?? string.Empty,
                        u["jellyfinUsername"]?.ToString() ?? u["displayName"]?.ToString() ?? string.Empty));
                }
            }

            if (results.Count < 100)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>
    /// Changes one Seerr user's email. Seerr's settings endpoint replaces every field it is sent, so the current settings are
    /// read first and sent back with only the email changed.
    /// </summary>
    public async Task SetEmailAsync(PluginConfiguration config, int seerrUserId, string email, CancellationToken ct)
    {
        using var client = Create(config);
        JsonObject current;
        using (var get = await client.GetAsync($"api/v1/user/{seerrUserId}/settings/main", ct).ConfigureAwait(false))
        {
            await EnsureOk(get, "reading the user's settings", ct).ConfigureAwait(false);
            current = await get.Content.ReadFromJsonAsync<JsonObject>(ct).ConfigureAwait(false) ?? new JsonObject();
        }

        current["email"] = email;
        // Plain string content, so the request carries a Content-Length instead of being sent in chunks.
        using var content = new StringContent(current.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        using var post = await client.PostAsync($"api/v1/user/{seerrUserId}/settings/main", content, ct).ConfigureAwait(false);
        await EnsureOk(post, "saving the email", ct).ConfigureAwait(false);
    }

    private HttpClient Create(PluginConfiguration config)
    {
        if (string.IsNullOrWhiteSpace(config.SeerrUrl) || string.IsNullOrWhiteSpace(config.SeerrApiKey))
        {
            throw new InvalidOperationException("Enter the Seerr address and API key first.");
        }

        if (!Uri.TryCreate(config.SeerrUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)
            || (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("The Seerr address must start with http:// or https://.");
        }

        var client = _httpFactory.CreateClient(SameHostRedirects.ClientName);
        client.BaseAddress = baseUri;
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.Add("X-Api-Key", config.SeerrApiKey.Trim());
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static async Task EnsureOk(HttpResponseMessage resp, string step, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }

        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string? message = null;
        try
        {
            message = JsonNode.Parse(body)?["message"]?.GetValue<string>();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
        }

        var reason = (int)resp.StatusCode switch
        {
            401 or 403 => "Seerr refused the API key",
            404 => "Seerr wasn't found at that address",
            _ => $"Seerr answered {(int)resp.StatusCode}"
        };
        throw new InvalidOperationException($"{reason} while {step}{(string.IsNullOrEmpty(message) ? "." : ": " + message)}");
    }
}
