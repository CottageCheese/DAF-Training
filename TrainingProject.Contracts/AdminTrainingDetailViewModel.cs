namespace TrainingProject.Contracts;

public class AdminTrainingDetailViewModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByEmail { get; set; }
    public DateTime? PublishedAt { get; set; }
    public bool IsPublished { get; set; }
    public TrainingMode Mode { get; set; }
    public int? PassingScorePercent { get; set; }
    public bool AnonymousResults { get; set; }
    public bool ModeLocked { get; set; }
    public List<AdminQuestionViewModel> Questions { get; set; } = [];
}
