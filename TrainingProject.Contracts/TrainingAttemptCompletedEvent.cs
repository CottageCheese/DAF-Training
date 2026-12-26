namespace TrainingProject.Contracts;

public record TrainingAttemptCompletedEvent
{
    public int AttemptId { get; init; }
    public int TrainingId { get; init; }
    public string TrainingTitle { get; init; } = string.Empty;
    public string UserId { get; init; } = string.Empty;
    public string UserDisplayName { get; init; } = string.Empty;
    public int Score { get; init; }
    public int TotalQuestions { get; init; }
    public DateTime CompletedAt { get; init; }
}
