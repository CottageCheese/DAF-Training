using System.Text.Json;
using Azure.Messaging.ServiceBus;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Messaging;

public sealed class CertificateIssuanceConsumer : BackgroundService
{
    private const string SubscriptionName = "training-certificate";

    private readonly ILogger<CertificateIssuanceConsumer> _logger;
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;

    public CertificateIssuanceConsumer(
        ServiceBusClient client,
        IServiceScopeFactory scopeFactory,
        ILogger<CertificateIssuanceConsumer> logger)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        _processor = client.CreateProcessor(
            "training-events",
            SubscriptionName,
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
            var processor = scope.ServiceProvider.GetRequiredService<CertificateIssuanceProcessor>();
            await processor.ProcessAsync(evt, ct);
            await args.CompleteMessageAsync(args.Message, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to issue certificate for attempt {AttemptId}; abandoning for retry/DLQ",
                evt.AttemptId);
            await args.AbandonMessageAsync(args.Message);
        }
    }

    private Task HandleErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception,
            "Error in {Processor}: {ErrorSource}", nameof(CertificateIssuanceConsumer), args.ErrorSource);
        return Task.CompletedTask;
    }
}
