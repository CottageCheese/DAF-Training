namespace TrainingProject.Contracts;

public class TrainingListViewModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int QuestionCount { get; set; }
    public int AttemptCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public TrainingMode Mode { get; set; }
    public bool UserHasCompleted { get; set; }
    public bool UserHasPassed { get; set; }
    public int? UserBestAttemptId { get; set; }
}
