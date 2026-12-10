using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.PasswordReset.Configuration;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Reads Seerr (or Jellyseerr) users with its API key, to find people's email addresses.</summary>
public class SeerrClient
{
    private readonly IHttpClientFactory _httpFactory;

    public SeerrClient(IHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public static bool IsConfigured(PluginConfiguration c) =>
        c.UseSeerrEmail && !string.IsNullOrWhiteSpace(c.SeerrUrl) && !string.IsNullOrWhiteSpace(c.SeerrApiKey);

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

        var client = _httpFactory.CreateClient();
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
