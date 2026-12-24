using System.Net;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;

namespace TrainingProject.AppHost.Tests;

[Trait("Category", "Aspire")]
[Collection("AppHost")]
public class AppHostSmokeTests
{
    private readonly AppHostFixture _fixture;

    public AppHostSmokeTests(AppHostFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact]
    public async Task Api_Health_ReturnsHealthy()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");

        var httpClient = _fixture.App!.CreateHttpClient("api");
        await _fixture.Notifications!
            .WaitForResourceAsync("api", KnownResourceStates.Running)
            .WaitAsync(TimeSpan.FromMinutes(5));

        var response = await httpClient.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [SkippableFact]
    public async Task Web_Root_RespondsSuccessfully()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");

        var httpClient = _fixture.App!.CreateHttpClient("web");
        await _fixture.Notifications!
            .WaitForResourceAsync("web", KnownResourceStates.Running)
            .WaitAsync(TimeSpan.FromMinutes(5));

        var response = await httpClient.GetAsync("/");

        // Anonymous root may redirect to login; either way the frontend
        // is reachable and service discovery resolved.
        ((int)response.StatusCode).Should().BeLessThan(500);
    }

    [SkippableFact]
    public async Task Admin_Root_RespondsSuccessfully()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");

        var httpClient = _fixture.App!.CreateHttpClient("admin");
        await _fixture.Notifications!
            .WaitForResourceAsync("admin", KnownResourceStates.Running)
            .WaitAsync(TimeSpan.FromMinutes(5));

        var response = await httpClient.GetAsync("/");

        ((int)response.StatusCode).Should().BeLessThan(500);
    }

    [SkippableFact]
    public async Task ServiceBus_Emulator_ReachesRunningState()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");

        await _fixture.Notifications!
            .WaitForResourceAsync("ServiceBus", KnownResourceStates.Running)
            .WaitAsync(TimeSpan.FromMinutes(5));
    }
}
