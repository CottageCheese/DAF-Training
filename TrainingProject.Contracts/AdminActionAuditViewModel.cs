namespace TrainingProject.Contracts;

public class AdminActionAuditViewModel
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? Target { get; set; }
    public DateTime OccurredAt { get; set; }
    public bool Success { get; set; }
    public string? Notes { get; set; }
}

public class AdminActionAuditPageViewModel
{
    public List<AdminActionAuditViewModel> Items { get; set; } = new();
    public int Total { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; }
}
