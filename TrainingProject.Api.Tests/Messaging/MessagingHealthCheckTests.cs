using Microsoft.Extensions.Diagnostics.HealthChecks;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

public class MessagingHealthCheckTests : ApiTestBase
{
    private static HealthCheckContext Context => new()
    {
        Registration = new HealthCheckRegistration("messaging", _ => null!, null, null)
    };

    [Fact]
    public async Task Healthy_WhenServiceBusDisabled_AndNoPoisonedRows()
    {
        var sut = new MessagingHealthCheck(Db, adminClient: null);
        var result = await sut.CheckHealthAsync(Context);
        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["poisonedOutboxRows"].Should().Be(0);
        result.Data["retryingOutboxRows"].Should().Be(0);
        result.Data["serviceBusConfigured"].Should().Be(false);
    }

    [Fact]
    public async Task Healthy_ReportsRetryingCount_WhenServiceBusDisabled()
    {
        Db.OutboxMessages.Add(Retrying());
        Db.OutboxMessages.Add(Retrying());
        Db.OutboxMessages.Add(Poisoned()); // poisoned excluded from retrying count
        await Db.SaveChangesAsync();

        var sut = new MessagingHealthCheck(Db, adminClient: null);
        var result = await sut.CheckHealthAsync(Context);
        result.Data["retryingOutboxRows"].Should().Be(2);
        result.Data["poisonedOutboxRows"].Should().Be(1);
    }

    private static OutboxMessage Retrying() => new()
    {
        EventType = nameof(TrainingAttemptCompletedEvent),
        Payload = "{}",
        CreatedAt = DateTime.UtcNow.AddMinutes(-5),
        Attempts = 1,
        LastError = "transient"
    };

    [Fact]
    public async Task Healthy_ReportsPoisonedCount_WhenServiceBusDisabled()
    {
        // Service Bus off takes precedence — still Healthy, but count is surfaced in Data
        // so operators running outbox-only can still see poisoned rows via /health/messaging.
        Db.OutboxMessages.Add(Poisoned());
        await Db.SaveChangesAsync();

        var sut = new MessagingHealthCheck(Db, adminClient: null);
        var result = await sut.CheckHealthAsync(Context);
        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["poisonedOutboxRows"].Should().Be(1);
    }

    private static OutboxMessage Poisoned() => new()
    {
        EventType = nameof(TrainingAttemptCompletedEvent),
        Payload = "{}",
        CreatedAt = DateTime.UtcNow.AddHours(-1),
        Attempts = OutboxDispatchJob.MaxAttempts,
        LastError = "boom"
    };

    [Fact]
    public async Task Retrying_ExcludesAttemptsZero_AndAttemptsAtMax()
    {
        // Attempts == 0 is never-tried (pending), not retrying.
        // Attempts == MaxAttempts is poisoned, not retrying.
        // Processed rows (ProcessedAt != null) also excluded regardless of attempts.
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            Attempts = 0 // pending, never tried
        });
        Db.OutboxMessages.Add(Poisoned()); // Attempts == MaxAttempts
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            Attempts = 3,
            ProcessedAt = DateTime.UtcNow.AddMinutes(-5) // succeeded eventually
        });
        Db.OutboxMessages.Add(Retrying()); // the only one that counts
        await Db.SaveChangesAsync();

        var sut = new MessagingHealthCheck(Db, adminClient: null);
        var result = await sut.CheckHealthAsync(Context);
        result.Data["retryingOutboxRows"].Should().Be(1);
        result.Data["poisonedOutboxRows"].Should().Be(1);
    }

    [Fact]
    public async Task Retrying_IncludesBoundary_AttemptsOne_AndMaxMinusOne()
    {
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-2),
            Attempts = 1
        });
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-2),
            Attempts = OutboxDispatchJob.MaxAttempts - 1
        });
        await Db.SaveChangesAsync();

        var sut = new MessagingHealthCheck(Db, adminClient: null);
        var result = await sut.CheckHealthAsync(Context);
        result.Data["retryingOutboxRows"].Should().Be(2);
    }
}
