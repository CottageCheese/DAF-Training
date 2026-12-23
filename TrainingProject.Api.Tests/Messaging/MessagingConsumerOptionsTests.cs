using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrainingProject.Api.Messaging;

namespace TrainingProject.Api.Tests.Messaging;

public class MessagingConsumerOptionsTests
{
    [Fact]
    public void Binds_MessagingConsumerSection_FromConfiguration()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Consumer:MaxConcurrentCalls"] = "8",
                ["Messaging:Consumer:PrefetchCount"] = "50"
            })
            .Build();

        var provider = new ServiceCollection()
            .Configure<MessagingConsumerOptions>(config.GetSection("Messaging:Consumer"))
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<MessagingConsumerOptions>>().Value;
        options.MaxConcurrentCalls.Should().Be(8);
        options.PrefetchCount.Should().Be(50);
    }

    [Fact]
    public void Defaults_WhenSectionMissing()
    {
        var config = new ConfigurationBuilder().Build();

        var provider = new ServiceCollection()
            .Configure<MessagingConsumerOptions>(config.GetSection("Messaging:Consumer"))
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<MessagingConsumerOptions>>().Value;
        options.MaxConcurrentCalls.Should().Be(2);
        options.PrefetchCount.Should().Be(0);
    }

    [Fact]
    public void Binds_PartialSection_KeepsDefaultForMissingKey()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Messaging:Consumer:PrefetchCount"] = "20"
            })
            .Build();

        var provider = new ServiceCollection()
            .Configure<MessagingConsumerOptions>(config.GetSection("Messaging:Consumer"))
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<MessagingConsumerOptions>>().Value;
        options.MaxConcurrentCalls.Should().Be(2);
        options.PrefetchCount.Should().Be(20);
    }
}
