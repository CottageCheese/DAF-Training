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
        result.Data["serviceBusConfigured"].Should().Be(false);
    }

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
}
