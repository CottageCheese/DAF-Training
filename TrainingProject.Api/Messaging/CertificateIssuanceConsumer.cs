using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class CertificateIssuanceConsumer(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    ILogger<CertificateIssuanceConsumer> logger)
    : SubscriptionConsumerBase<TrainingAttemptCompletedEvent>(
        client, scopeFactory, logger,
        topicName: MessagingTopology.TopicName,
        subscriptionName: MessagingTopology.CertificateSubscription)
{
    protected override Task ProcessAsync(IServiceProvider services, TrainingAttemptCompletedEvent evt,
        CancellationToken ct)
    {
        var processor = services.GetRequiredService<CertificateIssuanceProcessor>();
        return processor.ProcessAsync(evt, ct);
    }
}
