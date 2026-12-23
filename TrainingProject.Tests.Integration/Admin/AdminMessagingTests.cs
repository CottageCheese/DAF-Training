using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

public class AdminMessagingTests : IntegrationTestBase
{
    public AdminMessagingTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetStats_AsAnonymous_401()
    {
        var response = await Client.GetAsync("/api/admin/messaging/stats");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetStats_AsUser_403()
    {
        var userClient = await CreateUserClientAsync();
        var response = await userClient.GetAsync("/api/admin/messaging/stats");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task GetStats_AsAdmin_ReturnsBody_ServiceBusDisabled()
    {
        var adminClient = await CreateAdminClientAsync();

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await ClearOutboxAsync(db);
        db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            Attempts = 0
        });
        await db.SaveChangesAsync();

        var vm = await adminClient.GetFromJsonAsync<MessagingHealthViewModel>("/api/admin/messaging/stats");

        vm.Should().NotBeNull();
        vm!.ServiceBusEnabled.Should().BeFalse();
        vm.Subscriptions.Should().BeEmpty();
        vm.Outbox.Pending.Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task PeekDlq_ServiceBusDisabled_Returns503()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.GetAsync(
            "/api/admin/messaging/dlq/training-result-notification?take=5");
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task PeekDlq_UnknownSubscription_404()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.GetAsync("/api/admin/messaging/dlq/bogus?take=5");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReplayAll_ServiceBusDisabled_Returns503()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.PostAsync(
            "/api/admin/messaging/dlq/training-certificate/replay-all", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task RetryOutboxRow_ResetsPoisonedRow()
    {
        var adminClient = await CreateAdminClientAsync();

        int rowId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearOutboxAsync(db);
            var row = new OutboxMessage
            {
                EventType = nameof(TrainingAttemptCompletedEvent),
                Payload = "{}",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                Attempts = OutboxDispatchJob.MaxAttempts,
                LastError = "boom",
                ClaimedBy = Guid.NewGuid(),
                ClaimedUntil = DateTime.UtcNow.AddSeconds(30)
            };
            db.OutboxMessages.Add(row);
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        var response = await adminClient.PostAsync(
            $"/api/admin/messaging/outbox/{rowId}/retry", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var reloaded = await db.OutboxMessages.FindAsync(rowId);
            reloaded!.Attempts.Should().Be(0);
            reloaded.LastError.Should().BeNull();
            reloaded.ClaimedUntil.Should().BeNull();
            reloaded.ClaimedBy.Should().BeNull();
        }
    }

    [Fact]
    public async Task RetryOutboxRow_Missing_404()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.PostAsync(
            "/api/admin/messaging/outbox/999999/retry", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RetryOutboxRow_AlreadyProcessed_400()
    {
        var adminClient = await CreateAdminClientAsync();

        int rowId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearOutboxAsync(db);
            var row = new OutboxMessage
            {
                EventType = nameof(TrainingAttemptCompletedEvent),
                Payload = "{}",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                Attempts = 1,
                ProcessedAt = DateTime.UtcNow.AddMinutes(-5)
            };
            db.OutboxMessages.Add(row);
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        var response = await adminClient.PostAsync(
            $"/api/admin/messaging/outbox/{rowId}/retry", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task ClearOutboxAsync(ApplicationDbContext db)
    {
        var all = db.OutboxMessages.ToList();
        db.OutboxMessages.RemoveRange(all);
        await db.SaveChangesAsync();
    }
}
