using Microsoft.EntityFrameworkCore;
using TrainingProject.Domain.Data;

namespace TrainingProject.Api.Audit;

public sealed class AdminAuditCleanupOptions
{
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(90);
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(6);
    public int BatchSize { get; set; } = 1000;
}

public interface IAdminAuditCleanupJob
{
    Task<int> PurgeAsync(CancellationToken ct);
}

public sealed class AdminAuditCleanupJob(
    IServiceProvider services,
    AdminAuditCleanupOptions options) : IAdminAuditCleanupJob
{
    public async Task<int> PurgeAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var cutoff = DateTime.UtcNow - options.Retention;

        return await db.AdminActionAuditLogs
            .Where(l => l.OccurredAt < cutoff)
            .OrderBy(l => l.OccurredAt)
            .Take(options.BatchSize)
            .ExecuteDeleteAsync(ct);
    }
}

public sealed class AdminAuditCleanupHostedService(
    IAdminAuditCleanupJob job,
    AdminAuditCleanupOptions options,
    ILogger<AdminAuditCleanupHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "AdminAuditCleanup started (retention={RetentionDays}d, interval={IntervalHours}h, batchSize={BatchSize})",
            options.Retention.TotalDays, options.Interval.TotalHours, options.BatchSize);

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
                    logger.LogInformation(
                        "AdminAuditCleanup deleted {Count} rows older than {Retention}",
                        total, options.Retention);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                logger.LogError(ex, "AdminAuditCleanup pass failed");
            }

            try
            {
                await Task.Delay(options.Interval, stoppingToken);
            }
            catch (OperationCanceledException) { }
        }
    }
}
