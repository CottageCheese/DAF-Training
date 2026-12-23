namespace TrainingProject.Contracts;

public class TrainingAuditLogViewModel
{
    public int AttemptId { get; set; }
    public int TrainingId { get; set; }
    public string TrainingTitle { get; set; } = string.Empty;
    public string UserDisplayName { get; set; } = string.Empty;
    public int Score { get; set; }
    public int TotalQuestions { get; set; }
    public double Percentage { get; set; }
    public bool Passed { get; set; }
    public DateTime CompletedAt { get; set; }
    public DateTime RecordedAt { get; set; }
}

public class TrainingAuditLogPageViewModel
{
    public List<TrainingAuditLogViewModel> Items { get; set; } = new();
    public int Total { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; }
}
