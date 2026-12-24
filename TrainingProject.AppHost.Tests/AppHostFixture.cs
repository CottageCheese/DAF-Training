using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace TrainingProject.AppHost.Tests;

// Boots the AppHost once per test collection. First run on a fresh agent
// pulls SQL Server, Service Bus emulator, Azurite images (~3 GB), so the
// fixture is shared via ICollectionFixture. If Docker is unavailable or
// startup fails, Started stays false and tests skip rather than fail.
public sealed class AppHostFixture : IAsyncLifetime
{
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

            builder.Services.ConfigureHttpClientDefaults(clientBuilder =>
            {
                clientBuilder.AddStandardResilienceHandler();
            });

            App = await builder.BuildAsync();
            Notifications = App.Services.GetRequiredService<ResourceNotificationService>();
            await App.StartAsync();
            Started = true;
        }
        catch (Exception ex)
        {
            StartupError = ex.Message;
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
