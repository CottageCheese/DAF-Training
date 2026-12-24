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
    }

    public void RecordAttemptCompleted(string mode, bool passed)
    {
        _attemptsCompleted.Add(1,
            new KeyValuePair<string, object?>("mode", mode),
            new KeyValuePair<string, object?>("passed", passed));
    }

    public void RecordCertificateIssued(string trainingTitle)
    {
        _certificatesIssued.Add(1,
            new KeyValuePair<string, object?>("training.title", trainingTitle));
    }

    public void Dispose() => _meter.Dispose();
}
