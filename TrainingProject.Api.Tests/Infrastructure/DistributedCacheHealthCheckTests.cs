using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using TrainingProject.Api.Infrastructure;

namespace TrainingProject.Api.Tests.Infrastructure;

public class DistributedCacheHealthCheckTests
{
    [Fact]
    public async Task MemoryDistributedCache_RoundTripsAndReportsReachable()
    {
        IDistributedCache cache = new MemoryDistributedCache(
            Options.Create(new MemoryDistributedCacheOptions()));

        var result = await new DistributedCacheHealthCheck(cache).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Description.Should().Contain("reachable");
    }

    [Fact]
    public async Task NullDistributedCache_DetectedAsDisabled()
    {
        var result = await new DistributedCacheHealthCheck(new NoOpCache())
            .CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Description.Should().Contain("disabled");
    }

    [Fact]
    public async Task ThrowingCache_ReportsUnhealthy()
    {
        var result = await new DistributedCacheHealthCheck(new ThrowingCache())
            .CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }

    private sealed class NoOpCache : IDistributedCache
    {
        public byte[]? Get(string key) => null;
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => Task.FromResult<byte[]?>(null);
        public void Refresh(string key) { }
        public Task RefreshAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Remove(string key) { }
        public Task RemoveAsync(string key, CancellationToken token = default) => Task.CompletedTask;
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { }
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => Task.CompletedTask;
    }

    private sealed class ThrowingCache : IDistributedCache
    {
        public byte[]? Get(string key) => throw new InvalidOperationException("boom");
        public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("boom");
        public void Refresh(string key) => throw new InvalidOperationException("boom");
        public Task RefreshAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("boom");
        public void Remove(string key) => throw new InvalidOperationException("boom");
        public Task RemoveAsync(string key, CancellationToken token = default) => throw new InvalidOperationException("boom");
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw new InvalidOperationException("boom");
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw new InvalidOperationException("boom");
    }
}
