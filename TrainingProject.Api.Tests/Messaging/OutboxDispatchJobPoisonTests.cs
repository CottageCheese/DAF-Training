using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

[Collection(nameof(OutboxDispatcherCollection))]
public class OutboxDispatchJobPoisonTests : ApiTestBase
{
    [Fact]
    public async Task Dispatch_LogsCriticalWithEventId9001_OnTransitionIntoPoisonedState()
    {
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = """{"AttemptId":1,"UserId":"u","TrainingId":1,"Score":0,"Passed":false,"CompletedAt":"2026-01-01T00:00:00Z"}""",
            CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var logger = new CapturingLogger<OutboxDispatchJob>();
        var publisher = new ThrowingPublisher();
        var provider = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(Connection))
            .AddSingleton<ITrainingEventPublisher>(publisher)
            .BuildServiceProvider();

        var job = new OutboxDispatchJob(provider, logger);

        for (var i = 0; i < OutboxDispatchJob.MaxAttempts + 2; i++)
            await job.DispatchPendingAsync(CancellationToken.None);

        var row = Db.OutboxMessages.AsNoTracking().Single();
        row.Attempts.Should().Be(OutboxDispatchJob.MaxAttempts);
        row.ProcessedAt.Should().BeNull();

        var criticals = logger.Entries.Where(e => e.Level == LogLevel.Critical).ToList();
        criticals.Should().ContainSingle("critical fires once on transition into poisoned state");
        criticals[0].EventId.Should().Be(OutboxDispatchJob.PoisonedOutboxRowEventId);

        logger.Entries.Count(e => e.Level == LogLevel.Warning).Should().Be(OutboxDispatchJob.MaxAttempts);
    }

    [Fact]
    public async Task Dispatch_DoesNotEmitCritical_ForTransientFailures()
    {
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = """{"AttemptId":2,"UserId":"u","TrainingId":1,"Score":0,"Passed":false,"CompletedAt":"2026-01-01T00:00:00Z"}""",
            CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var logger = new CapturingLogger<OutboxDispatchJob>();
        var publisher = new ThrowingPublisher(transient: true);
        var provider = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(Connection))
            .AddSingleton<ITrainingEventPublisher>(publisher)
            .BuildServiceProvider();

        var job = new OutboxDispatchJob(provider, logger);

        for (var i = 0; i < OutboxDispatchJob.MaxAttempts + 2; i++)
            await job.DispatchPendingAsync(CancellationToken.None);

        var row = Db.OutboxMessages.AsNoTracking().Single();
        row.Attempts.Should().Be(0, "transient failures must not burn attempts");
        logger.Entries.Any(e => e.Level == LogLevel.Critical).Should().BeFalse();
    }

    private sealed class ThrowingPublisher(bool transient = false) : ITrainingEventPublisher
    {
        public Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
        {
            if (transient)
                throw new Azure.Messaging.ServiceBus.ServiceBusException(isTransient: true, "transient");
            throw new InvalidOperationException("boom");
        }
    }

    private sealed record LogEntry(LogLevel Level, EventId EventId, string Message);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = new();

        IDisposable? ILogger.BeginScope<TState>(TState state) => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception)));
    }
}
