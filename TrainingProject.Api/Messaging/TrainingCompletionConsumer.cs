using System.Text.Json;
using Azure.Messaging.ServiceBus;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class TrainingCompletionConsumer : BackgroundService
{
    private readonly ILogger<TrainingCompletionConsumer> _logger;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ServiceBusProcessor _processor;

    public TrainingCompletionConsumer(
        ServiceBusClient client,
        IServiceScopeFactory scopeFactory,
        ILogger<TrainingCompletionConsumer> logger)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _processor = client.CreateProcessor(
            "training-events",
            "training-result-notification",
            new ServiceBusProcessorOptions { MaxConcurrentCalls = 2 });

        _processor.ProcessMessageAsync += HandleMessageAsync;
        _processor.ProcessErrorAsync += HandleErrorAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _processor.StartProcessingAsync(stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken).ContinueWith(_ => { });
        await _processor.StopProcessingAsync();
    }

    private async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        var evt = JsonSerializer.Deserialize<TrainingAttemptCompletedEvent>(args.Message.Body)!;
        var ct = args.CancellationToken;

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<TrainingCompletionProcessor>();
            await processor.ProcessAsync(evt, ct);
            await args.CompleteMessageAsync(args.Message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to write TrainingAuditLog for attempt {AttemptId}; abandoning message",
                evt.AttemptId);
            await args.AbandonMessageAsync(args.Message);
        }
    }

    private Task HandleErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception,
            "Error in {Processor}: {ErrorSource}", nameof(TrainingCompletionConsumer), args.ErrorSource);
        return Task.CompletedTask;
    }
}
