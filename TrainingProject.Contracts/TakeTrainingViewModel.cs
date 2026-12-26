namespace TrainingProject.Contracts;

public class TakeTrainingViewModel
{
    public int AttemptId { get; set; }
    public int TrainingId { get; set; }
    public string TrainingTitle { get; set; } = string.Empty;
    public int TotalQuestions { get; set; }
    public List<TrainingQuestionViewModel> Questions { get; set; } = new();
}
