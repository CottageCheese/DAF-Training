using System.Text.Json;
using Azure.Messaging.ServiceBus;

namespace TrainingProject.Api.Messaging;

public sealed class MessagingConsumerOptions
{
    public int MaxConcurrentCalls { get; set; } = 2;
    public int PrefetchCount { get; set; }
}

public abstract class SubscriptionConsumerBase<TEvent> : BackgroundService
    where TEvent : class
{
    private readonly ILogger _logger;
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;

    protected SubscriptionConsumerBase(
        ServiceBusClient client,
        IServiceScopeFactory scopeFactory,
        ILogger logger,
        string topicName,
        string subscriptionName,
        MessagingConsumerOptions? options = null)
    {
        _logger = logger;
        _scopeFactory = scopeFactory;
        options ??= new MessagingConsumerOptions();
        _processor = client.CreateProcessor(
            topicName,
            subscriptionName,
            new ServiceBusProcessorOptions
            {
                MaxConcurrentCalls = options.MaxConcurrentCalls,
                PrefetchCount = options.PrefetchCount
            });

        _processor.ProcessMessageAsync += HandleMessageAsync;
        _processor.ProcessErrorAsync += HandleErrorAsync;
    }

    protected abstract Task ProcessAsync(IServiceProvider services, TEvent evt, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown
        }
        // Pass CancellationToken.None: stoppingToken is already cancelled here,
        // and forwarding it would abort the graceful drain mid-stop.
        await _processor.StopProcessingAsync(CancellationToken.None);
    }

    private async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        var ct = args.CancellationToken;
        TEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<TEvent>(args.Message.Body);
            if (evt is null) throw new InvalidOperationException("Payload deserialized to null");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Invalid payload on {MessageId}; dead-lettering", args.Message.MessageId);
            await args.DeadLetterMessageAsync(args.Message, "InvalidPayload", ex.Message, ct);
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            await ProcessAsync(scope.ServiceProvider, evt, ct);
            await args.CompleteMessageAsync(args.Message, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Host shutdown mid-message. Leave the peek-lock to expire so
            // the broker redelivers after restart — Abandon with a cancelled
            // token would just throw. Logged at Information so normal
            // rolling-deploy drains don't look like alerts.
            _logger.LogInformation(
                "Shutdown mid-process for {MessageId} in {Consumer}; lock will expire for redelivery",
                args.Message.MessageId, GetType().Name);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed processing {MessageId} in {Consumer}; abandoning",
                args.Message.MessageId, GetType().Name);
            try
            {
                await args.AbandonMessageAsync(args.Message, cancellationToken: ct);
            }
            catch (Exception abandonEx)
            {
                // Abandon itself can fail (lock lost, broker closed on shutdown).
                // Let the lock expire naturally rather than bubbling into
                // ProcessErrorAsync, which would log the same message twice.
                _logger.LogWarning(abandonEx,
                    "Abandon failed for {MessageId} in {Consumer}; lock will expire",
                    args.Message.MessageId, GetType().Name);
            }
        }
    }

    private Task HandleErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception,
            "Error in {Consumer}: {ErrorSource}", GetType().Name, args.ErrorSource);
        return Task.CompletedTask;
    }
}
