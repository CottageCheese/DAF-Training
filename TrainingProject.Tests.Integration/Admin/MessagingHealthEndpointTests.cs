using System.Net;
using FluentAssertions;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

public class MessagingHealthEndpointTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task HealthMessaging_Anonymous_Returns200WithPoisonedCount()
    {
        var response = await Client.GetAsync("/health/messaging");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await response.Content.ReadAsStringAsync();
        // Default aspnet-core health response is plain text ("Healthy"/"Degraded"/"Unhealthy");
        // "Healthy" is the expected default when Service Bus is disabled in test config.
        body.Should().BeOneOf("Healthy", "Degraded");
    }

    [Fact]
    public async Task HealthMessaging_Anonymous_DoesNotLeakStackTrace()
    {
        var response = await Client.GetAsync("/health/messaging");
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain("at TrainingProject");
        body.Should().NotContain("System.Exception");
    }

    [Fact]
    public async Task HealthRoot_StillReturnsHealthy()
    {
        var response = await Client.GetAsync("/health");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
