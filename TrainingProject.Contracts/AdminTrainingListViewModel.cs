namespace TrainingProject.Contracts;

// List / summary

public class AdminTrainingListViewModel
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByEmail { get; set; }
    public DateTime? PublishedAt { get; set; }
    public bool IsPublished { get; set; }
    public int QuestionCount { get; set; }
    public TrainingMode Mode { get; set; }
    public int? PassingScorePercent { get; set; }
    public bool AnonymousResults { get; set; }
}

// Detail (with questions + correct answer highlighted)

// Create / Update training

// Create / Update question
