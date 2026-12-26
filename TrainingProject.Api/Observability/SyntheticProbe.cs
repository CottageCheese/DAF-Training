using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace TrainingProject.Api.Observability;

public sealed class SyntheticProbeOptions
{
    public bool Enabled { get; set; }
    // 300s default — Service Bus admin API (TopicExists in MessagingHealthCheck)
    // is quota-limited to ~100 ops/min/namespace across all admin calls, so a
    // 60s cadence multiplied across instances can starve legitimate admin ops.
    // Operators running single-instance can lower this per environment.
    public int IntervalSeconds { get; set; } = 300;
    // Opt-in to probe the messaging check; off by default to protect the
    // SB admin quota in multi-instance deployments. When off, the probe runs
    // only the DB + Blob + Cache checks.
    public bool IncludeMessaging { get; set; }
}

// In-process synthetic probe. Runs the registered readiness health checks on
// a fixed interval and emits a counter + latency histogram per execution.
// Separate from external uptime monitors (StatusCake, Azure Availability
// Tests) — this fires even when no external traffic hits the instance, so a
// silent SB/Blob regression surfaces as a time-series dip before a real user
// sees a 503. Disabled by default; opt in per environment.
public sealed class SyntheticProbe(
    IServiceProvider services,
    IOptions<SyntheticProbeOptions> options,
    ILogger<SyntheticProbe> logger) : BackgroundService
{
    public const string MeterName = "TrainingProject.Api.Synthetic";
    private static readonly Meter Meter = new(MeterName, "1.0.0");
    private static readonly Counter<long> ProbeResults =
        Meter.CreateCounter<long>("synthetic.probe.result", unit: "{probe}",
            description: "Synthetic readiness probe executions, tagged by outcome.");
    private static readonly Histogram<double> ProbeDuration =
        Meter.CreateHistogram<double>("synthetic.probe.duration", unit: "ms",
            description: "Wall-clock duration of each synthetic readiness probe run.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var opt = options.Value;
        if (!opt.Enabled)
        {
            logger.LogInformation("SyntheticProbe disabled (Observability:SyntheticProbe:Enabled=false)");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, opt.IntervalSeconds));
        logger.LogInformation("SyntheticProbe started (interval={IntervalSeconds}s)", interval.TotalSeconds);

        // First tick after a brief delay so startup (migrations, seed) can
        // settle — probing at t=0 would false-positive during cold starts.
        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "SyntheticProbe tick failed");
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var hcs = scope.ServiceProvider.GetRequiredService<HealthCheckService>();
        var includeMessaging = options.Value.IncludeMessaging;

        var start = Stopwatch.GetTimestamp();
        var report = await hcs.CheckHealthAsync(
            r => r.Tags.Contains("ready") && (includeMessaging || !r.Tags.Contains("messaging")),
            ct);
        var elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        ProbeResults.Add(1, new KeyValuePair<string, object?>("outcome", report.Status.ToString()));
        ProbeDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("outcome", report.Status.ToString()));

        if (report.Status != HealthStatus.Healthy)
        {
            logger.LogWarning(
                "SyntheticProbe reported {Status} in {ElapsedMs:F1}ms; failing checks: {Failing}",
                report.Status, elapsedMs,
                string.Join(",", report.Entries
                    .Where(e => e.Value.Status != HealthStatus.Healthy)
                    .Select(e => $"{e.Key}={e.Value.Status}")));
        }
    }
}
