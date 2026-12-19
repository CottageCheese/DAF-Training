namespace TrainingProject.Api.Certificates;

public sealed record CertificateRenderModel(
    string SerialNumber,
    string UserDisplayName,
    string TrainingTitle,
    int Score,
    int TotalQuestions,
    double Percentage,
    DateTime IssuedAt);
