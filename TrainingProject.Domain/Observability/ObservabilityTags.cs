namespace TrainingProject.Domain.Observability;

// Stable, semantic tag names stamped onto Activity.Current at hot spots
// (attempt lifecycle, outbox dispatch, certificate issuance) so operators
// can filter traces by business entity without grepping message bodies.
// Keep these grouped by prefix — the dashboards in docs/dashboards key
// off them and renames are a breaking change for saved queries.
public static class ObservabilityTags
{
    public const string TrainingId = "training.id";
    public const string TrainingMode = "training.mode";
    public const string TrainingQuestionCount = "training.question_count";
    public const string QuestionId = "training.question.id";
    public const string AnswerCorrect = "training.answer.correct";
    public const string AttemptId = "training.attempt.id";
    public const string AttemptScore = "training.attempt.score";
    public const string AttemptTotal = "training.attempt.total";
    public const string AttemptPassed = "training.attempt.passed";
    public const string CertificateSerial = "certificate.serial";
    public const string CertificateOutcome = "certificate.outcome";
}
