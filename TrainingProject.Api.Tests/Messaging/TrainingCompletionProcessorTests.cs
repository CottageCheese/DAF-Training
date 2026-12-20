using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

public class TrainingCompletionProcessorTests : ApiTestBase
{
    private TrainingCompletionProcessor CreateSut() => new(
        Db, NullLogger<TrainingCompletionProcessor>.Instance);

    [Fact]
    public async Task ProcessAsync_WritesAuditLog_MarkedPassed_WhenAboveThreshold()
    {
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(training, score: 8, total: 10);

        var audit = await CreateSut().ProcessAsync(evt);

        audit.Passed.Should().BeTrue();
        audit.Percentage.Should().Be(80);
        audit.AttemptId.Should().Be(evt.AttemptId);
        audit.TrainingId.Should().Be(training.Id);
        audit.UserId.Should().Be(evt.UserId);
        (await Db.TrainingAuditLogs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ProcessAsync_WritesAuditLog_MarkedFailed_WhenBelowThreshold()
    {
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(training, score: 5, total: 10);

        var audit = await CreateSut().ProcessAsync(evt);

        audit.Passed.Should().BeFalse();
        audit.Percentage.Should().Be(50);
    }

    [Fact]
    public async Task ProcessAsync_UsesDefaultThreshold_WhenTrainingThresholdNull()
    {
        var training = await SeedTrainingAsync(passingPct: null);

        // 70% exactly — passes default 70
        var passEvt = EventFor(training, score: 7, total: 10);
        (await CreateSut().ProcessAsync(passEvt)).Passed.Should().BeTrue();

        // 60% — fails default 70
        var failEvt = EventFor(training, score: 6, total: 10);
        (await CreateSut().ProcessAsync(failEvt)).Passed.Should().BeFalse();
    }

    [Fact]
    public async Task ProcessAsync_UsesDefaultThreshold_WhenTrainingMissing()
    {
        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = 42,
            TrainingId = 99999,
            TrainingTitle = "Ghost Training",
            UserId = "ghost-user",
            UserDisplayName = "Ghost",
            Score = 7,
            TotalQuestions = 10,
            CompletedAt = DateTime.UtcNow
        };

        var audit = await CreateSut().ProcessAsync(evt);

        audit.Passed.Should().BeTrue();
        audit.Percentage.Should().Be(70);
    }

    [Fact]
    public async Task ProcessAsync_HandlesZeroQuestions_WithoutDivideByZero()
    {
        var training = await SeedTrainingAsync(passingPct: 70);
        var evt = EventFor(training, score: 0, total: 0);

        var audit = await CreateSut().ProcessAsync(evt);

        audit.Percentage.Should().Be(0);
        audit.Passed.Should().BeFalse();
    }

    [Fact]
    public async Task ProcessAsync_PersistsEventFields()
    {
        var training = await SeedTrainingAsync(passingPct: 70);
        var completedAt = new DateTime(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);
        var evt = new TrainingAttemptCompletedEvent
        {
            AttemptId = 123,
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            UserId = "user-xyz",
            UserDisplayName = "Alice",
            Score = 9,
            TotalQuestions = 10,
            CompletedAt = completedAt
        };

        await CreateSut().ProcessAsync(evt);

        var saved = await Db.TrainingAuditLogs.SingleAsync();
        saved.TrainingTitle.Should().Be(training.Title);
        saved.UserDisplayName.Should().Be("Alice");
        saved.Score.Should().Be(9);
        saved.TotalQuestions.Should().Be(10);
        saved.CompletedAt.Should().Be(completedAt);
        saved.RecordedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    private async Task<Training> SeedTrainingAsync(int? passingPct)
    {
        var training = new Training
        {
            Title = "Fire Safety",
            Mode = TrainingMode.Training,
            PassingScorePercent = passingPct,
            CreatedAt = DateTime.UtcNow
        };
        Db.Trainings.Add(training);
        await Db.SaveChangesAsync();
        return training;
    }

    private static TrainingAttemptCompletedEvent EventFor(
        Training training, int score, int total) => new()
        {
            AttemptId = Random.Shared.Next(1, 100_000),
            TrainingId = training.Id,
            TrainingTitle = training.Title,
            UserId = $"user-{Guid.NewGuid()}",
            UserDisplayName = "Test User",
            Score = score,
            TotalQuestions = total,
            CompletedAt = DateTime.UtcNow
        };
}
