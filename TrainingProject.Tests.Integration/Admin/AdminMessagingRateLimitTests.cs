using System.Net;
using FluentAssertions;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Admin;

// Uses RateLimitedWebApplicationFactory so the rate limiter middleware is
// actually wired up (disabled by default in the test host). Bypasses
// IntegrationTestBase to avoid a double IClassFixture declaration.
public class AdminMessagingRateLimitTests : IClassFixture<RateLimitedWebApplicationFactory>
{
    private readonly RateLimitedWebApplicationFactory _factory;

    public AdminMessagingRateLimitTests(RateLimitedWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ReplayAll_RejectsAfterPermitsExhausted()
    {
        var authHelper = new AuthHelper(_factory.CreateClient());
        var token = (await authHelper.LoginAsync(_factory.Seed.AdminEmail, _factory.Seed.AdminPassword))
            .AccessToken;

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 10; i++)
        {
            var response = await client.PostAsync(
                "/api/admin/messaging/dlq/training-certificate/replay-all", content: null);
            results.Add(response.StatusCode);
        }

        // Permit=5, Window=1 min, Queue=0. First 5 reach the controller → 503 (no SB).
        // Remainder blocked by the limiter → 429.
        results.Take(5).Should().AllBeEquivalentTo(HttpStatusCode.ServiceUnavailable);
        results.Skip(5).Should().Contain(HttpStatusCode.TooManyRequests);
    }
}
