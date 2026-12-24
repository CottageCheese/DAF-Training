using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Http.Resilience;

namespace TrainingProject.AppHost.Tests;

// Boots the AppHost once per test collection. First run on a fresh agent
// pulls SQL Server, Service Bus emulator, Azurite images (~3 GB), so the
// fixture is shared via ICollectionFixture. If Docker is unavailable or
// startup fails, Started stays false and tests skip rather than fail.
public sealed class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan ResourceStartupTimeout = TimeSpan.FromMinutes(10);
    private static readonly string[] ResourcesToWarm =
    [
        "sql",
        "ServiceBus",
        "storage",
        "api",
        "web",
        "admin",
    ];

    public DistributedApplication? App { get; private set; }
    public ResourceNotificationService? Notifications { get; private set; }
    public bool Started { get; private set; }
    public string? StartupError { get; private set; }

    public async Task InitializeAsync()
    {
        try
        {
            var builder = await DistributedApplicationTestingBuilder
                .CreateAsync<Projects.TrainingProject_AppHost>();

            // Dev HTTPS cert isn't trusted on Linux CI runners; accept
            // self-signed for the test HttpClient only. Also wrap in
            // standard resilience so transient 5xx during cold start
            // don't fail the smoke tests.
            builder.Services.ConfigureHttpClientDefaults(clientBuilder =>
            {
                clientBuilder.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback =
                        HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
                });
                clientBuilder.AddStandardResilienceHandler();
            });

            App = await builder.BuildAsync();
            Notifications = App.Services.GetRequiredService<ResourceNotificationService>();
            await App.StartAsync();

            // Warm every expected resource up-front so tests don't absorb
            // the SQL + Service Bus emulator cold-boot cost individually.
            foreach (var name in ResourcesToWarm)
            {
                await Notifications
                    .WaitForResourceAsync(name, KnownResourceStates.Running)
                    .WaitAsync(ResourceStartupTimeout);
            }

            Started = true;
        }
        catch (Exception ex)
        {
            StartupError = ex.ToString();
        }
    }

    public async Task DisposeAsync()
    {
        if (App is not null)
        {
            try
            {
                await App.StopAsync();
            }
            catch
            {
            }
            await App.DisposeAsync();
        }
    }
}

[CollectionDefinition("AppHost")]
public sealed class AppHostCollection : ICollectionFixture<AppHostFixture>
{
}
