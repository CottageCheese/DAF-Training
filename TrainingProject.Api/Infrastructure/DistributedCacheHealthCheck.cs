using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TrainingProject.Api.Infrastructure;

// Round-trips a sentinel key through IDistributedCache. Works uniformly for
// Redis, SQL Server distributed cache, and the NullDistributedCache no-op —
// the null impl returns null on Get and succeeds on Set, so we only fail if
// Set actually throws (network / backend outage).
public sealed class DistributedCacheHealthCheck(IDistributedCache cache) : IHealthCheck
{
    private const string Key = "health:ready";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.SetStringAsync(Key, "ok",
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(5) },
                cancellationToken);
            return HealthCheckResult.Healthy("Distributed cache reachable");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Distributed cache unreachable", ex);
        }
    }
}
