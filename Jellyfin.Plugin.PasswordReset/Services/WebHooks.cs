using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.PasswordReset.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Puts <see cref="WebHooks"/> in front of Jellyfin's own request pipeline.</summary>
public class WebHooksStartupFilter : IStartupFilter
{
    private readonly WebHooks _hooks;

    public WebHooksStartupFilter(WebHooks hooks)
    {
        _hooks = hooks;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextStep) => _hooks.InvokeAsync(context, nextStep));
        next(app);
    };
}

/// <summary>
/// Three small hooks into Jellyfin's own requests:
/// <list type="bullet">
/// <item>Sign-in: a temporary password is swapped in just before Jellyfin checks it.</item>
/// <item>Password changes: the administrator's rules are checked first, and a pending reset is cleared after.</item>
/// <item>The web client's index.html: gets a script tag for the reset page link and the "choose a new password" and
/// "add your email" prompts.</item>
/// </list>
/// </summary>
public class WebHooks
{
    private const int MaxBody = 64 * 1024;

    private readonly ResetService _reset;
    private readonly IUserManager _users;
    private readonly ILogger<WebHooks> _logger;
    private readonly string _version = typeof(WebHooks).Assembly.GetName().Version?.ToString() ?? "1";

    public WebHooks(ResetService reset, IUserManager users, ILogger<WebHooks> logger)
    {
        _reset = reset;
        _users = users;
        _logger = logger;
    }

    private static PluginConfiguration? Config => Plugin.Instance?.Configuration;

    public async Task InvokeAsync(HttpContext context, Func<Task> next)
    {
        var c = Config;
        var path = context.Request.Path.Value ?? string.Empty;
        var baseUrl = _reset.BaseUrl;
        if (c is null || !path.StartsWith(baseUrl, StringComparison.OrdinalIgnoreCase))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var local = path[baseUrl.Length..];
        var method = context.Request.Method;
        try
        {
            if (HttpMethods.IsPost(method) && local.Equals("/Users/AuthenticateByName", StringComparison.OrdinalIgnoreCase))
            {
                await SignInAsync(context).ConfigureAwait(false);
            }
            else if (HttpMethods.IsPost(method) && IsPasswordChange(local, context, out var userId))
            {
                await PasswordChangeAsync(context, c, userId, next).ConfigureAwait(false);
                return;
            }
            else if ((HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
                && (local.Equals("/web/", StringComparison.OrdinalIgnoreCase) || local.Equals("/web/index.html", StringComparison.OrdinalIgnoreCase)))
            {
                await IndexAsync(context, baseUrl, next).ConfigureAwait(false);
                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never break Jellyfin's own request because of this plugin.
            _logger.LogError(ex, "Password Reset hook failed for {Path}", local);
            if (context.Response.HasStarted)
            {
                return;
            }
        }

        await next().ConfigureAwait(false);
    }

    private async Task SignInAsync(HttpContext context)
    {
        var body = await ReadJsonAsync(context).ConfigureAwait(false);
        await _reset.TryRedeemAsync(Field(body, "Username"), Field(body, "Pw"), context.RequestAborted).ConfigureAwait(false);
    }

    private static bool IsPasswordChange(string local, HttpContext context, out Guid? userId)
    {
        userId = null;
        if (local.Equals("/Users/Password", StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(context.Request.Query["userId"].ToString(), out var q))
            {
                userId = q;
            }

            return true;
        }

        var parts = local.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3 && parts[0].Equals("Users", StringComparison.OrdinalIgnoreCase)
            && parts[2].Equals("Password", StringComparison.OrdinalIgnoreCase) && Guid.TryParse(parts[1], out var id))
        {
            userId = id;
            return true;
        }

        return false;
    }

    private async Task PasswordChangeAsync(HttpContext context, PluginConfiguration c, Guid? userId, Func<Task> next)
    {
        if (userId is null)
        {
            // POST /Users/Password without ?userId= changes the signed-in user's own password.
            var auth = await context.AuthenticateAsync().ConfigureAwait(false);
            if (auth.Succeeded && Guid.TryParse(auth.Principal?.FindFirst("Jellyfin-UserId")?.Value, out var me))
            {
                userId = me;
            }
        }

        var user = userId is Guid uid ? _users.GetUserById(uid) : null;
        if (user is null)
        {
            await next().ConfigureAwait(false);
            return;
        }

        var body = await ReadJsonAsync(context).ConfigureAwait(false);
        var isReset = string.Equals(Field(body, "ResetPassword"), "true", StringComparison.OrdinalIgnoreCase);
        if (!isReset && c.EnforceEverywhere && string.Equals(user.AuthenticationProviderId, ResetService.DefaultAuthProvider, StringComparison.Ordinal))
        {
            var problems = PasswordRules.Check(c, user.Username, Field(body, "NewPw") ?? string.Empty);
            if (problems.Count > 0)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("The new password doesn't meet this server's rules. " + string.Join(" ", problems), context.RequestAborted).ConfigureAwait(false);
                return;
            }
        }

        await next().ConfigureAwait(false);
        if (context.Response.StatusCode is >= 200 and < 300)
        {
            _reset.PasswordChanged(user.Id);
        }
    }

    private async Task IndexAsync(HttpContext context, string baseUrl, Func<Task> next)
    {
        // Ask for the plain file so it can be edited: no compression, no 304, no ranges.
        var headers = context.Request.Headers;
        headers.Remove("Accept-Encoding");
        headers.Remove("If-None-Match");
        headers.Remove("If-Modified-Since");
        headers.Remove("Range");

        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = original;
        }

        var bytes = buffer.ToArray();
        var isHtml = (context.Response.ContentType ?? string.Empty).StartsWith("text/html", StringComparison.OrdinalIgnoreCase);
        var encoded = context.Response.Headers.ContentEncoding.Count > 0;
        if (context.Response.StatusCode == 200 && isHtml && !encoded)
        {
            var html = Encoding.UTF8.GetString(bytes);
            const string Marker = "data-password-reset";
            if (!html.Contains(Marker, StringComparison.Ordinal))
            {
                var tag = $"<script defer {Marker} src=\"{baseUrl}/PasswordReset/client.js?v={_version}\"></script>";
                var at = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
                html = at >= 0 ? html.Insert(at, tag) : html + tag;
                bytes = Encoding.UTF8.GetBytes(html);
                context.Response.Headers.ETag = default;
                context.Response.Headers.LastModified = default;
            }
        }

        context.Response.ContentLength = bytes.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await original.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
        }
    }

    private static async Task<JsonObject?> ReadJsonAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.ContentLength is > MaxBody || !(request.ContentType ?? string.Empty).Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        request.EnableBuffering(MaxBody);
        try
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8, false, 4096, leaveOpen: true);
            var text = await reader.ReadToEndAsync(context.RequestAborted).ConfigureAwait(false);
            return text.Length is > 0 and <= MaxBody ? JsonNode.Parse(text) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            request.Body.Position = 0;
        }
    }

    /// <summary>A property by name, ignoring case, as text.</summary>
    private static string? Field(JsonObject? body, string name)
    {
        if (body is null)
        {
            return null;
        }

        foreach (var (key, value) in body)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                return value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value?.ToJsonString();
            }
        }

        return null;
    }
}
