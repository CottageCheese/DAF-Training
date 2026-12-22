using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class TrainingCompletionConsumer(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    ILogger<TrainingCompletionConsumer> logger)
    : SubscriptionConsumerBase<TrainingAttemptCompletedEvent>(
        client, scopeFactory, logger,
        topicName: "training-events",
        subscriptionName: "training-result-notification")
{
    protected override Task ProcessAsync(IServiceProvider services, TrainingAttemptCompletedEvent evt,
        CancellationToken ct)
    {
        var processor = services.GetRequiredService<TrainingCompletionProcessor>();
        return processor.ProcessAsync(evt, ct);
    }
}
