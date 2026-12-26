using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TrainingProject.Domain.Data;

namespace TrainingProject.Tests.Integration.Infrastructure;

/// <summary>
///     Shared test host: SQL Server replaced with SQLite in-memory,
///     production SeedData bypassed, rate limiter disabled, test appsettings loaded.
/// </summary>
public class CustomWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _connectionString =
        $"Data Source=TrainingTestDb_{Guid.NewGuid():N};Mode=Memory;Cache=Shared";

    private readonly SqliteConnection _connection;

    public CustomWebApplicationFactory()
    {
        _connection = new SqliteConnection(_connectionString);
    }

    public TestSeedContext Seed { get; private set; } = default!;

    public async Task InitializeAsync()
    {
        // Open connection — keeps the in-memory SQLite DB alive for the factory's lifetime
        await _connection.OpenAsync();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // EnsureCreated derives schema from OnModelCreating (no SQL-Server-specific raw SQL)
        await db.Database.EnsureCreatedAsync();

        Seed = await TestDatabaseSeeder.SeedAsync(scope.ServiceProvider);
    }

    public new async Task DisposeAsync()
    {
        await _connection.CloseAsync();
        await _connection.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Load test-specific appsettings (overrides production appsettings.json)
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddJsonFile("appsettings.Test.json", false, false);
        });

        builder.ConfigureServices(services =>
        {
            // Replace SQL Server with SQLite. EF Core 10 registers provider
            // services keyed on multiple types, so clear them all before re-adding.
            var efDescriptors = services.Where(d =>
                d.ServiceType.FullName is not null &&
                (d.ServiceType.FullName.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                 || d.ServiceType == typeof(ApplicationDbContext)
                 || d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>)
                 || d.ServiceType == typeof(DbContextOptions))).ToList();
            foreach (var d in efDescriptors) services.Remove(d);

            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlite(_connectionString));
        });

        builder.UseEnvironment("Testing");
    }
}
