using Microsoft.EntityFrameworkCore;
using TrainingProject.Domain.Data;

namespace TrainingProject.Api.Messaging;

public sealed class OutboxCleanupOptions
{
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
    public int BatchSize { get; set; } = 1000;
}

public interface IOutboxCleanupJob
{
    Task<int> PurgeAsync(CancellationToken ct);
}

public sealed class OutboxCleanupJob(
    IServiceProvider services,
    OutboxCleanupOptions options) : IOutboxCleanupJob
{
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var cutoff = DateTime.UtcNow - options.Retention;

        return await db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt < cutoff)
            .OrderBy(m => m.ProcessedAt)
            .Take(options.BatchSize)
            .ExecuteDeleteAsync(ct);
    }
}

public sealed class OutboxCleanupHostedService(
    IOutboxCleanupJob job,
    OutboxCleanupOptions options,
    ILogger<OutboxCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "OutboxCleanup started (retention={RetentionDays}d, interval={IntervalMinutes}m, batchSize={BatchSize})",
            options.Retention.TotalDays, options.Interval.TotalMinutes, options.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var total = 0;
                int deleted;
                do
                {
                    deleted = await job.PurgeAsync(stoppingToken);
                    total += deleted;
                } while (deleted == options.BatchSize && !stoppingToken.IsCancellationRequested);

                if (total > 0)
                    logger.LogInformation("OutboxCleanup deleted {Count} processed rows older than {Retention}",
                        total, options.Retention);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "OutboxCleanup pass failed");
            }

            try
            {
                await Task.Delay(options.Interval, stoppingToken);
            }
            catch (OperationCanceledException) { }
        }
    }
}
