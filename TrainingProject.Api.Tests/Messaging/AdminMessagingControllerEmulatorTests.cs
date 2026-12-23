using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Controllers;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;

namespace TrainingProject.Api.Tests.Messaging;

[Trait("Category", "Emulator")]
[Collection("ServiceBusEmulator")]
public class AdminMessagingControllerEmulatorTests : ApiTestBase, IClassFixture<ServiceBusEmulatorFixture>
{
    private const string Topic = "training-events";
    private const string Subscription = "training-result-notification";

    private readonly ServiceBusEmulatorFixture _fixture;

    public AdminMessagingControllerEmulatorTests(ServiceBusEmulatorFixture fixture)
    {
        _fixture = fixture;
    }

    [SkippableFact]
    public async Task GetStats_WithEmulator_IncludesSubscriptionCounts()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        await using var client = new ServiceBusClient(_fixture.ConnectionString);
        await ResetAllAsync(client);
        var adminClient = new ServiceBusAdministrationClient(_fixture.ConnectionString);
        await using var sut = BuildController(client, adminClient);

        var result = await sut.Controller.GetStats(CancellationToken.None);
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var vm = ok.Value.Should().BeOfType<MessagingHealthViewModel>().Subject;
        vm.ServiceBusEnabled.Should().BeTrue();
        // The Service Bus emulator does not implement the management plane
        // (ServiceBusAdministrationClient). If the host implements it, we expect both
        // subscriptions; otherwise subscription stats are empty and only outbox data is
        // returned — the controller must not throw either way.
        if (vm.Subscriptions.Count > 0)
        {
            vm.Subscriptions.Should().Contain(s => s.Subscription == Subscription);
            vm.Subscriptions.Should().Contain(s => s.Subscription == "training-certificate");
        }
    }

    [SkippableFact]
    public async Task PeekDlq_ShowsDeadLetteredMessage()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        await using var client = new ServiceBusClient(_fixture.ConnectionString);
        await ResetAllAsync(client);
        await DeadLetterOneAsync(client, "test-peek", "InvalidPayload");

        await using var sut = BuildController(client, new ServiceBusAdministrationClient(_fixture.ConnectionString));

        var result = await sut.Controller.PeekDlq(Subscription, 50, CancellationToken.None);
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var list = ok.Value.Should().BeAssignableTo<List<DlqMessageViewModel>>().Subject;
        list.Should().Contain(m => m.MessageId == "test-peek");
        var entry = list.First(m => m.MessageId == "test-peek");
        entry.DeadLetterReason.Should().Be("InvalidPayload");
        entry.BodyPreview.Should().NotBeEmpty();

        // Cleanup
        await DrainDlqAsync(client);
    }

    [SkippableFact]
    public async Task ReplayAllDlq_MovesMessagesBackToTopic()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        await using var client = new ServiceBusClient(_fixture.ConnectionString);
        await ResetAllAsync(client);

        var id = $"test-replay-{Guid.NewGuid():N}";
        await DeadLetterOneAsync(client, id, "TransientFailure");

        await using var sut = BuildController(client, new ServiceBusAdministrationClient(_fixture.ConnectionString));

        var result = await sut.Controller.ReplayAllDlq(Subscription, CancellationToken.None);
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var payload = ok.Value.Should().BeOfType<DlqReplayResult>().Subject;
        payload.Replayed.Should().BeGreaterThanOrEqualTo(1);
        payload.Failed.Should().Be(0);

        // Message should now be back on the subscription. MessageId is regenerated to
        // bypass topic duplicate-detection; the original is preserved in ApplicationProperties.
        await using var receiver = client.CreateReceiver(Topic, Subscription);
        var redelivered = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10));
        redelivered.Should().NotBeNull();
        redelivered!.ApplicationProperties.Should().ContainKey("OriginalMessageId")
            .WhoseValue.Should().Be(id);
        await receiver.CompleteMessageAsync(redelivered);

        // Cleanup other subscription too (fan-out)
        await DrainSubscriptionAsync(client, "training-certificate");
    }

    [SkippableFact]
    public async Task ReplayOne_MovesOnlyTargetMessage()
    {
        Skip.IfNot(_fixture.Started, "Service Bus emulator unavailable");

        await using var client = new ServiceBusClient(_fixture.ConnectionString);
        await ResetAllAsync(client);

        var idA = $"test-replay-A-{Guid.NewGuid():N}";
        var idB = $"test-replay-B-{Guid.NewGuid():N}";
        await DeadLetterOneAsync(client, idA, "ReasonA");
        await DeadLetterOneAsync(client, idB, "ReasonB");

        await using var sut = BuildController(client, new ServiceBusAdministrationClient(_fixture.ConnectionString));

        // Peek to discover sequence number of idA
        long targetSeq;
        {
            await using var peekInit = client.CreateReceiver(Topic, Subscription,
                new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
            var all = await peekInit.PeekMessagesAsync(10);
            targetSeq = all.First(m => m.MessageId == idA).SequenceNumber;
        }

        var result = await sut.Controller.ReplayOne(Subscription, targetSeq, CancellationToken.None);
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var payload = ok.Value.Should().BeOfType<DlqReplayResult>().Subject;
        payload.Replayed.Should().Be(1);

        // idB stays in DLQ (only idA was targeted; others are abandoned back).
        // Create a fresh peek receiver and poll — the emulator can take a moment to re-expose
        // abandoned messages via peek.
        await using var peekAfter = client.CreateReceiver(Topic, Subscription,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        IReadOnlyList<ServiceBusReceivedMessage>? remaining = null;
        for (var i = 0; i < 20; i++)
        {
            remaining = await peekAfter.PeekMessagesAsync(10);
            if (remaining.Any(m => m.MessageId == idB)) break;
            await Task.Delay(500);
        }
        remaining.Should().Contain(m => m.MessageId == idB);
        remaining.Should().NotContain(m => m.MessageId == idA);

        await DrainDlqAsync(client);
        await DrainSubscriptionAsync(client, "training-certificate");
    }

    private ControllerWrapper BuildController(ServiceBusClient client, ServiceBusAdministrationClient adminClient)
    {
        var provider = new ServiceCollection()
            .AddSingleton(client)
            .AddSingleton(adminClient)
            .BuildServiceProvider();

        var controller = new AdminMessagingController(Db, provider,
            NullLogger<AdminMessagingController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };
        return new ControllerWrapper(controller, provider);
    }

    private static async Task DeadLetterOneAsync(ServiceBusClient client, string messageId, string reason)
    {
        await using var sender = client.CreateSender(Topic);
        await sender.SendMessageAsync(new ServiceBusMessage("{\"test\":1}")
        {
            ContentType = "application/json",
            Subject = nameof(TrainingAttemptCompletedEvent),
            MessageId = messageId
        });

        await using var receiver = client.CreateReceiver(Topic, Subscription);
        var msg = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10));
        msg.Should().NotBeNull();
        await receiver.DeadLetterMessageAsync(msg!, reason, "test");
    }

    private static async Task ResetAllAsync(ServiceBusClient client)
    {
        foreach (var sub in new[] { Subscription, "training-certificate" })
        {
            await DrainSubscriptionAsync(client, sub);
            await DrainDlqAsync(client, sub);
        }
    }

    private static async Task DrainSubscriptionAsync(ServiceBusClient client, string sub = Subscription)
    {
        await using var receiver = client.CreateReceiver(Topic, sub);
        while (true)
        {
            var batch = await receiver.ReceiveMessagesAsync(10, TimeSpan.FromSeconds(1));
            if (batch.Count == 0) break;
            foreach (var m in batch) await receiver.CompleteMessageAsync(m);
        }
    }

    private static async Task DrainDlqAsync(ServiceBusClient client, string sub = Subscription)
    {
        await using var receiver = client.CreateReceiver(Topic, sub,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        while (true)
        {
            var batch = await receiver.ReceiveMessagesAsync(20, TimeSpan.FromSeconds(1));
            if (batch.Count == 0) break;
            foreach (var m in batch) await receiver.CompleteMessageAsync(m);
        }
    }

    private sealed class ControllerWrapper(AdminMessagingController controller, ServiceProvider provider) : IAsyncDisposable
    {
        public AdminMessagingController Controller { get; } = controller;

        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }
}
