namespace TrainingProject.Api.Certificates;

public sealed class NullEmailSender : IEmailSender
{
    private readonly ILogger<NullEmailSender> _logger;

    public NullEmailSender(ILogger<NullEmailSender> logger) => _logger = logger;

    public Task SendCertificateEmailAsync(
        string toEmail, string toName, string trainingTitle, Uri certificateUri, CancellationToken ct = default)
    {
        _logger.LogInformation(
            "EMAIL [null] — would send certificate for '{Training}' to {ToName} <{ToEmail}>; link {Uri}",
            trainingTitle, toName, toEmail, certificateUri);
        return Task.CompletedTask;
    }
}
