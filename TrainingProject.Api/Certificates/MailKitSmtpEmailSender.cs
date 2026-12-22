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
        message.From.Add(new MailboxAddress(_options.FromName, _options.FromEmail));
        message.To.Add(new MailboxAddress(toName, toEmail));
        message.Subject = $"Your certificate for \"{trainingTitle}\"";

        var html = $"""
        <p>Hi {toName},</p>
        <p>Congratulations — you passed <strong>{trainingTitle}</strong>.</p>
        <p>Download your certificate here (link valid for 7 days):</p>
        <p><a href="{certificateUri}">Download PDF certificate</a></p>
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
}
