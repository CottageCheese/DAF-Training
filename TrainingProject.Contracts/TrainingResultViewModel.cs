namespace TrainingProject.Contracts;

public class TrainingResultViewModel
{
    public int AttemptId { get; set; }
    public string TrainingTitle { get; set; } = string.Empty;
    public int Score { get; set; }
    public int TotalQuestions { get; set; }
    public double Percentage => ScoreHelper.Percentage(Score, TotalQuestions);
    public string Grade => ScoreHelper.Grade(Percentage);

    public TrainingMode Mode { get; set; }
    public int? PassingScorePercent { get; set; }
    public bool Passed => Mode == TrainingMode.Training && PassingScorePercent is int t && Percentage >= t;

    public List<ResultAnswerViewModel> Answers { get; set; } = new();
}
