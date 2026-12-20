using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.ServiceBus;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Tests.Messaging;

[Trait("Category", "Emulator")]
[Collection("ServiceBusEmulator")]
public class ServiceBusTrainingEventPublisherEmulatorTests : IClassFixture<ServiceBusEmulatorFixture>
{
    private readonly ServiceBusEmulatorFixture _fixture;

    public ServiceBusTrainingEventPublisherEmulatorTests(ServiceBusEmulatorFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact]
    public async Task Publish_SendsMessage_ReceivableBySubscription()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        var client = new ServiceBusClient(_fixture.ConnectionString);
        await using var _ = client.ConfigureAwait(false);
        var publisher = new ServiceBusTrainingEventPublisher(
            client, NullLogger<ServiceBusTrainingEventPublisher>.Instance);

        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = Random.Shared.Next(1_000_000, 9_999_999),
            TrainingId = 1,
            TrainingTitle = "Emulator Test",
            UserId = "u-1",
            UserDisplayName = "Alice",
            Score = 9,
            TotalQuestions = 10,
            CompletedAt = DateTime.UtcNow
        };

        await publisher.PublishTrainingAttemptCompletedAsync(evt);

        await using var receiver = client.CreateReceiver(
            "training-events", "training-result-notification");
        var received = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(15));

        received.Should().NotBeNull();
        received!.ContentType.Should().Be("application/json");
        received.Subject.Should().Be(nameof(TrainingAttemptCompletedEvent));
        received.MessageId.Should().Be($"attempt-{evt.AttemptId}");

        var decoded = JsonSerializer.Deserialize<TrainingAttemptCompletedEvent>(received.Body);
        decoded!.AttemptId.Should().Be(evt.AttemptId);
        decoded.TrainingTitle.Should().Be("Emulator Test");
        decoded.Score.Should().Be(9);

        await receiver.CompleteMessageAsync(received);
    }

    [SkippableFact]
    public async Task Publish_FansOut_ToBothSubscriptions()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        var client = new ServiceBusClient(_fixture.ConnectionString);
        await using var _ = client.ConfigureAwait(false);
        var publisher = new ServiceBusTrainingEventPublisher(
            client, NullLogger<ServiceBusTrainingEventPublisher>.Instance);

        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = Random.Shared.Next(1_000_000, 9_999_999),
            TrainingId = 2,
            TrainingTitle = "Fanout Test",
            UserId = "u-2",
            UserDisplayName = "Bob",
            Score = 10,
            TotalQuestions = 10,
            CompletedAt = DateTime.UtcNow
        };

        await publisher.PublishTrainingAttemptCompletedAsync(evt);

        var expectedId = $"attempt-{evt.AttemptId}";

        await using var r1 = client.CreateReceiver(
            "training-events", "training-result-notification");
        var m1 = await r1.ReceiveMessageAsync(TimeSpan.FromSeconds(15));
        m1.Should().NotBeNull();
        m1!.MessageId.Should().Be(expectedId);
        await r1.CompleteMessageAsync(m1);

        await using var r2 = client.CreateReceiver(
            "training-events", "training-certificate");
        var m2 = await r2.ReceiveMessageAsync(TimeSpan.FromSeconds(15));
        m2.Should().NotBeNull();
        m2!.MessageId.Should().Be(expectedId);
        await r2.CompleteMessageAsync(m2);
    }
}

public sealed class ServiceBusEmulatorFixture : IAsyncLifetime
{
    private ServiceBusContainer? _container;

    public bool Started { get; private set; }
    public string ConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("SKIP_EMULATOR_TESTS") == "1")
            return;

        var configPath = Path.Combine(
            AppContext.BaseDirectory, "Messaging", "servicebus-emulator-config.json");

        try
        {
            _container = new ServiceBusBuilder("mcr.microsoft.com/azure-messaging/servicebus-emulator:latest")
                .WithAcceptLicenseAgreement(true)
                .WithConfig(configPath)
                .Build();
            await _container.StartAsync();
            ConnectionString = _container.GetConnectionString();
            Started = true;
        }
        catch (Exception)
        {
            Started = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }
}

[CollectionDefinition("ServiceBusEmulator")]
public class ServiceBusEmulatorCollection : ICollectionFixture<ServiceBusEmulatorFixture> { }
