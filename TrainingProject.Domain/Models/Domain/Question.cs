using System.ComponentModel.DataAnnotations;

namespace TrainingProject.Domain.Models.Domain;

public class Question
{
    public int Id { get; set; }
    public int TrainingId { get; set; }
    public Training Training { get; set; } = null!;

    [Required][MaxLength(1000)] public string Text { get; set; } = string.Empty;

    public int DisplayOrder { get; set; }

    /// <summary>Requires Answers navigation loaded. In-memory only.</summary>
    public Answer? CorrectAnswer => Answers?.FirstOrDefault(a => a.IsCorrect);

    public ICollection<Answer> Answers { get; set; } = new List<Answer>();
}
