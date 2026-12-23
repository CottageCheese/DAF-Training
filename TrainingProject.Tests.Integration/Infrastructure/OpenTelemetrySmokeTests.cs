using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace TrainingProject.Tests.Integration.Infrastructure;

public class OpenTelemetrySmokeTests : IntegrationTestBase
{
    public OpenTelemetrySmokeTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public void MeterProvider_IsRegistered()
    {
        var provider = Factory.Services.GetService<MeterProvider>();
        provider.Should().NotBeNull("the OTel metrics pipeline must always be wired so dotnet-counters can observe meters in-process");
    }

    [Fact]
    public void TracerProvider_IsRegistered()
    {
        var provider = Factory.Services.GetService<TracerProvider>();
        provider.Should().NotBeNull();
    }
}
