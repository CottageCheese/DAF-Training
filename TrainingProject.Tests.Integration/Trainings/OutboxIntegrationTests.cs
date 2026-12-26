using System.Collections.Concurrent;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Services;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Trainings;

public sealed class OutboxTestFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly SqliteConnection _connection =
        new($"Data Source=OutboxTestDb_{Guid.NewGuid():N};Mode=Memory;Cache=Shared");

    public CapturingPublisher Publisher { get; } = new();
    public TestSeedContext Seed { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.EnsureCreatedAsync();
        Seed = await TestDatabaseSeeder.SeedAsync(scope.ServiceProvider);
    }

    public new async Task DisposeAsync()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddJsonFile("appsettings.Test.json", false, false);
        });

        builder.ConfigureServices(services =>
        {
            var efDescriptors = services.Where(d =>
                d.ServiceType.FullName is not null &&
                (d.ServiceType.FullName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                 || d.ServiceType == typeof(ApplicationDbContext)
                 || d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>)
                 || d.ServiceType == typeof(DbContextOptions))).ToList();
            foreach (var d in efDescriptors) services.Remove(d);

            services.AddSingleton(_connection);
            services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));

            // Swap Null wiring for the real outbox + capturing publisher + dispatch job.
            // Dispatch job is invoked directly from the test; no hosted service runs to avoid
            // racing SQLite connection init.
            services.RemoveAll<IOutbox>();
            services.RemoveAll<ITrainingEventPublisher>();
            services.AddScoped<IOutbox, DbOutbox>();
            services.AddSingleton(Publisher);
            services.AddSingleton<ITrainingEventPublisher>(sp => sp.GetRequiredService<CapturingPublisher>());
            services.AddSingleton<IOutboxDispatchJob, OutboxDispatchJob>();
        });

        builder.UseEnvironment("Testing");
    }
}

public sealed class CapturingPublisher : ITrainingEventPublisher
{
    public ConcurrentBag<TrainingAttemptCompletedEvent> Events { get; } = new();

    public Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
    {
        Events.Add(evt);
        return Task.CompletedTask;
    }
}

public class OutboxIntegrationTests : IClassFixture<OutboxTestFactory>, IAsyncLifetime
{
    private readonly OutboxTestFactory _factory;

    public OutboxIntegrationTests(OutboxTestFactory factory) => _factory = factory;

    public Task InitializeAsync() => Task.CompletedTask;
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<HttpClient> CreateFreshUserClientAsync()
    {
        var baseClient = _factory.CreateClient();
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var register = new RegisterRequest
        {
            Email = $"u-{suffix}@test.local",
            Password = "Password123!",
            DisplayName = $"User-{suffix}"
        };
        var resp = await baseClient.PostAsJsonAsync("/api/auth/register", register);
        resp.EnsureSuccessStatusCode();
        var tokens = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens!.AccessToken);
        return client;
    }

    [Fact]
    public async Task SubmitAttempt_WritesOutboxRow_ThenDispatcherPublishes()
    {
        var client = await CreateFreshUserClientAsync();
        var start = await client.PostAsync($"/api/trainings/{_factory.Seed.PublishedTrainingId}/start", null);
        start.EnsureSuccessStatusCode();
        var model = await start.Content.ReadFromJsonAsync<TakeTrainingViewModel>();
        var attemptId = model!.AttemptId;

        var selections = _factory.Seed.QuestionIds
            .Zip(_factory.Seed.CorrectAnswerIds, (q, a) => new { questionId = q, selectedAnswerId = a })
            .ToList();
        var submit = await client.PostAsJsonAsync($"/api/trainings/attempts/{attemptId}/submit", selections);
        submit.EnsureSuccessStatusCode();

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.EventType == nameof(TrainingAttemptCompletedEvent));
        row.Payload.Should().Contain($"\"AttemptId\":{attemptId}");

        var job = _factory.Services.GetRequiredService<IOutboxDispatchJob>();
        var processedCount = await job.DispatchPendingAsync(CancellationToken.None);
        processedCount.Should().Be(1);

        _factory.Publisher.Events.Should().ContainSingle(e => e.AttemptId == attemptId);

        var processed = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == row.Id);
        processed.ProcessedAt.Should().NotBeNull();
        processed.Attempts.Should().Be(0);
    }
}
