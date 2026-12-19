namespace TrainingProject.Domain.Models.Domain;

public class IssuedCertificate
{
    public int Id { get; set; }
    public int AttemptId { get; set; }
    public int TrainingId { get; set; }
    public string TrainingTitle { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string UserDisplayName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public int Score { get; set; }
    public int TotalQuestions { get; set; }
    public double Percentage { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string BlobUri { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; }
}
