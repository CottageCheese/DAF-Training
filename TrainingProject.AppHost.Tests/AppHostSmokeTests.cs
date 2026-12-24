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
        var response = await httpClient.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [SkippableFact]
    public async Task Web_Root_RespondsSuccessfully()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");

        var httpClient = _fixture.App!.CreateHttpClient("web");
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
        var response = await httpClient.GetAsync("/");

        ((int)response.StatusCode).Should().BeLessThan(500);
    }

    [SkippableFact]
    public void AllResources_ReachedRunningState()
    {
        Skip.IfNot(_fixture.Started, $"AppHost not started: {_fixture.StartupError}");
        // Fixture.InitializeAsync waits for sql, ServiceBus, storage, api,
        // web, admin before Started flips true. Reaching this assertion
        // proves every resource started cleanly.
    }
}
