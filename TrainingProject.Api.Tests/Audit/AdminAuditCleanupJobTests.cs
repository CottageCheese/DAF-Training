using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TrainingProject.Api.Audit;
using TrainingProject.Api.Tests.Infrastructure;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Tests.Audit;

public class AdminAuditCleanupJobTests : ApiTestBase
{
    private AdminAuditCleanupJob CreateSut(TimeSpan? retention = null, int batchSize = 1000)
    {
        var options = new AdminAuditCleanupOptions
        {
            Retention = retention ?? TimeSpan.FromDays(90),
            BatchSize = batchSize
        };
        var provider = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(Connection))
            .BuildServiceProvider();
        return new AdminAuditCleanupJob(provider, options);
    }

    [Fact]
    public async Task Purge_DeletesRowsOlderThanRetention()
    {
        var now = DateTime.UtcNow;
        Db.AdminActionAuditLogs.AddRange(
            Row(now.AddDays(-120)),
            Row(now.AddDays(-91)),
            Row(now.AddDays(-30)),
            Row(now.AddHours(-1)));
        await Db.SaveChangesAsync();

        var deleted = await CreateSut(retention: TimeSpan.FromDays(90)).PurgeAsync(CancellationToken.None);

        deleted.Should().Be(2);
        var remaining = Db.AdminActionAuditLogs.AsNoTracking().ToList();
        remaining.Should().HaveCount(2);
        remaining.Should().OnlyContain(r => r.OccurredAt >= now.AddDays(-90));
    }

    [Fact]
    public async Task Purge_RespectsBatchSize()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 10; i++)
            Db.AdminActionAuditLogs.Add(Row(now.AddDays(-200).AddMinutes(i)));
        await Db.SaveChangesAsync();

        var deleted = await CreateSut(batchSize: 3).PurgeAsync(CancellationToken.None);

        deleted.Should().Be(3);
        Db.AdminActionAuditLogs.AsNoTracking().Should().HaveCount(7);
    }

    [Fact]
    public async Task Purge_EmptyTable_ReturnsZero()
    {
        var deleted = await CreateSut().PurgeAsync(CancellationToken.None);
        deleted.Should().Be(0);
    }

    // Guards the drain-loop in AdminAuditCleanupHostedService: when a pass returns
    // exactly BatchSize, more rows may still be past retention, so the hosted
    // service must call PurgeAsync again before sleeping. Pre-fix, 10 rows with
    // batchSize=3 cleared only 3 per Interval.
    [Fact]
    public async Task Purge_DrainsAcrossMultipleBatches()
    {
        var now = DateTime.UtcNow;
        for (var i = 0; i < 10; i++)
            Db.AdminActionAuditLogs.Add(Row(now.AddDays(-200).AddMinutes(i)));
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
        Db.AdminActionAuditLogs.AsNoTracking().Should().BeEmpty();
    }

    private static AdminActionAuditLog Row(DateTime occurredAt) => new()
    {
        UserId = "u1",
        UserName = "admin@test",
        Action = "OutboxRetry",
        Target = "row:1",
        OccurredAt = occurredAt,
        Success = true,
        Notes = null
    };
}
