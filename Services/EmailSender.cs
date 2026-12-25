using System.Net;
using System.Net.Mail;

namespace Solene.Services;

/// <summary>Sends email. Swap the implementation (SMTP, SendGrid, ...) without touching AuthService.</summary>
public interface IEmailSender
{
    /// <summary>False until Smtp:Host, Smtp:SenderEmail and Smtp:AppPassword are filled in.</summary>
    bool IsConfigured { get; }
    Task SendAsync(string toEmail, string toName, string subject, string htmlBody, string textBody);
}

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly IConfiguration _cfg;
    private readonly ILogger<SmtpEmailSender> _log;

    public SmtpEmailSender(IConfiguration cfg, ILogger<SmtpEmailSender> log) => (_cfg, _log) = (cfg, log);

    private string? Host => FirstNonEmpty("Smtp:Host", "Email:Host");
    private int Port => int.TryParse(FirstNonEmpty("Smtp:Port", "Email:Port"), out var p) ? p : 587;
    private string? SenderEmail => FirstNonEmpty("Smtp:SenderEmail", "Email:FromAddress", "Email:Username");
    private string SenderName => FirstNonEmpty("Smtp:SenderName", "Email:FromName") ?? "Solène Stays";
    private string? AppPassword => FirstNonEmpty("Smtp:AppPassword", "Email:Password");

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(SenderEmail) &&
        !string.IsNullOrWhiteSpace(AppPassword) &&
        !SenderEmail.Contains("your.address@", StringComparison.OrdinalIgnoreCase) &&
        !AppPassword.Contains("your-16-letter", StringComparison.OrdinalIgnoreCase);

    public async Task SendAsync(string toEmail, string toName, string subject, string htmlBody, string textBody)
    {
        var host = Host ?? "smtp.gmail.com";
        var senderEmail = SenderEmail!;
        var appPassword = AppPassword!;

        var testRecipient = FirstNonEmpty("Smtp:TestRecipient", "Email:TestRecipient");
        if (!string.IsNullOrWhiteSpace(testRecipient))
        {
            subject = $"{subject} (for {toEmail})";
            toEmail = testRecipient;
        }

        var html = string.IsNullOrWhiteSpace(htmlBody) ? WrapHtmlFallback(subject, textBody) : htmlBody;

        using var message = new MailMessage
        {
            From = new MailAddress(senderEmail, SenderName),
            Subject = subject,
            Body = textBody,
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(toEmail, string.IsNullOrWhiteSpace(toName) ? toEmail : toName));
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(html, null, "text/html"));

        using var client = new SmtpClient(host, Port)
        {
            EnableSsl = true,
            Credentials = new NetworkCredential(senderEmail, appPassword),
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 15_000
        };

        try { await client.SendMailAsync(message); }
        catch (Exception ex)
        {
            _log.LogError(ex, "Could not send email to {To} via {Host}:{Port}", toEmail, host, Port);
            throw;
        }
    }

    private string? FirstNonEmpty(params string[] keys)
    {
        foreach (var k in keys)
        {
            var v = _cfg[k];
            if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
        }
        return null;
    }

    private static string WrapHtmlFallback(string title, string text) =>
        "<div style=\"font-family:'Segoe UI',Arial,sans-serif;max-width:460px;margin:24px auto;padding:28px;border:1px solid #EAEAEA;border-radius:16px;color:#222\">" +
        $"<h2 style=\"margin:0 0 12px;font-size:20px\">{WebUtility.HtmlEncode(title)}</h2>" +
        $"<p style=\"margin:0;line-height:1.6;white-space:pre-line;color:#555\">{WebUtility.HtmlEncode(text)}</p>" +
        "</div>";
}
