using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Api.Observability;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Observability;

namespace TrainingProject.Api.Messaging;

public interface IOutboxDispatchJob
{
    Task<int> DispatchPendingAsync(CancellationToken ct);
}

public sealed class OutboxDispatchJob(
    IServiceProvider services,
    ILogger<OutboxDispatchJob> logger) : IOutboxDispatchJob
{
    public const int BatchSize = 20;
    public const int MaxAttempts = 10;
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);
    public static readonly EventId PoisonedOutboxRowEventId = new(9001, "OutboxRowPoisoned");

    public static readonly Meter Meter = new("TrainingProject.Api.Messaging", "1.0.0");
    public static readonly ActivitySource ActivitySource = new("TrainingProject.Api.Outbox", "1.0.0");
    private static readonly Counter<long> DispatchedCounter =
        Meter.CreateCounter<long>("outbox.rows.dispatched", unit: "{row}",
            description: "Outbox rows successfully published to Service Bus.");
    private static readonly Counter<long> FailedCounter =
        Meter.CreateCounter<long>("outbox.rows.failed", unit: "{row}",
            description: "Outbox dispatch failures (any exception — transient or terminal).");
    private static readonly Counter<long> PoisonedCounter =
        Meter.CreateCounter<long>("outbox.rows.poisoned", unit: "{row}",
            description: "Outbox rows transitioning into the poisoned state (Attempts reached MaxAttempts).");
    public static readonly Counter<long> RetriedCounter =
        Meter.CreateCounter<long>("outbox.rows.retried", unit: "{row}",
            description: "Admin-triggered resets of poisoned outbox rows (Attempts cleared back to 0).");
    public static readonly Counter<long> DlqReplayedCounter =
        Meter.CreateCounter<long>("dlq.messages.replayed", unit: "{message}",
            description: "Dead-lettered messages resubmitted to the topic by an admin.");
    public static readonly Counter<long> DlqReplayFailedCounter =
        Meter.CreateCounter<long>("dlq.messages.replay_failed", unit: "{message}",
            description: "Admin replay attempts that failed (message abandoned, stays in DLQ).");
    public static readonly Counter<long> DiscardedCounter =
        Meter.CreateCounter<long>("outbox.rows.discarded", unit: "{row}",
            description: "Admin-triggered discards of poisoned outbox rows (marked processed, never dispatched).");

    private readonly Guid _instanceId = Guid.NewGuid();

    public async Task<int> DispatchPendingAsync(CancellationToken ct)
    {
        // Internal span so operators can see batch pacing & backlog depth
        // alongside the HTTP spans that enqueue rows. Azure.Messaging.
        // ServiceBus adds its own Producer span inside publisher.Publish*,
        // and this activity becomes the parent so the resulting trace
        // reads: outbox.dispatch_batch → outbox.dispatch_row → ServiceBus
        // Publish → (consumer) ServiceBus Process → downstream work.
        using var batchActivity = ActivitySource.StartActivity(
            "outbox.dispatch_batch", ActivityKind.Internal);

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var publisher = scope.ServiceProvider.GetRequiredService<ITrainingEventPublisher>();
        // Optional — unit test providers don't register a notifier; Program.cs
        // always registers at minimum NullAlertNotifier in production.
        var alerts = scope.ServiceProvider.GetService<IAlertNotifier>();

        var now = DateTime.UtcNow;
        var leaseUntil = now + LeaseDuration;

        var claimed = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null
                        && m.Attempts < MaxAttempts
                        && (m.ClaimedUntil == null || m.ClaimedUntil < now))
            .OrderBy(m => m.CreatedAt)
            .Take(BatchSize)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.ClaimedBy, _instanceId)
                .SetProperty(m => m.ClaimedUntil, leaseUntil), ct);

        if (claimed == 0) return 0;

        var batch = await db.OutboxMessages
            .Where(m => m.ClaimedBy == _instanceId
                        && m.ClaimedUntil == leaseUntil
                        && m.ProcessedAt == null)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

        batchActivity?.SetTag("outbox.batch.size", batch.Count);

        foreach (var row in batch)
        {
            using var rowActivity = ActivitySource.StartActivity(
                "outbox.dispatch_row", ActivityKind.Internal);
            rowActivity?.SetTag("outbox.row.id", row.Id);
            rowActivity?.SetTag("outbox.event_type", row.EventType);
            rowActivity?.SetTag("outbox.attempts", row.Attempts);

            try
            {
                switch (row.EventType)
                {
                    case nameof(TrainingAttemptCompletedEvent):
                        var evt = JsonSerializer.Deserialize<TrainingAttemptCompletedEvent>(row.Payload)
                                  ?? throw new InvalidOperationException("Outbox payload deserialized to null");
                        rowActivity?.SetTag(ObservabilityTags.AttemptId, evt.AttemptId);
                        rowActivity?.SetTag(ObservabilityTags.TrainingId, evt.TrainingId);
                        await publisher.PublishTrainingAttemptCompletedAsync(evt, ct);
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown outbox event type: {row.EventType}");
                }

                row.ProcessedAt = DateTime.UtcNow;
                row.LastError = null;
                DispatchedCounter.Add(1, new KeyValuePair<string, object?>("event_type", row.EventType));
            }
            catch (Exception ex)
            {
                rowActivity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                // Transient Service Bus faults (throttling, transient connectivity) must not
                // burn an attempt — a sustained outage would otherwise poison every row in
                // the backlog after MaxAttempts polls.
                var isTransient = ex is ServiceBusException { IsTransient: true };
                if (!isTransient) row.Attempts++;
                row.LastError = ex.Message;
                // Release the lease so another dispatcher (or the next poll) retries immediately
                // instead of waiting for the 30s lease to expire.
                row.ClaimedUntil = null;
                FailedCounter.Add(1,
                    new KeyValuePair<string, object?>("event_type", row.EventType),
                    new KeyValuePair<string, object?>("transient", isTransient));
                logger.LogWarning(ex,
                    "Outbox row {Id} failed (attempts={Attempts}/{Max}, transient={Transient})",
                    row.Id, row.Attempts, MaxAttempts, isTransient);

                // One-shot alert on the transition into poisoned state. Stable event id
                // lets log sinks (App Insights, Serilog) key alerts off this without
                // string-matching the message.
                if (!isTransient && row.Attempts == MaxAttempts)
                {
                    PoisonedCounter.Add(1, new KeyValuePair<string, object?>("event_type", row.EventType));
                    logger.LogCritical(PoisonedOutboxRowEventId, ex,
                        "Outbox row {Id} poisoned after {Attempts} attempts. EventType={EventType}",
                        row.Id, row.Attempts, row.EventType);
                    if (alerts is not null)
                        await alerts.NotifyAsync(
                        title: "Outbox row poisoned",
                        message: $"Row {row.Id} ({row.EventType}) reached {row.Attempts} failed attempts and will no longer dispatch. Inspect /admin/outbox and replay or discard.",
                        facts: new Dictionary<string, string>
                        {
                            ["Row id"] = row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            ["Event type"] = row.EventType,
                            ["Attempts"] = row.Attempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            // Redact: SQL/Service Bus exceptions can carry server names,
                            // DB names, or connection fragments in Message. Teams webhooks
                            // post to shared channels; full detail stays in the log (correlated
                            // via Row id + the LogCritical above).
                            ["Last error type"] = ex.GetType().Name,
                            ["Last error (truncated)"] = Redact(ex.Message)
                        }, ct);
                }
            }
        }

        if (batch.Count > 0)
            await db.SaveChangesAsync(ct);

        return batch.Count;
    }

    private static string Redact(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "(none)";
        const int max = 200;
        var single = message.ReplaceLineEndings(" ").Trim();
        return single.Length <= max ? single : single[..max] + "…";
    }
}

public sealed class OutboxDispatcher(
    IOutboxDispatchJob job,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("OutboxDispatcher started (poll={PollSeconds}s, batch={BatchSize}, maxAttempts={MaxAttempts})",
            PollInterval.TotalSeconds, OutboxDispatchJob.BatchSize, OutboxDispatchJob.MaxAttempts);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await job.DispatchPendingAsync(stoppingToken);
                if (processed == 0)
                    await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "OutboxDispatcher batch failed");
                await Task.Delay(PollInterval, stoppingToken);
            }
        }
    }
}
