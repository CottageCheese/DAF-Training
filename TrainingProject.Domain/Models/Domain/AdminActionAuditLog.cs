namespace TrainingProject.Domain.Models.Domain;

public class AdminActionAuditLog
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Target { get; set; }
    public DateTime OccurredAt { get; set; }
    public bool Success { get; set; }
    public string? Notes { get; set; }
}
