using System.Text.Json;
using Azure.Messaging.ServiceBus;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class ServiceBusTrainingEventPublisher : ITrainingEventPublisher, IAsyncDisposable
{
    private readonly ILogger<ServiceBusTrainingEventPublisher> _logger;
    private readonly ServiceBusSender _sender;

    public ServiceBusTrainingEventPublisher(ServiceBusClient client, ILogger<ServiceBusTrainingEventPublisher> logger)
    {
        _sender = client.CreateSender(MessagingTopology.TopicName);
        _logger = logger;
    }

    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
    }

    public async Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(evt);
        var message = new ServiceBusMessage(body)
        {
            ContentType = "application/json",
            Subject = nameof(TrainingAttemptCompletedEvent),
            MessageId = $"attempt-{evt.AttemptId}"
        };
        await _sender.SendMessageAsync(message, ct);
        _logger.LogInformation("Published {Event} for attempt {AttemptId}", nameof(TrainingAttemptCompletedEvent),
            evt.AttemptId);
    }
}
