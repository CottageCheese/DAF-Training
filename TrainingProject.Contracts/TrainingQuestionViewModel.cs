namespace TrainingProject.Contracts;

public class TrainingQuestionViewModel
{
    public int QuestionId { get; set; }
    public string Text { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public List<TrainingAnswerViewModel> Answers { get; set; } = new();
}
