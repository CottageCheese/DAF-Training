using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using TrainingProject.Tests.Integration.Infrastructure;

namespace TrainingProject.Tests.Integration.Auth;

// Regression guard for commit c5a6522: [EnableRateLimiting("auth")] silently no-opped
// for weeks when app.UseRateLimiter() ran before app.UseRouting() in Web + Web.Admin.
// The auth policy is registered in WebCommonServiceExtensions and shared across all
// three hosts — API, Web, Web.Admin — so exercising it on the API is enough to prove
// the named policy + attribute wiring work. Pipeline-order guard in format.yml covers
// the two MVC hosts separately.
public class AuthRateLimitTests : IClassFixture<RateLimitedWebApplicationFactory>
{
    private readonly RateLimitedWebApplicationFactory _factory;

    public AuthRateLimitTests(RateLimitedWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Register_RejectsAfterPermitsExhausted()
    {
        var client = _factory.CreateClient();

        // "auth" policy: Permit=10, Window=1min, QueueLimit=0.
        // Use empty bodies so each request is cheap (400 BadRequest from controller
        // validation) — the limiter only cares that the endpoint was hit.
        var results = new List<HttpStatusCode>();
        for (var i = 0; i < 15; i++)
        {
            var response = await client.PostAsJsonAsync(
                "/api/auth/register",
                new { email = "", password = "", displayName = "" });
            results.Add(response.StatusCode);
        }

        results.Take(10).Should().NotContain(HttpStatusCode.TooManyRequests,
            "the first 10 requests fit inside the 1-minute auth window");
        results.Skip(10).Should().Contain(HttpStatusCode.TooManyRequests,
            "attempts 11+ should be blocked by the auth limiter");
    }
}
