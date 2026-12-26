using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using TrainingProject.Api.Services;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Observability;

namespace TrainingProject.Api.Tests.Infrastructure;

public abstract class ApiTestBase : IDisposable
{
    protected static readonly IOptions<JwtSettings> JwtOptions = Options.Create(new JwtSettings
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        SecretKey = "super-secret-key-for-testing-only-32chars!!",
        AccessTokenExpiryMinutes = 15,
        RefreshTokenExpiryDays = 7
    });

    protected readonly SqliteConnection Connection;
    protected readonly ApplicationDbContext Db;
    protected readonly TokenService TokenService;
    protected readonly UserManager<ApplicationUser> UserManager;
    protected readonly TrainingMetrics Metrics;
    private readonly ServiceProvider _metricsProvider;

    protected ApiTestBase()
    {
        Connection = new SqliteConnection("Data Source=:memory:");
        Connection.Open();

        var metricsServices = new ServiceCollection();
        metricsServices.AddMetrics();
        _metricsProvider = metricsServices.BuildServiceProvider();
        Metrics = new TrainingMetrics(_metricsProvider.GetRequiredService<IMeterFactory>());

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(Connection)
            .Options;

        Db = new ApplicationDbContext(options);
        Db.Database.EnsureCreated();

        var userStore = new UserStore<ApplicationUser>(Db);
        UserManager = new UserManager<ApplicationUser>(
            userStore,
            optionsAccessor: null!,
            new PasswordHasher<ApplicationUser>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            services: null!,
            NullLogger<UserManager<ApplicationUser>>.Instance);

        TokenService = new TokenService(JwtOptions, UserManager, Db, NullLogger<TokenService>.Instance);
    }

    public void Dispose()
    {
        Metrics.Dispose();
        _metricsProvider.Dispose();
        UserManager.Dispose();
        Db.Dispose();
        Connection.Close();
        Connection.Dispose();
        GC.SuppressFinalize(this);
    }

    protected async Task<ApplicationUser> CreateUserAsync(string email = "test@test.local", string role = "")
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = "Test User",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        await UserManager.CreateAsync(user);
        if (!string.IsNullOrEmpty(role))
            await UserManager.AddToRoleAsync(user, role);
        return user;
    }
}
