namespace TrainingProject.Domain.Models.Domain;

public class TrainingAttempt
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    public int TrainingId { get; set; }
    public Training Training { get; set; } = null!;

    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }

    public int Score { get; set; }
    public int TotalQuestions { get; set; }

    /// <summary>In-memory only — do not use in EF LINQ queries.</summary>
    public bool IsCompleted => CompletedAt != null;

    /// <summary>In-memory only — do not use in EF LINQ queries.</summary>
    public double ScorePercentage => TotalQuestions > 0 ? (double)Score / TotalQuestions * 100 : 0;

    public ICollection<TrainingAttemptAnswer> AttemptAnswers { get; set; } = new List<TrainingAttemptAnswer>();
}
