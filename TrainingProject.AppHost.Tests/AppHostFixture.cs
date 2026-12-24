using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
            // self-signed for the test HttpClient only. Standard resilience
            // deliberately NOT added here: its 30s TotalRequestTimeout bit
            // Api /health during cold start (DB + Service Bus health checks
            // first run). Tests use their own retry-with-backoff loop.
            builder.Services.ConfigureHttpClientDefaults(clientBuilder =>
            {
                clientBuilder.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback =
                        HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
                    // Disable auto-redirect: Api's UseHttpsRedirection returns
                    // 307 on HTTP, and chasing that through Aspire's DCP proxy
                    // can loop or stall. The smoke test only cares that the
                    // app responds, not that it serves the final page.
                    AllowAutoRedirect = false,
                });
            });

            App = await builder.BuildAsync();
            Notifications = App.Services.GetRequiredService<ResourceNotificationService>();

            // Stream every expected resource's stdout/stderr into the test
            // console so CI logs show *why* a project failed to boot. Without
            // this, Aspire swallows resource output and a dead Api just
            // manifests as /alive timing out with no clue what crashed.
            var loggerService = App.Services.GetRequiredService<ResourceLoggerService>();
            foreach (var resourceName in ResourcesToWarm)
            {
                var name = resourceName;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await foreach (var lines in loggerService.WatchAsync(name))
                        {
                            foreach (var line in lines)
                            {
                                Console.WriteLine($"[{name}] {line.Content}");
                            }
                        }
                    }
                    catch { /* harmless on shutdown */ }
                });
            }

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
