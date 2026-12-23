using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Messaging;

public class OutboxCleanupJobTests : ApiTestBase
{
    private OutboxCleanupJob CreateSut(TimeSpan? retention = null, int batchSize = 1000)
    {
        var options = new OutboxCleanupOptions
        {
            Retention = retention ?? TimeSpan.FromDays(7),
            BatchSize = batchSize
        };
        // Fresh DbContext per scope, sharing the test's SQLite connection so data persists.
        var provider = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(Connection))
            .BuildServiceProvider();
        return new OutboxCleanupJob(provider, options);
    }

    [Fact]
    public async Task Purge_DeletesProcessedRowsOlderThanRetention()
    {
        var now = DateTime.UtcNow;
        Db.OutboxMessages.AddRange(
            Row(createdAt: now.AddDays(-10), processedAt: now.AddDays(-9)),
            Row(createdAt: now.AddDays(-15), processedAt: now.AddDays(-14)),
            Row(createdAt: now.AddDays(-3), processedAt: now.AddDays(-2)),
            Row(createdAt: now.AddDays(-8), processedAt: null));
        await Db.SaveChangesAsync();

        var deleted = await CreateSut(retention: TimeSpan.FromDays(7))
            .PurgeAsync(CancellationToken.None);

        deleted.Should().Be(2);
        var remaining = Db.OutboxMessages.AsNoTracking().ToList();
        remaining.Should().HaveCount(2);
        var cutoff = now.AddDays(-7);
        remaining.Should().OnlyContain(m => m.ProcessedAt == null || m.ProcessedAt >= cutoff);
    }

    [Fact]
    public async Task Purge_PreservesUnprocessedRows()
    {
        var now = DateTime.UtcNow;
        Db.OutboxMessages.AddRange(
            Row(createdAt: now.AddYears(-1), processedAt: null),
            Row(createdAt: now.AddYears(-1), processedAt: null, attempts: OutboxDispatchJob.MaxAttempts));
        await Db.SaveChangesAsync();

        var deleted = await CreateSut().PurgeAsync(CancellationToken.None);

        deleted.Should().Be(0);
        Db.OutboxMessages.AsNoTracking().Should().HaveCount(2);
    }

    [Fact]
    public async Task Purge_RespectsBatchSize()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 10; i++)
            Db.OutboxMessages.Add(Row(createdAt: now.AddDays(-20).AddMinutes(i),
                processedAt: now.AddDays(-14).AddMinutes(i)));
        await Db.SaveChangesAsync();

        var deleted = await CreateSut(batchSize: 3).PurgeAsync(CancellationToken.None);

        deleted.Should().Be(3);
        Db.OutboxMessages.AsNoTracking().Should().HaveCount(7);
    }

    [Fact]
    public async Task Purge_DeletesDiscardedRows()
    {
        // Admin-discarded rows have ProcessedAt set + LastError prefixed "DISCARDED by admin";
        // retention sweep must treat them like any other processed row.
        var now = DateTime.UtcNow;
        Db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = nameof(TrainingAttemptCompletedEvent),
            Payload = "{}",
            CreatedAt = now.AddDays(-20),
            ProcessedAt = now.AddDays(-14),
            Attempts = OutboxDispatchJob.MaxAttempts,
            LastError = "DISCARDED by admin: boom"
        });
        await Db.SaveChangesAsync();

        var deleted = await CreateSut(retention: TimeSpan.FromDays(7))
            .PurgeAsync(CancellationToken.None);

        deleted.Should().Be(1);
        Db.OutboxMessages.AsNoTracking().Should().BeEmpty();
    }

    [Fact]
    public async Task Purge_EmptyTable_ReturnsZero()
    {
        var deleted = await CreateSut().PurgeAsync(CancellationToken.None);
        deleted.Should().Be(0);
    }

    // Guards the drain-loop in OutboxCleanupHostedService: pre-fix a full batch
    // cleared only BatchSize rows per Interval, so burst periods accumulated
    // backlog. The hosted service now calls PurgeAsync until it returns fewer
    // than BatchSize rows before sleeping.
    [Fact]
    public async Task Purge_DrainsAcrossMultipleBatches()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 10; i++)
            Db.OutboxMessages.Add(Row(createdAt: now.AddDays(-20).AddMinutes(i),
                processedAt: now.AddDays(-14).AddMinutes(i)));
        await Db.SaveChangesAsync();

        var sut = CreateSut(batchSize: 3);
        var total = 0;
        int deleted;
        do
        {
            deleted = await sut.PurgeAsync(CancellationToken.None);
            total += deleted;
        } while (deleted == 3);

        total.Should().Be(10);
        Db.OutboxMessages.AsNoTracking().Should().BeEmpty();
    }

    private static OutboxMessage Row(DateTime createdAt, DateTime? processedAt, int attempts = 0) => new()
    {
        EventType = nameof(TrainingAttemptCompletedEvent),
        Payload = "{}",
        CreatedAt = createdAt,
        ProcessedAt = processedAt,
        Attempts = attempts
    };
}
