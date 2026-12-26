using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Observability;

namespace TrainingProject.Domain.Tests.Infrastructure;

public abstract class DomainTestBase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _metricsProvider;
    protected readonly IDistributedCache Cache;
    protected readonly ApplicationDbContext Db;
    protected readonly TrainingMetrics Metrics;

    protected DomainTestBase()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options;

        Db = new ApplicationDbContext(options);
        Db.Database.EnsureCreated();

        Cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

        // Real IMeterFactory from DI so TrainingMetrics works end-to-end,
        // even though tests don't actually inspect the emitted counter values.
        var services = new ServiceCollection();
        services.AddMetrics();
        _metricsProvider = services.BuildServiceProvider();
        Metrics = new TrainingMetrics(_metricsProvider.GetRequiredService<IMeterFactory>());
    }

    public void Dispose()
    {
        Metrics.Dispose();
        _metricsProvider.Dispose();
        Db.Dispose();
        _connection.Close();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }
}
