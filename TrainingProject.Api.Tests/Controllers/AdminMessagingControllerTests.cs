using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Controllers;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Controllers;

public class AdminMessagingControllerTests : ApiTestBase
{
    private AdminMessagingController CreateSut()
    {
        var controller = new AdminMessagingController(Db,
            NullLogger<AdminMessagingController>.Instance);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        return controller;
    }

    [Fact]
    public async Task GetStats_NoServiceBus_ReturnsOutboxOnly_ServiceBusDisabled()
    {
        var result = await CreateSut().GetStats(CancellationToken.None);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var vm = ok.Value.Should().BeOfType<MessagingHealthViewModel>().Subject;
        vm.ServiceBusEnabled.Should().BeFalse();
        vm.Subscriptions.Should().BeEmpty();
    }

    [Fact]
    public async Task GetStats_CategorisesOutboxRows()
    {
        var now = DateTime.UtcNow;
        // Pending (no claim)
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddMinutes(-10), attempts: 1));
        // Pending (expired claim)
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddMinutes(-8), attempts: 0,
            claimedUntil: now.AddSeconds(-5)));
        // Claimed active
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddMinutes(-2), attempts: 0,
            claimedUntil: now.AddSeconds(30)));
        // Poisoned
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddHours(-2), attempts: OutboxDispatchJob.MaxAttempts));
        // Processed last hour
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddMinutes(-30), attempts: 1,
            processedAt: now.AddMinutes(-20)));
        // Processed > 1h ago (excluded)
        Db.OutboxMessages.Add(MakeRow(createdAt: now.AddHours(-5), attempts: 1,
            processedAt: now.AddHours(-3)));
        await Db.SaveChangesAsync();

        var result = await CreateSut().GetStats(CancellationToken.None);

        var vm = ExtractVm(result);
        vm.Outbox.Pending.Should().Be(2);
        vm.Outbox.ClaimedActive.Should().Be(1);
        vm.Outbox.Poisoned.Should().Be(1);
        vm.Outbox.ProcessedLastHour.Should().Be(1);
        vm.Outbox.OldestUnprocessedAgeSeconds.Should().NotBeNull();
        vm.Outbox.AverageDispatchLagSeconds.Should().NotBeNull();
        vm.Outbox.PoisonedRows.Should().HaveCount(1);
        vm.Outbox.PoisonedRows[0].Attempts.Should().Be(OutboxDispatchJob.MaxAttempts);
    }

    [Fact]
    public async Task GetStats_NoRows_NullAges()
    {
        var vm = ExtractVm(await CreateSut().GetStats(CancellationToken.None));
        vm.Outbox.OldestUnprocessedAgeSeconds.Should().BeNull();
        vm.Outbox.AverageDispatchLagSeconds.Should().BeNull();
    }

    [Fact]
    public async Task PeekDlq_UnknownSubscription_NotFound()
    {
        var result = await CreateSut().PeekDlq("does-not-exist", 10, CancellationToken.None);
        result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task PeekDlq_NoServiceBusClient_503()
    {
        var result = await CreateSut().PeekDlq("training-result-notification", 10, CancellationToken.None);
        result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task ReplayAllDlq_UnknownSubscription_NotFound()
    {
        var result = await CreateSut().ReplayAllDlq("does-not-exist", CancellationToken.None);
        result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task ReplayAllDlq_NoServiceBusClient_503()
    {
        var result = await CreateSut().ReplayAllDlq("training-certificate", CancellationToken.None);
        result.Should().BeOfType<ObjectResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task ReplayOne_UnknownSubscription_NotFound()
    {
        var result = await CreateSut().ReplayOne("bogus", 42, CancellationToken.None);
        result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task RetryOutboxRow_ResetsFields()
    {
        var row = MakeRow(createdAt: DateTime.UtcNow.AddHours(-2),
            attempts: OutboxDispatchJob.MaxAttempts);
        row.LastError = "boom";
        row.ClaimedBy = Guid.NewGuid();
        row.ClaimedUntil = DateTime.UtcNow.AddSeconds(30);
        Db.OutboxMessages.Add(row);
        await Db.SaveChangesAsync();

        var result = await CreateSut().RetryOutboxRow(row.Id, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        var reloaded = await Db.OutboxMessages.FindAsync(row.Id);
        reloaded!.Attempts.Should().Be(0);
        reloaded.LastError.Should().BeNull();
        reloaded.ClaimedBy.Should().BeNull();
        reloaded.ClaimedUntil.Should().BeNull();
    }

    [Fact]
    public async Task RetryOutboxRow_Missing_NotFound()
    {
        var result = await CreateSut().RetryOutboxRow(99999, CancellationToken.None);
        result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task RetryOutboxRow_AlreadyProcessed_BadRequest()
    {
        var row = MakeRow(createdAt: DateTime.UtcNow.AddHours(-1),
            attempts: 1, processedAt: DateTime.UtcNow.AddMinutes(-10));
        Db.OutboxMessages.Add(row);
        await Db.SaveChangesAsync();

        var result = await CreateSut().RetryOutboxRow(row.Id, CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task DiscardOutboxRow_MarksProcessed_WhenPoisoned()
    {
        var row = MakeRow(createdAt: DateTime.UtcNow.AddHours(-2),
            attempts: OutboxDispatchJob.MaxAttempts);
        row.LastError = "boom";
        Db.OutboxMessages.Add(row);
        await Db.SaveChangesAsync();

        var result = await CreateSut().DiscardOutboxRow(row.Id, CancellationToken.None);

        result.Should().BeOfType<NoContentResult>();
        var reloaded = await Db.OutboxMessages.FindAsync(row.Id);
        reloaded!.ProcessedAt.Should().NotBeNull();
        reloaded.LastError.Should().StartWith("DISCARDED by admin");
        reloaded.ClaimedBy.Should().BeNull();
        reloaded.ClaimedUntil.Should().BeNull();
    }

    [Fact]
    public async Task DiscardOutboxRow_NotPoisoned_BadRequest()
    {
        var row = MakeRow(createdAt: DateTime.UtcNow.AddMinutes(-1), attempts: 1);
        Db.OutboxMessages.Add(row);
        await Db.SaveChangesAsync();

        var result = await CreateSut().DiscardOutboxRow(row.Id, CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task DiscardOutboxRow_AlreadyProcessed_BadRequest()
    {
        var row = MakeRow(createdAt: DateTime.UtcNow.AddHours(-1),
            attempts: OutboxDispatchJob.MaxAttempts, processedAt: DateTime.UtcNow);
        Db.OutboxMessages.Add(row);
        await Db.SaveChangesAsync();

        var result = await CreateSut().DiscardOutboxRow(row.Id, CancellationToken.None);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task DiscardOutboxRow_Missing_NotFound()
    {
        var result = await CreateSut().DiscardOutboxRow(99999, CancellationToken.None);
        result.Should().BeOfType<NotFoundResult>();
    }

    private static OutboxMessage MakeRow(
        DateTime createdAt,
        int attempts,
        DateTime? claimedUntil = null,
        DateTime? processedAt = null) => new()
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = createdAt,
            Attempts = attempts,
            ClaimedUntil = claimedUntil,
            ProcessedAt = processedAt
        };

    private static MessagingHealthViewModel ExtractVm(IActionResult result)
    {
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        return ok.Value.Should().BeOfType<MessagingHealthViewModel>().Subject;
    }
}
