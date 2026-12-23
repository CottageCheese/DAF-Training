using Azure.Messaging.ServiceBus.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TrainingProject.Domain.Data;

namespace TrainingProject.Api.Messaging;

public sealed class MessagingHealthCheck(
    ApplicationDbContext db,
    ServiceBusAdministrationClient? adminClient = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object>();

        var poisoned = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null
                             && m.Attempts >= OutboxDispatchJob.MaxAttempts, cancellationToken);
        var retrying = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null
                             && m.Attempts > 0
                             && m.Attempts < OutboxDispatchJob.MaxAttempts, cancellationToken);
        data["poisonedOutboxRows"] = poisoned;
        data["retryingOutboxRows"] = retrying;
        data["serviceBusConfigured"] = adminClient is not null;

        if (adminClient is null)
            return HealthCheckResult.Healthy("Service Bus disabled; outbox-only mode", data);

        try
        {
            var exists = await adminClient.TopicExistsAsync(MessagingTopology.TopicName, cancellationToken);
            data["topicExists"] = exists.Value;
            if (!exists.Value)
                return HealthCheckResult.Unhealthy($"Topic {MessagingTopology.TopicName} not found", data: data);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Service Bus unreachable", ex, data);
        }

        if (poisoned > 0)
            return HealthCheckResult.Degraded($"{poisoned} poisoned outbox row(s)", data: data);

        return HealthCheckResult.Healthy("Messaging OK", data);
    }
}
