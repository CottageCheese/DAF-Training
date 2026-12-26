using System.Text.Encodings.Web;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MimeKit.Text;

namespace TrainingProject.Api.Certificates;

public sealed class MailKitSmtpEmailSender : IEmailSender
{
    private readonly ILogger<MailKitSmtpEmailSender> _logger;
    private readonly SmtpOptions _options;

    public MailKitSmtpEmailSender(IOptions<SmtpOptions> options, ILogger<MailKitSmtpEmailSender> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public async Task SendCertificateEmailAsync(
        string toEmail, string toName, string trainingTitle, Uri certificateUri, CancellationToken ct = default)
    {
        var message = new MimeMessage();
        // MimeKit encodes mailbox display names (RFC 2047) and rejects raw
        // CR/LF on write, but strip explicitly on every header-bound field
        // (toName, FromName, trainingTitle) as defence-in-depth so a crafted
        // value can never smuggle a header (BCC, X-*) via encoding quirks.
        message.From.Add(new MailboxAddress(StripHeaderUnsafe(_options.FromName), _options.FromEmail));
        message.To.Add(new MailboxAddress(StripHeaderUnsafe(toName), toEmail));
        message.Subject = $"Your certificate for \"{StripHeaderUnsafe(trainingTitle)}\"";

        // toName is user-supplied DisplayName and trainingTitle is admin-
        // supplied; neither is sanitised upstream. Encode all three fields
        // as HTML text, and the URI as an attribute value, so a crafted
        // display name or title cannot inject markup (fake links, broken
        // layout) into the rendered email body.
        var nameHtml = HtmlEncoder.Default.Encode(toName);
        var titleHtml = HtmlEncoder.Default.Encode(trainingTitle);
        var hrefHtml = HtmlEncoder.Default.Encode(certificateUri.AbsoluteUri);

        var html = $"""
        <p>Hi {nameHtml},</p>
        <p>Congratulations — you passed <strong>{titleHtml}</strong>.</p>
        <p>Download your certificate here (link valid for 7 days):</p>
        <p><a href="{hrefHtml}">Download PDF certificate</a></p>
        <p>— DAF Training</p>
        """;

        message.Body = new TextPart("html") { Text = html };

        using var client = new SmtpClient();
        var socketOption = _options.UseSsl ? SecureSocketOptions.StartTls : SecureSocketOptions.None;
        await client.ConnectAsync(_options.Host, _options.Port, socketOption, ct);
        if (!string.IsNullOrWhiteSpace(_options.Username))
            await client.AuthenticateAsync(_options.Username, _options.Password ?? string.Empty, ct);
        await client.SendAsync(new SendRequest(message), ct);
        await client.DisconnectAsync(true, ct);

        _logger.LogInformation("Sent certificate email to {ToEmail} via {Host}:{Port}",
            toEmail, _options.Host, _options.Port);
    }

    private static string StripHeaderUnsafe(string value) =>
        value.Replace("\r", string.Empty).Replace("\n", string.Empty);
}
