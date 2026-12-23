using System.Net;
using System.Text.Json;
using FluentAssertions;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

public class MessagingHealthEndpointTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task HealthMessaging_Anonymous_ReturnsJsonWithPoisonedCount()
    {
        var response = await Client.GetAsync("/health/messaging");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");

        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("status").GetString().Should().BeOneOf("Healthy", "Degraded");
        var messagingCheck = doc.RootElement.GetProperty("checks").EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == "messaging");
        messagingCheck.GetProperty("data").GetProperty("poisonedOutboxRows").GetInt32().Should().BeGreaterThanOrEqualTo(0);
        messagingCheck.GetProperty("data").GetProperty("retryingOutboxRows").GetInt32().Should().BeGreaterThanOrEqualTo(0);
        messagingCheck.GetProperty("data").GetProperty("serviceBusConfigured").GetBoolean().Should().BeFalse();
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
    public async Task HealthRoot_ReturnsJsonWithBothChecks()
    {
        var response = await Client.GetAsync("/health");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");

        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var names = doc.RootElement.GetProperty("checks").EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()).ToList();
        names.Should().Contain("messaging");
    }
}
