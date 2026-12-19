namespace TrainingProject.Api.Certificates;

public interface IEmailSender
{
    Task SendCertificateEmailAsync(
        string toEmail,
        string toName,
        string trainingTitle,
        Uri certificateUri,
        CancellationToken ct = default);
}
