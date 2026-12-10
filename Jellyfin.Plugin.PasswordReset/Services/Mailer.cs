using System.Net;
using System.Net.Mail;
using Jellyfin.Plugin.PasswordReset.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.PasswordReset.Services;

/// <summary>Sends email over SMTP.</summary>
public class Mailer
{
    private readonly ILogger<Mailer> _logger;

    public Mailer(ILogger<Mailer> logger)
    {
        _logger = logger;
    }

    public static bool IsConfigured(PluginConfiguration c) =>
        !string.IsNullOrWhiteSpace(c.SmtpHost) && !string.IsNullOrWhiteSpace(c.SmtpFromAddress);

    /// <summary>Fills {placeholders} in a template. Values are HTML-encoded unless the template is plain text.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values, bool html)
    {
        var result = template ?? string.Empty;
        foreach (var (key, value) in values)
        {
            result = result.Replace("{" + key + "}", html ? WebUtility.HtmlEncode(value) : value, StringComparison.OrdinalIgnoreCase);
        }

        return result;
    }

    public async Task SendAsync(PluginConfiguration c, string to, string subject, string htmlBody, CancellationToken ct)
    {
        if (!IsConfigured(c))
        {
            throw new InvalidOperationException("Email isn't set up. Fill in the SMTP server and From address.");
        }

        if (c.SmtpPort == 465)
        {
            // System.Net.Mail only does STARTTLS, not TLS-on-connect.
            throw new InvalidOperationException("Port 465 isn't supported. Use port 587 with \"Use TLS\" on (most providers offer it).");
        }

        using var message = new MailMessage
        {
            From = new MailAddress(c.SmtpFromAddress.Trim(), string.IsNullOrWhiteSpace(c.SmtpFromName) ? null : c.SmtpFromName.Trim()),
            Subject = subject.ReplaceLineEndings(" "),
            Body = "<!DOCTYPE html><html><body style=\"font-family:sans-serif;line-height:1.5\">" + htmlBody + "</body></html>",
            IsBodyHtml = true
        };
        message.To.Add(new MailAddress(to));

        using var client = new SmtpClient(c.SmtpHost.Trim(), c.SmtpPort <= 0 ? 587 : c.SmtpPort)
        {
            EnableSsl = c.SmtpUseTls,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 30000
        };
        if (!string.IsNullOrEmpty(c.SmtpUsername))
        {
            client.Credentials = new NetworkCredential(c.SmtpUsername, c.SmtpPassword);
        }

        await client.SendMailAsync(message, ct).ConfigureAwait(false);
        _logger.LogInformation("Sent \"{Subject}\" email", message.Subject);
    }
}
