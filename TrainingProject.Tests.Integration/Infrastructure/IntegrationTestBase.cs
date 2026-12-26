using System.Net.Http.Headers;
using System.Net.Http.Json;
using TrainingProject.Contracts;

namespace TrainingProject.Tests.Integration.Infrastructure;

/// <summary>
///     Base class for integration tests. Exposes a plain HttpClient (no auth)
///     and helpers to obtain authenticated clients using seeded credentials.
/// </summary>
public abstract class IntegrationTestBase : IClassFixture<CustomWebApplicationFactory>
{
    private readonly AuthHelper _authHelper;
    protected readonly HttpClient Client;
    protected readonly CustomWebApplicationFactory Factory;
    protected readonly TestSeedContext Seed;

    protected IntegrationTestBase(CustomWebApplicationFactory factory)
    {
        Factory = factory;
        Client = factory.CreateClient();
        Seed = factory.Seed;
        _authHelper = new AuthHelper(Client);
    }

    protected async Task<HttpClient> CreateAdminClientAsync()
    {
        var auth = await _authHelper.LoginAsync(Seed.AdminEmail, Seed.AdminPassword);
        return CreateAuthenticatedClient(auth.AccessToken);
    }

    protected async Task<HttpClient> CreateUserClientAsync()
    {
        var auth = await _authHelper.LoginAsync(Seed.UserEmail, Seed.UserPassword);
        return CreateAuthenticatedClient(auth.AccessToken);
    }

    /// <summary>
    /// Registers a brand-new user and returns an authenticated client for them.
    /// Use when a test needs isolation from retake/one-attempt rules.
    /// </summary>
    protected async Task<HttpClient> CreateFreshUserClientAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var request = new RegisterRequest
        {
            Email = $"u-{suffix}@test.local",
            Password = "Password123!",
            DisplayName = $"User-{suffix}"
        };
        var response = await Client.PostAsJsonAsync("/api/auth/register", request);
        response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<AuthResponse>();
        return CreateAuthenticatedClient(tokens!.AccessToken);
    }

    protected async Task<string> GetAdminTokenAsync()
    {
        var auth = await _authHelper.LoginAsync(Seed.AdminEmail, Seed.AdminPassword);
        return auth.AccessToken;
    }

    protected async Task<string> GetUserTokenAsync()
    {
        var auth = await _authHelper.LoginAsync(Seed.UserEmail, Seed.UserPassword);
        return auth.AccessToken;
    }

    protected HttpClient CreateAuthenticatedClient(string token)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
