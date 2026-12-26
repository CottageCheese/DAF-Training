using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TrainingProject.Contracts;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Auth;

[Collection("AuthTests")]
public class RegisterTests(CustomWebApplicationFactory factory) : IntegrationTestBase(factory)
{
    [Fact]
    public async Task Register_ValidRequest_Returns200WithTokens()
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "newuser@example.com",
            password = "ValidPass@1",
            displayName = "NewUser"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<AuthResponse>();
        body!.AccessToken.Should().NotBeNullOrWhiteSpace();
        body.RefreshToken.Should().NotBeNullOrWhiteSpace();
        body.ExpiresIn.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns409()
    {
        // First register
        await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "dup@example.com",
            password = "ValidPass@1",
            displayName = "DupUser1"
        });

        // Second register with same email
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "dup@example.com",
            password = "ValidPass@1",
            displayName = "DupUser2"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("email");
    }

    [Fact]
    public async Task Register_DuplicateDisplayName_Returns409()
    {
        await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "dnuser1@example.com",
            password = "ValidPass@1",
            displayName = "SharedName"
        });

        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "dnuser2@example.com",
            password = "ValidPass@1",
            displayName = "SharedName"
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain("display name");
    }

    [Fact]
    public async Task Register_WeakPassword_Returns400()
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "weak@example.com",
            password = "abc",
            displayName = "WeakPassUser"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_MissingEmail_Returns400()
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "",
            password = "ValidPass@1",
            displayName = "NoEmail"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Register_ConcurrentSameEmail_YieldsExactlyOneSuccess_RestConflict()
    {
        const int parallelism = 8;
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var email = $"race-{suffix}@example.com";

        var tasks = Enumerable.Range(0, parallelism).Select(i =>
            Client.PostAsJsonAsync("/api/auth/register", new
            {
                email,
                password = "ValidPass@1",
                displayName = $"Racer-{suffix}-{i}"
            })).ToArray();

        var responses = await Task.WhenAll(tasks);

        var statuses = responses.Select(r => (int)r.StatusCode).ToArray();
        statuses.Count(s => s == 200).Should().Be(1, $"[{string.Join(",", statuses)}]");
        statuses.Should().NotContain(s => s >= 500, $"[{string.Join(",", statuses)}]");
        statuses.Where(s => s != 200).Should().OnlyContain(s => s == 409,
            $"[{string.Join(",", statuses)}]");
    }

    [Fact]
    public async Task Register_MissingDisplayName_Returns400()
    {
        var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "nodisplay@example.com",
            password = "ValidPass@1",
            displayName = ""
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
