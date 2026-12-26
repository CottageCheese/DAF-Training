using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TrainingProject.Api.Infrastructure;

// Round-trips a sentinel key through IDistributedCache. The NullDistributedCache
// no-op silently succeeds on Set and returns null on Get, which would misreport
// as "cache reachable" — a Get-after-Set probe detects it and surfaces the
// disabled state instead, matching the soft-fail convention used by the Blob
// and Messaging health checks.
public sealed class DistributedCacheHealthCheck(IDistributedCache cache) : IHealthCheck
{
    private const string Key = "health:ready";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object> { ["implementation"] = cache.GetType().Name };
        try
        {
            await cache.SetStringAsync(Key, "ok",
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5) },
                cancellationToken);
            var echoed = await cache.GetStringAsync(Key, cancellationToken);
            if (echoed is null)
                return HealthCheckResult.Healthy("Distributed cache disabled (no-op implementation)", data);

            return HealthCheckResult.Healthy("Distributed cache reachable", data);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Distributed cache unreachable", ex, data);
        }
    }
}
