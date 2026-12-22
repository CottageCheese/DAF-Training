using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Tests.Integration.Trainings;

public class OutboxConcurrentDispatchTests : IClassFixture<OutboxTestFactory>
{
    private readonly OutboxTestFactory _factory;

    public OutboxConcurrentDispatchTests(OutboxTestFactory factory) => _factory = factory;

    [Fact]
    public async Task TwoDispatchers_ContendForSameRows_NeverPublishDuplicates()
    {
        const int rowCount = 15;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // Clear any residual outbox rows from other tests in the shared fixture.
            await db.OutboxMessages.ExecuteDeleteAsync();

            for (var i = 0; i < rowCount; i++)
            {
                db.OutboxMessages.Add(new OutboxMessage
                {
                    EventType = nameof(TrainingAttemptCompletedEvent),
                    Payload = JsonSerializer.Serialize(new TrainingAttemptCompletedEvent
                    {
                        AttemptId = 10_000 + i,
                        TrainingId = 1,
                        TrainingTitle = "T",
                        UserId = "u",
                        UserDisplayName = "u",
                        Score = 1,
                        TotalQuestions = 1,
                        CompletedAt = DateTime.UtcNow
                    }),
                    CreatedAt = DateTime.UtcNow.AddSeconds(i)
                });
            }
            await db.SaveChangesAsync();
        }

        _factory.Publisher.Events.Clear();

        var jobA = new OutboxDispatchJob(_factory.Services, NullLogger<OutboxDispatchJob>.Instance);
        var jobB = new OutboxDispatchJob(_factory.Services, NullLogger<OutboxDispatchJob>.Instance);

        // Drain both in parallel until no more work remains.
        async Task DrainAsync(IOutboxDispatchJob job)
        {
            while (await job.DispatchPendingAsync(CancellationToken.None) > 0) { }
        }

        await Task.WhenAll(DrainAsync(jobA), DrainAsync(jobB));

        var attemptIds = _factory.Publisher.Events.Select(e => e.AttemptId).ToList();
        attemptIds.Should().HaveCount(rowCount, "every row published exactly once across both dispatchers");
        attemptIds.Distinct().Should().HaveCount(rowCount, "no AttemptId duplicated");

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var pending = await verifyDb.OutboxMessages.CountAsync(m => m.ProcessedAt == null);
        pending.Should().Be(0);
    }
}
