using System.Diagnostics.Metrics;

namespace TrainingProject.Domain.Observability;

// Named Meter wraps all first-party training metrics. MeterName is exported
// via ServiceDefaults so OpenTelemetry's Metrics pipeline picks the Meter up
// without each project needing to know about it. Keep this registered as a
// singleton — the Meter is designed for process-wide reuse.
public sealed class TrainingMetrics : IDisposable
{
    public const string MeterName = "TrainingProject.Training";

    private readonly Meter _meter;
    private readonly Counter<long> _attemptsCompleted;
    private readonly Counter<long> _certificatesIssued;
    private readonly Histogram<double> _attemptDuration;
    private readonly Counter<long> _questionAnswered;
    private readonly Histogram<double> _certificateRenderDuration;

    public TrainingMetrics(IMeterFactory factory)
    {
        _meter = factory.Create(MeterName);

        _attemptsCompleted = _meter.CreateCounter<long>(
            name: "training.attempts.completed",
            unit: "{attempt}",
            description: "Number of training attempts submitted to completion.");

        _certificatesIssued = _meter.CreateCounter<long>(
            name: "training.certificates.issued",
            unit: "{certificate}",
            description: "Number of certificates issued after a passing attempt.");

        _attemptDuration = _meter.CreateHistogram<double>(
            name: "training.attempt.duration",
            unit: "ms",
            description: "Wall-clock duration from StartAttempt persist to SubmitAttempt persist.");

        _questionAnswered = _meter.CreateCounter<long>(
            name: "training.question.answered",
            unit: "{answer}",
            description: "Per-question answer counts split by correctness — base for difficulty analysis.");

        _certificateRenderDuration = _meter.CreateHistogram<double>(
            name: "certificate.render.duration",
            unit: "ms",
            description: "QuestPDF render duration for issued certificates.");
    }

    public void RecordAttemptCompleted(string mode, bool passed)
    {
        _attemptsCompleted.Add(1,
            new KeyValuePair<string, object?>(ObservabilityTags.TrainingMode, mode),
            new KeyValuePair<string, object?>(ObservabilityTags.AttemptPassed, passed));
    }

    public void RecordAttemptDuration(double milliseconds, int trainingId, string mode, bool passed)
    {
        _attemptDuration.Record(milliseconds,
            new KeyValuePair<string, object?>(ObservabilityTags.TrainingId, trainingId),
            new KeyValuePair<string, object?>(ObservabilityTags.TrainingMode, mode),
            new KeyValuePair<string, object?>(ObservabilityTags.AttemptPassed, passed));
    }

    public void RecordQuestionAnswered(int trainingId, int questionId, bool correct)
    {
        _questionAnswered.Add(1,
            new KeyValuePair<string, object?>(ObservabilityTags.TrainingId, trainingId),
            new KeyValuePair<string, object?>(ObservabilityTags.QuestionId, questionId),
            new KeyValuePair<string, object?>(ObservabilityTags.AnswerCorrect, correct));
    }

    public void RecordCertificateIssued(string trainingTitle)
    {
        _certificatesIssued.Add(1,
            new KeyValuePair<string, object?>("training.title", trainingTitle));
    }

    public void RecordCertificateRenderDuration(double milliseconds)
    {
        _certificateRenderDuration.Record(milliseconds);
    }

    public void Dispose() => _meter.Dispose();
}
