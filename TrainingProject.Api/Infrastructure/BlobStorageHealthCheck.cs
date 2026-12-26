using Azure.Storage.Blobs;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TrainingProject.Api.Infrastructure;

// Readiness probe for the certificate blob container. Constructor-optional
// client matches the rest of the stack: when ConnectionStrings:BlobStorage is
// absent, no BlobServiceClient is registered and this check reports Healthy
// with a note rather than failing. The call is a container-existence check
// (cheap, cached auth, no listing), so safe to hit from k8s/ACA probes.
public sealed class BlobStorageHealthCheck(BlobServiceClient? client = null) : IHealthCheck
{
    private const string ContainerName = "certificates";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object> { ["blobStorageConfigured"] = client is not null };
        if (client is null)
            return HealthCheckResult.Healthy("Blob storage disabled; certificates will not be stored", data);

        try
        {
            var container = client.GetBlobContainerClient(ContainerName);
            var exists = await container.ExistsAsync(cancellationToken);
            data["containerExists"] = exists.Value;
            return exists.Value
                ? HealthCheckResult.Healthy("Blob storage reachable", data)
                : HealthCheckResult.Degraded($"Container '{ContainerName}' not found (created on first upload)", data: data);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Blob storage unreachable", ex, data);
        }
    }
}
