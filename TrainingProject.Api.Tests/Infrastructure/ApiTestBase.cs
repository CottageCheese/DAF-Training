using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrainingProject.Api.Services;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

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

    private readonly SqliteConnection _connection;
    protected readonly ApplicationDbContext Db;
    protected readonly TokenService TokenService;
    protected readonly UserManager<ApplicationUser> UserManager;

    protected ApiTestBase()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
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
        UserManager.Dispose();
        Db.Dispose();
        _connection.Close();
        _connection.Dispose();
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