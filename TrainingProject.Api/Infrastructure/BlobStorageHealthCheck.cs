using Azure.Storage.Blobs;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace TrainingProject.Api.Infrastructure;

// Readiness probe for the certificate blob container. Takes the same
// BlobContainerClient that AzureBlobCertificateStore consumes, so the probe
// always hits exactly the container the app will actually upload to —
// whichever name Certificates:ContainerName resolved to at startup. Optional
// constructor matches the rest of the stack: when no Service Bus connection
// is configured the container client isn't registered either, and the check
// reports Healthy with a note rather than failing.
//
// Uses GetProperties instead of Exists so we incur only an auth-only call,
// not a container-lookup transaction, on every probe.
public sealed class BlobStorageHealthCheck(BlobContainerClient? container = null) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var data = new Dictionary<string, object> { ["blobStorageConfigured"] = container is not null };
        if (container is null)
            return HealthCheckResult.Healthy("Blob storage disabled; certificates will not be stored", data);

        data["containerName"] = container.Name;
        try
        {
            var props = await container.GetPropertiesAsync(cancellationToken: cancellationToken);
            data["lastModified"] = props.Value.LastModified;
            return HealthCheckResult.Healthy("Blob storage reachable", data);
        }
        catch (Azure.RequestFailedException ex) when (ex.Status == 404)
        {
            return HealthCheckResult.Degraded($"Container '{container.Name}' not found (created on first upload)", data: data);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Blob storage unreachable", ex, data);
        }
    }
}
