using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

// Counters on OutboxDispatchJob.Meter are static, so any parallel test that
// drives the dispatcher leaks measurements into our MeterListener. Serialise
// via a collection shared with OutboxDispatchJobPoisonTests.
[Collection(nameof(OutboxDispatcherCollection))]
public class OutboxMetricsTests : ApiTestBase
{
    [Fact]
    public async Task Dispatch_IncrementsPoisonedCounter_OnTransitionToPoisoned()
    {
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = """{"AttemptId":1,"UserId":"u","TrainingId":1,"Score":0,"Passed":false,"CompletedAt":"2026-01-01T00:00:00Z"}""",
            CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        using var capture = new MetricCapture();
        var provider = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(Connection))
            .AddSingleton<ITrainingEventPublisher>(new AlwaysThrowingPublisher())
            .BuildServiceProvider();
        var job = new OutboxDispatchJob(provider, NullLogger<OutboxDispatchJob>.Instance);

        for (var i = 0; i < OutboxDispatchJob.MaxAttempts + 1; i++)
            await job.DispatchPendingAsync(CancellationToken.None);

        capture.Sum("outbox.rows.poisoned").Should().Be(1);
        capture.Sum("outbox.rows.failed").Should().Be(OutboxDispatchJob.MaxAttempts);
        capture.Sum("outbox.rows.dispatched").Should().Be(0);
    }

    private sealed class AlwaysThrowingPublisher : ITrainingEventPublisher
    {
        public Task PublishTrainingAttemptCompletedAsync(TrainingAttemptCompletedEvent evt, CancellationToken ct = default)
            => throw new InvalidOperationException("boom");
    }

    private sealed class MetricCapture : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly Dictionary<string, long> _sums = new();
        private readonly Lock _gate = new();

        public MetricCapture()
        {
            _listener.InstrumentPublished = (inst, l) =>
            {
                if (inst.Meter.Name == "TrainingProject.Api.Messaging")
                    l.EnableMeasurementEvents(inst);
            };
            _listener.SetMeasurementEventCallback<long>((inst, value, _, _) =>
            {
                lock (_gate) _sums[inst.Name] = _sums.GetValueOrDefault(inst.Name) + value;
            });
            _listener.Start();
        }

        public long Sum(string name)
        {
            lock (_gate) return _sums.GetValueOrDefault(name);
        }

        public void Dispose() => _listener.Dispose();
    }
}
