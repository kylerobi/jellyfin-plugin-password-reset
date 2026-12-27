using System.Net.Mime;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Jellyfin.Plugin.PasswordReset.Data;
using Jellyfin.Plugin.PasswordReset.Services;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.PasswordReset.Api;

[ApiController]
[Route("PasswordReset")]
public class PasswordResetController : ControllerBase
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly ResetService _reset;
    private readonly EmailLookup _emails;
    private readonly UserStore _store;
    private readonly Throttle _throttle;
    private readonly SeerrClient _seerr;
    private readonly SeerrSync _sync;
    private readonly Mailer _mailer;
    private readonly IUserManager _users;

    public PasswordResetController(ResetService reset, EmailLookup emails, UserStore store, Throttle throttle, SeerrClient seerr, SeerrSync sync, Mailer mailer, IUserManager users)
    {
        _reset = reset;
        _emails = emails;
        _store = store;
        _throttle = throttle;
        _seerr = seerr;
        _sync = sync;
        _mailer = mailer;
        _users = users;
    }

    private static PluginConfiguration Config => Plugin.Instance!.Configuration;

    /// <summary>Resets are on, and either email has been tested or the administrator link file is in use. Otherwise nothing would be sent.</summary>
    private bool ResetAvailable(PluginConfiguration c) => c.Enabled && (c.AdminResetToLog || EmailHealth.IsWorking(_store, c));

    private string Address => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string FallbackBase => $"{Request.Scheme}://{Request.Host}{Request.PathBase}";

    private Guid? CurrentUserId => Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var id) ? id : null;

    // ---------------- Public ----------------

    /// <summary>The script the plugin adds to the web client.</summary>
    [HttpGet("client.js")]
    [AllowAnonymous]
    public IActionResult Client()
    {
        var settings = JsonSerializer.Serialize(new { enabled = Config.Enabled && EmailHealth.IsWorking(_store, Config), baseUrl = _reset.BaseUrl, cssVersion = CssVersion(Config.CustomCss), userPageEmail = Config.ShowEmailOnUserPage }, WebJson);
        Response.Headers.CacheControl = "no-cache";
        return Content("window.PasswordResetSettings = " + settings + ";\n" + ReadResource("client.js"), "text/javascript; charset=utf-8");
    }

    /// <summary>The "Forgot your password?" page.</summary>
    [HttpGet("Forgot")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult Forgot()
    {
        var c = Config;
        return Page("forgot.html", new { enabled = ResetAvailable(c), serverName = _reset.ServerName, minutes = ResetService.LinkMinutes(c), adminsRecoverable = _reset.AdminsCanReset(c) });
    }

    /// <summary>The page the emailed link opens. The token is after the # in the link, so the page's script sends it.</summary>
    [HttpGet("Reset")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult ResetPage()
    {
        var c = Config;
        return Page("reset.html", new { serverName = _reset.ServerName, rules = PasswordRules.Describe(c), minutes = ResetService.LinkMinutes(c), signsOut = c.SignOutOtherDevices });
    }

    /// <summary>The page the emailed "confirm your new address" link opens. The token is after the #.</summary>
    [HttpGet("ConfirmEmail")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult ConfirmEmailPage() => Page("confirmemail.html", new { serverName = _reset.ServerName, action = "confirm" });

    /// <summary>The page the "cancel the change" link opens, sent to the previous address.</summary>
    [HttpGet("CancelEmail")]
    [AllowAnonymous]
    [Produces(MediaTypeNames.Text.Html)]
    public IActionResult CancelEmailPage() => Page("confirmemail.html", new { serverName = _reset.ServerName, action = "cancel" });

    [HttpPost("CancelEmail/Complete")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public IActionResult CancelEmail([FromBody] TokenBody body)
    {
        if (!_throttle.TryCount("link:" + Address, 60))
        {
            return StatusCode(429, new { error = "Too many attempts from your network. Please try again in an hour." });
        }

        return _reset.CancelEmailChange(body.Token) is { } email
            ? Ok(new { ok = true, email })
            : BadRequest(new { error = "This link has expired or was already used.", expired = true });
    }

    [HttpPost("ConfirmEmail/Complete")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> ConfirmEmail([FromBody] TokenBody body, CancellationToken ct)
    {
        if (!_throttle.TryCount("link:" + Address, 60))
        {
            return StatusCode(429, new { error = "Too many attempts from your network. Please try again in an hour." });
        }

        try
        {
            return await _reset.ConfirmEmailChangeAsync(body.Token, ct).ConfigureAwait(false) is { } email
                ? Ok(new { ok = true, email })
                : BadRequest(new { error = "This link has expired or was already used. Ask for a new one from your profile.", expired = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Whether a reset link is still good, and whose it is.</summary>
    [HttpPost("Reset/Check")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public IActionResult CheckLink([FromBody] TokenBody body)
    {
        if (!_throttle.TryCount("link:" + Address, 60))
        {
            return StatusCode(429, new { error = "Too many attempts from your network. Please try again in an hour." });
        }

        var user = _reset.FindByToken(body.Token);
        return user is null ? Ok(new { valid = false }) : Ok(new { valid = true, username = user.Username });
    }

    /// <summary>Sets the new password from a reset link.</summary>
    [HttpPost("Reset/Complete")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> CompleteReset([FromBody] CompleteBody body)
    {
        if (!_throttle.TryCount("link:" + Address, 60))
        {
            return StatusCode(429, new { error = "Too many attempts from your network. Please try again in an hour." });
        }

        var problems = await _reset.CompleteAsync(body.Token, body.Password, body.Confirm).ConfigureAwait(false);
        if (problems is null)
        {
            return BadRequest(new { error = "This reset link has expired or was already used. Ask for a new one.", expired = true });
        }

        return problems.Count == 0 ? Ok(new { ok = true }) : BadRequest(new { error = string.Join(" ", problems), problems });
    }

    [HttpGet("Assets/{name}")]
    [AllowAnonymous]
    public IActionResult Asset([FromRoute] string name)
    {
        var type = name switch
        {
            "forgot.js" or "reset.js" or "confirmemail.js" => "text/javascript",
            "style.css" => "text/css",
            _ => null
        };
        if (name == "custom.css")
        {
            // The administrator's Appearance setting, loaded after the plugin's own styles.
            Response.Headers.CacheControl = "no-cache";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Content(Config.CustomCss ?? string.Empty, "text/css; charset=utf-8");
        }

        if (type is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return Content(ReadResource(name), type + "; charset=utf-8");
    }

    /// <summary>Emails a reset link. The answer is the same whether or not the account exists.</summary>
    [HttpPost("Request")]
    [AllowAnonymous]
    [Consumes(MediaTypeNames.Application.Json)]
    public async Task<IActionResult> RequestReset([FromBody] ResetBody body, CancellationToken ct)
    {
        var c = Config;
        if (!ResetAvailable(c))
        {
            return BadRequest(new { error = "Password reset by email isn't available on this server right now. Ask the server owner for help." });
        }

        if (string.IsNullOrWhiteSpace(body.Identifier))
        {
            return BadRequest(new { error = "Enter your username or email address." });
        }

        if (!_throttle.TryCount(Address, c.MaxRequestsPerHour))
        {
            return StatusCode(429, new { error = "Too many reset requests from your network. Please try again in an hour." });
        }

        await _reset.RequestAsync(body.Identifier, FallbackBase, ct).ConfigureAwait(false);
        return Ok(new { ok = true });
    }

    // ---------------- Signed-in person ----------------

    /// <summary>What the web client should ask the signed-in person for, if anything.</summary>
    [HttpGet("Me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var c = Config;
        var id = CurrentUserId;
        var user = id is Guid uid ? _users.GetUserById(uid) : null;
        if (user is null)
        {
            return Ok(new { mustChangePassword = false, needsEmail = false });
        }

        var record = _store.Get(user.Id);
        var needsEmail = false;
        if (c.RequireEmailAtLogin && _reset.Ineligible(c, user) is null && !_reset.UsesLog(c, user))
        {
            var found = await _emails.FindAsync(c, user.Id, ct).ConfigureAwait(false);
            // Source Seerr with no address means Seerr couldn't be reached; don't nag then.
            needsEmail = found.Email is null && found.Source != EmailSource.Seerr;
        }

        string? email = null;
        List<object>? emailChoices = null;
        var canChangeEmail = _reset.Ineligible(c, user) is null && !_reset.UsesLog(c, user) && Mailer.IsConfigured(c);
        if (canChangeEmail)
        {
            email = (await _emails.FindAsync(c, user.Id, ct).ConfigureAwait(false)).Email;

            // Different addresses are held for this person and they never picked one: ask which to use.
            if (!EmailLookup.LooksLikeEmail(record?.Email))
            {
                var choices = await _emails.ChoicesAsync(c, user.Id, ct).ConfigureAwait(false);
                if (choices.Count >= 2)
                {
                    emailChoices = new List<object>();
                    foreach (var f in choices)
                    {
                        emailChoices.Add(new { email = f.Email, source = f.Source.ToString(), taken = await _emails.UsedByOtherAsync(c, user.Id, f.Email!, ct).ConfigureAwait(false) });
                    }
                }
            }
        }

        return Ok(new
        {
            username = user.Username,
            serverName = _reset.ServerName,
            mustChangePassword = record?.MustChangePassword == true,
            email,
            emailChoices,
            pendingTo = record?.EmailChangePending() == true ? ResetService.Mask(record.EmailChangeNew!) : null,
            canChangeEmail,
            needsEmail,
            rules = PasswordRules.Describe(c)
        });
    }

    [HttpPost("Me/Password")]
    [Authorize]
    public async Task<IActionResult> ChoosePassword([FromBody] NewPasswordBody body)
    {
        if (CurrentUserId is not Guid id || _store.Get(id)?.MustChangePassword != true)
        {
            return BadRequest(new { error = "There's no password reset waiting for this account. Change your password from your profile instead." });
        }

        var problems = await _reset.ChooseNewPasswordAsync(id, body.Password, body.Confirm, User.FindFirst("Jellyfin-Token")?.Value).ConfigureAwait(false);
        return problems.Count == 0 ? Ok(new { ok = true }) : BadRequest(new { error = string.Join(" ", problems), problems });
    }

    [HttpPost("Me/Email")]
    [Authorize]
    public async Task<IActionResult> SetMyEmail([FromBody] EmailBody body, CancellationToken ct)
    {
        if (CurrentUserId is not Guid id || _users.GetUserById(id) is not { } me)
        {
            return Unauthorized();
        }

        // Reset links go to this address, so a signed-in session (for example a stolen one) must not be able to point them
        // somewhere else. People can add an address only while none is known; after that an administrator changes it.
        if (_reset.Ineligible(Config, me) is not null || _reset.UsesLog(Config, me))
        {
            return StatusCode(403, new { error = "This account can't use email reset." });
        }

        var existing = await _emails.FindAsync(Config, id, ct).ConfigureAwait(false);
        if (existing.Email is not null || existing.Source == EmailSource.Seerr)
        {
            return StatusCode(403, new { error = "An email address is already on file for this account. Ask an administrator to change it." });
        }

        var email = (body.Email ?? string.Empty).Trim();
        if (!EmailLookup.LooksLikeEmail(email))
        {
            return BadRequest(new { error = "Enter a valid email address, like name@example.com." });
        }

        if (!string.Equals(email, (body.Confirm ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { error = "The two email addresses don't match." });
        }

        // The address is only saved once the person opens the link emailed to it, which proves it's theirs.
        try
        {
            var (sentTo, notified) = await _reset.RequestEmailChangeAsync(me, email, FallbackBase, ct).ConfigureAwait(false);
            return Ok(new { ok = true, pending = true, sentTo, notified });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Sends the confirmation link again for the address the person last asked to use.</summary>
    [HttpPost("Me/Email/Resend")]
    [Authorize]
    public async Task<IActionResult> ResendMyEmailLink(CancellationToken ct)
    {
        if (CurrentUserId is not Guid id || _users.GetUserById(id) is not { } me)
        {
            return Unauthorized();
        }

        if (!_throttle.TryCount("emailchange:" + id, 10))
        {
            return StatusCode(429, new { error = "Too many attempts. Please try again in an hour." });
        }

        var record = _store.Get(id);
        var pending = record?.EmailChangePending() == true ? record.EmailChangeNew : null;
        if (!EmailLookup.LooksLikeEmail(pending))
        {
            return BadRequest(new { error = "There's nothing waiting to be confirmed. Enter your address again." });
        }

        try
        {
            var (sentTo, notified) = await _reset.RequestEmailChangeAsync(me, pending!, FallbackBase, ct).ConfigureAwait(false);
            return Ok(new { ok = true, sentTo, notified });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>The person picked one of the addresses held for them.</summary>
    [HttpPost("Me/Email/Choose")]
    [Authorize]
    public async Task<IActionResult> ChooseMyEmail([FromBody] EmailBody body, CancellationToken ct)
    {
        if (CurrentUserId is not Guid id || _users.GetUserById(id) is not { } me)
        {
            return Unauthorized();
        }

        try
        {
            await _reset.ChooseEmailAsync(me, body.Email ?? string.Empty, ct).ConfigureAwait(false);
            return Ok(new { ok = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Asks to change the email address. Nothing changes until the emailed link is opened.</summary>
    [HttpPost("Me/Email/Change")]
    [Authorize]
    public async Task<IActionResult> ChangeMyEmail([FromBody] EmailBody body, CancellationToken ct)
    {
        if (CurrentUserId is not Guid id || _users.GetUserById(id) is not { } me)
        {
            return Unauthorized();
        }

        if (!_throttle.TryCount("emailchange:" + id, 10))
        {
            return StatusCode(429, new { error = "Too many attempts. Please try again in an hour." });
        }

        if (!string.Equals((body.Email ?? string.Empty).Trim(), (body.Confirm ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { error = "The two email addresses don't match." });
        }

        try
        {
            var (sentTo, notified) = await _reset.RequestEmailChangeAsync(me, body.Email ?? string.Empty, FallbackBase, ct).ConfigureAwait(false);
            return Ok(new { ok = true, sentTo, notified });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    // ---------------- Admin ----------------

    /// <summary>Every user with their email address and where it came from.</summary>
    [HttpGet("Users")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> ListUsers([FromQuery] bool refresh, CancellationToken ct)
    {
        var c = Config;
        if (refresh)
        {
            _emails.ClearCache();
        }

        var emails = await _emails.AllAsync(c, refresh, ct).ConfigureAwait(false);
        var list = _users.GetUsers().OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase).Select(u =>
        {
            emails.TryGetValue(u.Id, out var found);
            var r = _store.Get(u.Id);
            var pending = r?.TokenHash is not null && r.TokenExpiresUtc is DateTime e && e > DateTime.UtcNow;
            return new
            {
                id = u.Id,
                name = u.Username,
                email = found?.Email,
                source = (found?.Source ?? EmailSource.None).ToString(),
                ownEmail = r?.Email,
                linkPending = pending,
                linkExpiresUtc = pending ? r!.TokenExpiresUtc : null,
                mustChangePassword = r?.MustChangePassword == true,
                cantReset = _reset.Ineligible(c, u),
                viaLog = _reset.UsesLog(c, u)
            };
        }).ToList();
        return Ok(new { users = list, seerrError = SeerrClient.IsConfigured(c) ? _emails.SeerrError : null });
    }

    /// <summary>One user's email address and where it came from, for the box on their page in the Dashboard.</summary>
    [HttpGet("Users/{id}/Email")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> GetEmail([FromRoute] Guid id, CancellationToken ct)
    {
        if (_users.GetUserById(id) is null)
        {
            return NotFound(new { error = "User not found." });
        }

        var found = await _emails.FindAsync(Config, id, ct).ConfigureAwait(false);
        return Ok(new { email = found.Email, source = found.Source.ToString() });
    }

    [HttpPost("Users/{id}/Email")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult SetEmail([FromRoute] Guid id, [FromBody] EmailBody body)
    {
        if (_users.GetUserById(id) is null)
        {
            return NotFound(new { error = "User not found." });
        }

        var email = (body.Email ?? string.Empty).Trim();
        if (email.Length > 0 && !EmailLookup.LooksLikeEmail(email))
        {
            return BadRequest(new { error = "That isn't a valid email address." });
        }

        _store.Update(id, r =>
        {
            r.SetEmail(email.Length == 0 ? null : email);
            r.ClearEmailChange();
            r.EmailCancels.Clear();
        });
        return Ok(new { ok = true });
    }

    [HttpPost("Users/{id}/Send")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> Send([FromRoute] Guid id, CancellationToken ct)
    {
        try
        {
            var to = await _reset.AdminSendAsync(id, FallbackBase, ct).ConfigureAwait(false);
            return Ok(new { message = to == "the server log" ? "Wrote a reset link to a private file in the plugin's data folder on the server (PasswordReset/admin-reset-link.txt). The log says where." : $"Sent a reset link to {to}." });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("Users/{id}/Cancel")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult Cancel([FromRoute] Guid id)
    {
        _reset.Cancel(id);
        return Ok(new { ok = true });
    }

    [HttpPost("Seerr/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestSeerr(CancellationToken ct)
    {
        try
        {
            var version = await _seerr.TestAsync(Config, ct).ConfigureAwait(false);
            _emails.ClearCache();
            var count = (await _seerr.GetEmailsAsync(Config, ct).ConfigureAwait(false)).Count;
            return Ok(new { message = $"Connected to Seerr {version}. {count} Seerr user{(count == 1 ? " has" : "s have")} an email address linked to a Jellyfin account." });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            return BadRequest(new { error = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach Seerr: " + ex.Message : ex.Message });
        }
    }

    /// <summary>
    /// Compares the addresses held here (saved in the plugin, or from Account Requests) with Seerr's and lists what an update
    /// would change. Nothing is written.
    /// </summary>
    [HttpGet("Seerr/Sync")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> SeerrSyncPreview(CancellationToken ct)
    {
        try
        {
            // Jellyfin serialises classes with capitalised names, but the page reads camelCase, so spell them out.
            var items = (await BuildSyncAsync(ct).ConfigureAwait(false)).Select(i => new
            {
                userId = i.UserId,
                seerrId = i.SeerrId,
                name = i.Name,
                seerrEmail = i.SeerrEmail,
                newEmail = i.NewEmail,
                action = i.Action,
                reason = i.Reason,
                options = i.Options.Select(o => new { email = o.Email, source = o.Source, taken = o.Taken })
            });
            return Ok(new { items });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            return BadRequest(new { error = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach Seerr: " + ex.Message : ex.Message });
        }
    }

    /// <summary>Whether a test email has gone through with the current mail settings. Until then, Jellyfin's own "Forgot password" stays on the sign-in page.</summary>
    [HttpGet("Email/Status")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult EmailStatus() => Ok(new { working = EmailHealth.IsWorking(_store, Config) });

    /// <summary>How the automatic Seerr sync is doing.</summary>
    [HttpGet("Seerr/Status")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult SeerrStatus() => Ok(new { lastSyncUtc = _sync.LastSyncUtc, error = _sync.Error, waiting = _sync.Waiting });

    /// <summary>Writes this plugin's address to Seerr for the chosen Jellyfin users (or every user that would change).</summary>
    [HttpPost("Seerr/Sync")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> SeerrSyncApply([FromBody] SyncBody body, CancellationToken ct)
    {
        try
        {
            var choices = (body.Choices ?? new()).Where(ch => ch.UserId != Guid.Empty).ToDictionary(ch => ch.UserId, ch => ch.Email?.Trim() ?? string.Empty);
            var items = await BuildSyncAsync(ct).ConfigureAwait(false);
            var results = new List<object>();
            var updated = 0;
            foreach (var item in items.Where(i => choices.ContainsKey(i.UserId)))
            {
                // Only an address held for this person, and not used by another Seerr account, can be written.
                var chosen = item.Options.FirstOrDefault(o => string.Equals(o.Email, choices[item.UserId], StringComparison.OrdinalIgnoreCase));
                var seerrHasIt = chosen is not null && string.Equals(chosen.Email, item.SeerrEmail.Trim(), StringComparison.OrdinalIgnoreCase);
                if (chosen is null || chosen.Taken || (seerrHasIt && !Config.SeerrSync))
                {
                    results.Add(new { userId = item.UserId, ok = false, error = "That address can't be used." });
                    continue;
                }

                try
                {
                    if (!seerrHasIt)
                    {
                        await _seerr.SetEmailAsync(Config, item.SeerrId, chosen.Email, ct).ConfigureAwait(false);
                    }

                    if (Config.SeerrSync)
                    {
                        // Both sides keep the chosen address.
                        _store.Update(item.UserId, r =>
                        {
                            r.SetEmail(chosen.Email);
                            r.SeerrPending = false;
                            r.ClearEmailChange();
                        });
                    }

                    updated++;
                    results.Add(new { userId = item.UserId, ok = true });
                }
                catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
                {
                    results.Add(new { userId = item.UserId, ok = false, error = ex.Message });
                }
            }

            _emails.ClearCache();
            return Ok(new { updated, failed = results.Count - updated, results });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            return BadRequest(new { error = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach Seerr: " + ex.Message : ex.Message });
        }
    }

    private async Task<List<SyncItem>> BuildSyncAsync(CancellationToken ct)
    {
        var c = Config;
        if (!SeerrClient.HasCredentials(c))
        {
            throw new InvalidOperationException("Enter the Seerr address and API key first.");
        }

        var local = _emails.Candidates(c);
        var seerrUsers = await _seerr.GetUsersAsync(c, ct).ConfigureAwait(false);
        var taken = seerrUsers.Where(u => EmailLookup.LooksLikeEmail(u.Email))
            .GroupBy(u => u.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().JellyfinUserId, StringComparer.OrdinalIgnoreCase);
        var names = _users.GetUsers().ToDictionary(u => u.Id, u => u.Username);
        var items = new List<SyncItem>();
        foreach (var s in seerrUsers.OrderBy(u => names.GetValueOrDefault(u.JellyfinUserId, u.Name), StringComparer.OrdinalIgnoreCase))
        {
            if (!local.TryGetValue(s.JellyfinUserId, out var found))
            {
                continue;
            }

            var options = found.Select(f => new SyncOption
            {
                Email = f.Email!,
                Source = f.Source.ToString(),
                Taken = taken.TryGetValue(f.Email!, out var other) && other != s.JellyfinUserId
            }).ToList();
            if (c.SeerrSync && EmailLookup.LooksLikeEmail(s.Email) && !options.Any(o => string.Equals(o.Email, s.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                options.Add(new SyncOption { Email = s.Email.Trim(), Source = nameof(EmailSource.Seerr) });
            }

            // With sync on, the address in use here has to match. Otherwise any address held for the person will do.
            var same = options.Take(c.SeerrSync ? 1 : options.Count).Any(o => string.Equals(o.Email, s.Email.Trim(), StringComparison.OrdinalIgnoreCase));
            var usable = options.FirstOrDefault(o => !o.Taken && o.Source != nameof(EmailSource.Seerr));
            items.Add(new SyncItem
            {
                UserId = s.JellyfinUserId,
                SeerrId = s.Id,
                Name = names.GetValueOrDefault(s.JellyfinUserId, s.Name),
                SeerrEmail = s.Email,
                Options = options,
                Action = same ? "same" : usable is null ? "conflict" : "update",
                NewEmail = same ? s.Email.Trim() : usable?.Email,
                Reason = !same && usable is null ? "Another Seerr account already uses this address." : string.Empty
            });
        }

        return items;
    }

    [HttpPost("Email/Test")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestEmail([FromBody] TestEmailBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.To))
        {
            return BadRequest(new { error = "Enter an address to send the test to." });
        }

        try
        {
            await _mailer.SendAsync(Config, body.To.Trim(), "Test email from Jellyfin Password Reset", "<h1 style=\"margin:0 0 8px;font-size:26px;line-height:1.25;color:#111\">It works!</h1><p style=\"margin:0;color:#555\">Email from the Password Reset plugin is set up.</p>", _reset.ServerName, ct).ConfigureAwait(false);
            EmailHealth.MarkWorking(_store, Config);
            return Ok(new { message = "Sent. Check that inbox (and its spam folder)." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BadRequest(new { error = ex.InnerException is null ? ex.Message : ex.Message + " " + ex.InnerException.Message });
        }
    }

    /// <summary>Sends the reset email as people get it, filled in with sample values, so the template can be checked.</summary>
    [HttpPost("Email/TestReset")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> TestResetEmail([FromBody] TestEmailBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.To))
        {
            return BadRequest(new { error = "Enter an address to send the test to." });
        }

        var c = Config;
        var publicBase = ResetService.PublicBase(c, FallbackBase);
        var values = new Dictionary<string, string>
        {
            ["username"] = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value ?? "admin",
            // A sample token: the link opens the real reset page, which says the link doesn't work.
            ["resetUrl"] = publicBase + "/PasswordReset/Reset#sample-link-from-a-test-email",
            ["minutes"] = ResetService.LinkMinutes(c).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["serverName"] = _reset.ServerName,
            ["loginUrl"] = publicBase + "/web/#/login",
            ["accentColor"] = _mailer.Accent(c)
        };

        try
        {
            await _mailer.SendAsync(c, body.To.Trim(), "[Test] " + Mailer.Fill(c.ResetSubject, values, false), Mailer.Fill(c.ResetBody, values, true), _reset.ServerName, ct).ConfigureAwait(false);
            EmailHealth.MarkWorking(_store, c);
            return Ok(new { message = "Sent a sample reset email. Its link opens the reset page, which will say the link doesn't work, since it's only a sample." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return BadRequest(new { error = ex.InnerException is null ? ex.Message : ex.Message + " " + ex.InnerException.Message });
        }
    }

    /// <summary>One of the plugin's emails with sample details, using the settings on the page (saved or not).</summary>
    [HttpPost("Email/Preview")]
    [Authorize(Policy = "RequiresElevation")]
    public async Task<IActionResult> PreviewEmail([FromBody] PreviewBody body, CancellationToken ct)
    {
        var c = new PluginConfiguration
        {
            UseEmailHub = body.UseEmailHub,
            EmailStyled = body.EmailStyled,
            EmailUseAccountRequestsLook = body.EmailUseAccountRequestsLook,
            EmailAccentColor = body.EmailAccentColor ?? string.Empty,
            EmailHeaderColor = body.EmailHeaderColor ?? string.Empty,
            EmailLogoUrl = body.EmailLogoUrl ?? string.Empty,
            ResetSubject = body.ResetSubject ?? string.Empty,
            ResetBody = body.ResetBody ?? string.Empty,
            LinkMinutes = body.LinkMinutes,
            PublicUrl = body.PublicUrl ?? string.Empty
        };
        var publicBase = ResetService.PublicBase(c, FallbackBase);
        var values = new Dictionary<string, string>
        {
            ["username"] = "alex",
            ["newEmail"] = "alex@example.com",
            ["minutes"] = ResetService.LinkMinutes(c).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["days"] = ResetService.CancelDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["serverName"] = _reset.ServerName,
            ["accentColor"] = _mailer.Accent(c),
            ["loginUrl"] = publicBase + "/web/#/login",
            ["resetUrl"] = publicBase + "/PasswordReset/Reset#sample",
            ["confirmUrl"] = publicBase + "/PasswordReset/ConfirmEmail#sample",
            ["cancelUrl"] = publicBase + "/PasswordReset/CancelEmail#sample"
        };
        var (subject, message) = body.Kind switch
        {
            "confirm" => (PluginConfiguration.ConfirmEmailSubject, PluginConfiguration.ConfirmEmailBody),
            "notice" => (PluginConfiguration.ChangeNoticeSubject, PluginConfiguration.ChangeNoticeBody),
            _ => (c.ResetSubject, c.ResetBody)
        };
        return Ok(new
        {
            subject = Mailer.Fill(subject, values, false),
            html = await _mailer.PreviewAsync(c, Mailer.Fill(message, values, true), _reset.ServerName, ct).ConfigureAwait(false)
        });
    }

    /// <summary>Whether the Email Hub plugin can send for this one.</summary>
    [HttpGet("Email/Hub")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult EmailHubStatus() => Ok(new { installed = EmailHubBridge.IsInstalled, ready = EmailHubBridge.IsReady });

    [HttpGet("Email/Default")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult DefaultEmail() => Ok(new { subject = PluginConfiguration.DefaultSubject, body = PluginConfiguration.DefaultBody });

    /// <summary>Copies the Account Requests emails' layout, colours and logo into this plugin's own settings, and saves them.</summary>
    [HttpPost("Email/CopyLook")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult CopyEmailLook()
    {
        var c = Config;
        try
        {
            if (!EmailLook.CopyFromAccountRequests(c, _store.ConfigurationsPath))
            {
                return NotFound(new { error = "The Account Requests plugin's settings weren't found." });
            }
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return BadRequest(new { error = "Couldn't copy the email format: " + ex.Message });
        }

        Plugin.Instance!.SaveConfiguration();
        return Ok(new
        {
            settings = new Dictionary<string, object>
            {
                ["EmailUseAccountRequestsLook"] = c.EmailUseAccountRequestsLook,
                ["EmailStyled"] = c.EmailStyled,
                ["EmailAccentColor"] = c.EmailAccentColor,
                ["EmailHeaderColor"] = c.EmailHeaderColor,
                ["EmailLogoUrl"] = c.EmailLogoUrl
            },
            messageEdited = c.ResetBody.ReplaceLineEndings("\n").Trim() != PluginConfiguration.DefaultBody
        });
    }

    /// <summary>The logo copied from Account Requests, for the settings page. Empty if there's none.</summary>
    [HttpGet("Email/Logo")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult EmailLogo()
        => Ok(new { src = EmailLook.CopiedLogo(_store.ConfigurationsPath) is { } logo ? $"data:{logo.Type};base64,{Convert.ToBase64String(logo.Bytes)}" : string.Empty });

    [HttpDelete("Email/Logo")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult RemoveEmailLogo()
    {
        EmailLook.RemoveCopiedLogo(_store.ConfigurationsPath);
        return Ok(new { src = string.Empty });
    }

    /// <summary>The mail server and Seerr settings saved in the Account Requests plugin, to copy into this one.</summary>
    [HttpGet("Import/AccountRequests")]
    [Authorize(Policy = "RequiresElevation")]
    public IActionResult ImportAccountRequests()
    {
        var path = Path.Combine(_store.ConfigurationsPath, "Jellyfin.Plugin.AccountRequests.xml");
        if (!System.IO.File.Exists(path))
        {
            return NotFound(new { error = "The Account Requests plugin's settings weren't found." });
        }

        try
        {
            var root = XDocument.Load(path).Root!;
            string Get(string n) => root.Element(n)?.Value ?? string.Empty;
            return Ok(new Dictionary<string, object>
            {
                ["SmtpHost"] = Get("SmtpHost"),
                ["SmtpPort"] = int.TryParse(Get("SmtpPort"), out var port) ? port : 587,
                ["SmtpUseTls"] = !string.Equals(Get("SmtpUseTls"), "false", StringComparison.OrdinalIgnoreCase),
                ["SmtpUsername"] = Get("SmtpUsername"),
                ["SmtpPassword"] = Get("SmtpPassword"),
                ["SmtpFromAddress"] = Get("SmtpFromAddress"),
                ["SmtpFromName"] = Get("SmtpFromName"),
                ["SeerrUrl"] = Get("SeerrUrl"),
                ["SeerrApiKey"] = Get("SeerrApiKey"),
                ["PublicUrl"] = Get("PublicUrl")
            });
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return BadRequest(new { error = "Couldn't read the Account Requests settings: " + ex.Message });
        }
    }

    private static string CssVersion(string? css)
        => string.IsNullOrEmpty(css) ? "0" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(css)))[..12];

    private ContentResult Page(string resource, object settings)
    {
        var html = ReadResource(resource).Replace("/*SETTINGS*/null", JsonSerializer.Serialize(settings, WebJson), StringComparison.Ordinal);
        Response.Headers.CacheControl = "no-store";
        Response.Headers["X-Frame-Options"] = "DENY";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        return Content(html, "text/html; charset=utf-8");
    }

    private static string ReadResource(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream($"Jellyfin.Plugin.PasswordReset.Web.{name}")
            ?? throw new FileNotFoundException(name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public class ResetBody
{
    public string? Identifier { get; set; }
}

public class TokenBody
{
    public string? Token { get; set; }
}

public class CompleteBody
{
    public string? Token { get; set; }

    public string? Password { get; set; }

    public string? Confirm { get; set; }
}

public class NewPasswordBody
{
    public string? Password { get; set; }

    public string? Confirm { get; set; }
}

public class EmailBody
{
    public string? Email { get; set; }

    public string? Confirm { get; set; }
}

public class PreviewBody
{
    /// <summary>Which email: reset, confirm or notice.</summary>
    public string? Kind { get; set; }

    public bool UseEmailHub { get; set; }

    public bool EmailStyled { get; set; }

    public bool EmailUseAccountRequestsLook { get; set; }

    public string? EmailAccentColor { get; set; }

    public string? EmailHeaderColor { get; set; }

    public string? EmailLogoUrl { get; set; }

    public string? ResetSubject { get; set; }

    public string? ResetBody { get; set; }

    public int LinkMinutes { get; set; }

    public string? PublicUrl { get; set; }
}

public class TestEmailBody
{
    public string? To { get; set; }
}

public class SyncBody
{
    public List<SyncChoice>? Choices { get; set; }
}

public class SyncChoice
{
    public Guid UserId { get; set; }

    public string? Email { get; set; }
}

public class SyncOption
{
    public string Email { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public bool Taken { get; set; }
}

public class SyncItem
{
    public Guid UserId { get; set; }

    public int SeerrId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string SeerrEmail { get; set; } = string.Empty;

    public string? NewEmail { get; set; }

    public string Action { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;

    public List<SyncOption> Options { get; set; } = new();
}
