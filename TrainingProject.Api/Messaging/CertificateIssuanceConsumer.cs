using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class CertificateIssuanceConsumer(
    ServiceBusClient client,
    IServiceScopeFactory scopeFactory,
    ILogger<CertificateIssuanceConsumer> logger,
    IOptions<MessagingConsumerOptions> options)
    : SubscriptionConsumerBase<TrainingAttemptCompletedEvent>(
        client, scopeFactory, logger,
        topicName: MessagingTopology.TopicName,
        subscriptionName: MessagingTopology.CertificateSubscription,
        options: options.Value)
{
    protected override Task ProcessAsync(IServiceProvider services, TrainingAttemptCompletedEvent evt,
        CancellationToken ct)
    {
        var processor = services.GetRequiredService<CertificateIssuanceProcessor>();
        return processor.ProcessAsync(evt, ct);
    }
}
