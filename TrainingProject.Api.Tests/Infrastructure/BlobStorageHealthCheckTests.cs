using Azure.Storage.Blobs;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TrainingProject.Api.Infrastructure;

namespace TrainingProject.Api.Tests.Infrastructure;

public class BlobStorageHealthCheckTests
{
    [Fact]
    public async Task NullContainer_ReportsHealthyWithDisabledNote()
    {
        var check = new BlobStorageHealthCheck(container: null);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Description.Should().Contain("disabled");
        result.Data["blobStorageConfigured"].Should().Be(false);
    }

    [Fact]
    public async Task UnreachableContainer_ReportsUnhealthy()
    {
        // Azurite endpoint that will refuse the connection — exercises the
        // catch-all branch without needing a live container.
        // Anonymous BlobContainerClient aimed at a port with no listener.
        // GetPropertiesAsync is the probe's call; it surfaces the socket
        // failure as the Unhealthy branch regardless of auth.
        var container = new BlobContainerClient(new Uri("http://127.0.0.1:1/devstoreaccount1/certs"));

        var check = new BlobStorageHealthCheck(container);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Data["containerName"].Should().Be("certs");
    }
}
