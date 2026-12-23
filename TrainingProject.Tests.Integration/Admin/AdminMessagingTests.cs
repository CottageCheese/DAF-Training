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

    [Fact]
    public async Task RetryOutboxRow_WritesAuditLog()
    {
        var adminClient = await CreateAdminClientAsync();

        int rowId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearOutboxAsync(db);
            await ClearAdminAuditAsync(db);
            var row = new OutboxMessage
            {
                EventType = nameof(TrainingAttemptCompletedEvent),
                Payload = "{}",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                Attempts = OutboxDispatchJob.MaxAttempts,
                LastError = "boom"
            };
            db.OutboxMessages.Add(row);
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        var response = await adminClient.PostAsync(
            $"/api/admin/messaging/outbox/{rowId}/retry", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var scope2 = Factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var audit = db2.AdminActionAuditLogs
            .Where(a => a.Action == "OutboxRetry" && a.Target == $"row:{rowId}")
            .ToList();
        audit.Should().HaveCount(1);
        audit[0].Success.Should().BeTrue();
        audit[0].UserName.Should().NotBeNullOrEmpty();
        audit[0].Notes.Should().Contain("priorAttempts");
    }

    [Fact]
    public async Task ReplayAll_ServiceBusDisabled_DoesNotWriteAudit()
    {
        // 503 short-circuit before audit write — confirms audit isn't logged for noop failures.
        var adminClient = await CreateAdminClientAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearAdminAuditAsync(db);
        }

        var response = await adminClient.PostAsync(
            "/api/admin/messaging/dlq/training-certificate/replay-all", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        using var scope2 = Factory.Services.CreateScope();
        var db2 = scope2.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db2.AdminActionAuditLogs.Any(a => a.Action == "DlqReplayAll").Should().BeFalse();
    }

    [Fact]
    public async Task GetAdminActionAuditLog_AsAdmin_ReturnsRecentFirst()
    {
        var adminClient = await CreateAdminClientAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearAdminAuditAsync(db);
            db.AdminActionAuditLogs.Add(new AdminActionAuditLog
            {
                UserId = "u1",
                UserName = "u1@test",
                Action = "OutboxRetry",
                Target = "row:1",
                OccurredAt = DateTime.UtcNow.AddMinutes(-10),
                Success = true,
                Notes = "old"
            });
            db.AdminActionAuditLogs.Add(new AdminActionAuditLog
            {
                UserId = "u2",
                UserName = "u2@test",
                Action = "DlqReplayAll",
                Target = "training-result-notification",
                OccurredAt = DateTime.UtcNow,
                Success = true,
                Notes = "new"
            });
            await db.SaveChangesAsync();
        }

        var entries = await adminClient.GetFromJsonAsync<List<AdminActionAuditViewModel>>(
            "/api/admin/audit/admin-actions?take=10");

        entries.Should().NotBeNull();
        entries!.Should().HaveCountGreaterThanOrEqualTo(2);
        entries[0].Notes.Should().Be("new");
    }

    [Fact]
    public async Task GetAdminActionAuditLog_EmitsXTotalCount_AndHonoursSkip()
    {
        var adminClient = await CreateAdminClientAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearAdminAuditAsync(db);
            // Seed 5 rows, most recent last — "idx:4" is newest.
            for (var i = 0; i < 5; i++)
            {
                db.AdminActionAuditLogs.Add(new AdminActionAuditLog
                {
                    UserId = $"u{i}",
                    UserName = $"u{i}@test",
                    Action = "OutboxRetry",
                    Target = $"idx:{i}",
                    OccurredAt = DateTime.UtcNow.AddMinutes(-i),
                    Success = true,
                    Notes = $"n{i}"
                });
            }
            await db.SaveChangesAsync();
        }

        // Page 1: skip=0, take=2 → newest two (idx:0, idx:1), X-Total-Count=5.
        var page1 = await adminClient.GetAsync("/api/admin/audit/admin-actions?skip=0&take=2");
        page1.StatusCode.Should().Be(HttpStatusCode.OK);
        page1.Headers.TryGetValues("X-Total-Count", out var totalValues).Should().BeTrue();
        totalValues!.First().Should().Be("5");
        var items1 = await page1.Content.ReadFromJsonAsync<List<AdminActionAuditViewModel>>();
        items1!.Should().HaveCount(2);
        items1[0].Target.Should().Be("idx:0");
        items1[1].Target.Should().Be("idx:1");

        // Page 2: skip=2, take=2 → idx:2, idx:3.
        var page2 = await adminClient.GetAsync("/api/admin/audit/admin-actions?skip=2&take=2");
        var items2 = await page2.Content.ReadFromJsonAsync<List<AdminActionAuditViewModel>>();
        items2!.Select(x => x.Target).Should().Equal("idx:2", "idx:3");

        // Skip past the end: empty list, total still reported.
        var tail = await adminClient.GetAsync("/api/admin/audit/admin-actions?skip=100&take=2");
        tail.Headers.GetValues("X-Total-Count").First().Should().Be("5");
        var itemsTail = await tail.Content.ReadFromJsonAsync<List<AdminActionAuditViewModel>>();
        itemsTail!.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTrainingAuditLog_EmitsXTotalCount_AndHonoursSkip()
    {
        var adminClient = await CreateAdminClientAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearTrainingAuditAsync(db);
            for (var i = 0; i < 5; i++)
            {
                db.TrainingAuditLogs.Add(new TrainingAuditLog
                {
                    AttemptId = i + 1,
                    TrainingId = 1,
                    TrainingTitle = $"T-{i}",
                    UserId = $"u{i}",
                    UserDisplayName = $"u{i}@test",
                    Score = i,
                    TotalQuestions = 10,
                    Percentage = i * 10,
                    Passed = i >= 5,
                    CompletedAt = DateTime.UtcNow.AddMinutes(-i),
                    RecordedAt = DateTime.UtcNow.AddMinutes(-i)
                });
            }
            await db.SaveChangesAsync();
        }

        var page1 = await adminClient.GetAsync("/api/admin/audit/training?skip=0&take=2");
        page1.StatusCode.Should().Be(HttpStatusCode.OK);
        page1.Headers.TryGetValues("X-Total-Count", out var totalValues).Should().BeTrue();
        totalValues!.First().Should().Be("5");
        var items1 = await page1.Content.ReadFromJsonAsync<List<TrainingAuditLogViewModel>>();
        items1!.Should().HaveCount(2);
        items1[0].TrainingTitle.Should().Be("T-0");
        items1[1].TrainingTitle.Should().Be("T-1");

        var page2 = await adminClient.GetAsync("/api/admin/audit/training?skip=2&take=2");
        var items2 = await page2.Content.ReadFromJsonAsync<List<TrainingAuditLogViewModel>>();
        items2!.Select(x => x.TrainingTitle).Should().Equal("T-2", "T-3");

        var tail = await adminClient.GetAsync("/api/admin/audit/training?skip=100&take=2");
        tail.Headers.GetValues("X-Total-Count").First().Should().Be("5");
        var itemsTail = await tail.Content.ReadFromJsonAsync<List<TrainingAuditLogViewModel>>();
        itemsTail!.Should().BeEmpty();
    }

    [Fact]
    public async Task GetTrainingAuditLog_SkipClampsAtZero()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.GetAsync("/api/admin/audit/training?skip=-50&take=1");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetAdminActionAuditLog_SkipClampsAtZero()
    {
        var adminClient = await CreateAdminClientAsync();

        // Negative skip must be clamped to 0 (same shape as the default call).
        var response = await adminClient.GetAsync("/api/admin/audit/admin-actions?skip=-50&take=1");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetAdminActionAuditLog_AsAnonymous_401()
    {
        var response = await Client.GetAsync("/api/admin/audit/admin-actions");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetAdminActionAuditLog_AsUser_403()
    {
        var userClient = await CreateUserClientAsync();
        var response = await userClient.GetAsync("/api/admin/audit/admin-actions");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DiscardOutboxRow_MarksProcessed_AndWritesAudit()
    {
        var adminClient = await CreateAdminClientAsync();

        int rowId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await ClearOutboxAsync(db);
            await ClearAdminAuditAsync(db);
            var row = new OutboxMessage
            {
                EventType = nameof(TrainingAttemptCompletedEvent),
                Payload = "{}",
                CreatedAt = DateTime.UtcNow.AddHours(-2),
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
            $"/api/admin/messaging/outbox/{rowId}/discard", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var reloaded = await db.OutboxMessages.FindAsync(rowId);
            reloaded!.ProcessedAt.Should().NotBeNull();
            reloaded.LastError.Should().StartWith("DISCARDED by admin");
            reloaded.ClaimedBy.Should().BeNull();
            reloaded.ClaimedUntil.Should().BeNull();

            var audit = db.AdminActionAuditLogs
                .Where(a => a.Action == "OutboxDiscard" && a.Target == $"row:{rowId}")
                .ToList();
            audit.Should().HaveCount(1);
            audit[0].Success.Should().BeTrue();
            audit[0].Notes.Should().Contain(nameof(TrainingAttemptCompletedEvent));
        }
    }

    [Fact]
    public async Task DiscardOutboxRow_NotPoisoned_400()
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
                CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                Attempts = 1,
                LastError = "transient"
            };
            db.OutboxMessages.Add(row);
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        var response = await adminClient.PostAsync(
            $"/api/admin/messaging/outbox/{rowId}/discard", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DiscardOutboxRow_AlreadyProcessed_400()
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
                ProcessedAt = DateTime.UtcNow
            };
            db.OutboxMessages.Add(row);
            await db.SaveChangesAsync();
            rowId = row.Id;
        }

        var response = await adminClient.PostAsync(
            $"/api/admin/messaging/outbox/{rowId}/discard", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task DiscardOutboxRow_Missing_404()
    {
        var adminClient = await CreateAdminClientAsync();
        var response = await adminClient.PostAsync(
            "/api/admin/messaging/outbox/999999/discard", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DiscardOutboxRow_AsAnonymous_401()
    {
        var response = await Client.PostAsync(
            "/api/admin/messaging/outbox/1/discard", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task DiscardOutboxRow_AsUser_403()
    {
        var userClient = await CreateUserClientAsync();
        var response = await userClient.PostAsync(
            "/api/admin/messaging/outbox/1/discard", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task ClearAdminAuditAsync(ApplicationDbContext db)
    {
        var all = db.AdminActionAuditLogs.ToList();
        db.AdminActionAuditLogs.RemoveRange(all);
        await db.SaveChangesAsync();
    }

    private static async Task ClearTrainingAuditAsync(ApplicationDbContext db)
    {
        var all = db.TrainingAuditLogs.ToList();
        db.TrainingAuditLogs.RemoveRange(all);
        await db.SaveChangesAsync();
    }

    private static async Task ClearOutboxAsync(ApplicationDbContext db)
    {
        var all = db.OutboxMessages.ToList();
        db.OutboxMessages.RemoveRange(all);
        await db.SaveChangesAsync();
    }
}
