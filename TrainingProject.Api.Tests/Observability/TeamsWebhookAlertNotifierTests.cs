using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrainingProject.Api.Observability;

namespace TrainingProject.Api.Tests.Observability;

public class TeamsWebhookAlertNotifierTests
{
    [Fact]
    public async Task UnconfiguredUrl_DropsAlertWithoutPosting()
    {
        var handler = new CapturingHandler();
        var notifier = BuildNotifier(handler, webhookUrl: null);

        await notifier.NotifyAsync("ignored", "ignored");

        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ConfiguredUrl_PostsAdaptiveCardJsonToWebhook()
    {
        var handler = new CapturingHandler();
        var notifier = BuildNotifier(handler, webhookUrl: "https://teams.example/webhook");

        await notifier.NotifyAsync(
            "Outbox row poisoned",
            "Row 42 reached max attempts.",
            new Dictionary<string, string> { ["Row id"] = "42", ["Event type"] = "AttemptCompleted" });

        handler.Requests.Should().HaveCount(1);
        var request = handler.Requests[0];
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("https://teams.example/webhook");

        var body = handler.BodyStrings[0];
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        root.GetProperty("type").GetString().Should().Be("message");
        var card = root.GetProperty("attachments")[0].GetProperty("content");
        card.GetProperty("type").GetString().Should().Be("AdaptiveCard");
        card.GetProperty("version").GetString().Should().Be("1.5");
        var bodyBlocks = card.GetProperty("body");
        bodyBlocks[0].GetProperty("text").GetString().Should().Be("Outbox row poisoned");
        bodyBlocks[1].GetProperty("text").GetString().Should().Be("Row 42 reached max attempts.");
        bodyBlocks[2].GetProperty("facts").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task HandlerThrows_SwallowsWithoutRethrow()
    {
        var handler = new ThrowingHandler();
        var notifier = BuildNotifier(handler, webhookUrl: "https://teams.example/webhook");

        var act = async () => await notifier.NotifyAsync("t", "m");

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task OptionsMonitorChange_IsRespectedOnNextPost()
    {
        var handler = new CapturingHandler();
        var monitor = new TestOptionsMonitor<AlertOptions>(new AlertOptions { TeamsWebhookUrl = null });
        var notifier = BuildNotifier(handler, monitor);

        await notifier.NotifyAsync("first", "msg");
        handler.Requests.Should().BeEmpty();

        monitor.Set(new AlertOptions { TeamsWebhookUrl = "https://teams.example/webhook" });
        await notifier.NotifyAsync("second", "msg");
        handler.Requests.Should().HaveCount(1);
    }

    private static TeamsWebhookAlertNotifier BuildNotifier(HttpMessageHandler handler, string? webhookUrl)
        => BuildNotifier(handler, new TestOptionsMonitor<AlertOptions>(new AlertOptions { TeamsWebhookUrl = webhookUrl }));

    private static TeamsWebhookAlertNotifier BuildNotifier(HttpMessageHandler handler, IOptionsMonitor<AlertOptions> monitor)
    {
        var factory = new StubHttpClientFactory(handler);
        return new TeamsWebhookAlertNotifier(factory, monitor, NullLogger<TeamsWebhookAlertNotifier>.Instance);
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> BodyStrings { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            BodyStrings.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("network down");
    }

    private sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        private T _value = value;
        public T CurrentValue => _value;
        public T Get(string? name) => _value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
        public void Set(T value) => _value = value;
    }
}
