using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace TrainingProject.Tests.Integration.Infrastructure;

/// <summary>
///     Variant of <see cref="CustomWebApplicationFactory"/> that re-enables the
///     rate limiter middleware. The default factory disables it so integration
///     tests that log in many times don't exhaust the auth window.
/// </summary>
public sealed class RateLimitedWebApplicationFactory : CustomWebApplicationFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimit:Enabled"] = "true"
            });
        });
    }
}
