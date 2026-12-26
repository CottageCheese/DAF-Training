namespace TrainingProject.Contracts;

public class SubmitTrainingViewModel
{
    public int AttemptId { get; set; }
    public List<QuestionAnswerSelection> Selections { get; set; } = new();
}
