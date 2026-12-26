using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TrainingProject.Api.Observability;

public sealed class AlertOptions
{
    public string? TeamsWebhookUrl { get; set; }
}

// Posts an Adaptive Card to a Microsoft Teams Incoming Webhook. Legacy
// MessageCard format is deprecated — Adaptive Card 1.5 is the supported
// payload for new webhook connectors.
//
// Takes IHttpClientFactory (not a typed HttpClient) so the notifier can be
// registered as a singleton without pinning a single HttpMessageHandler
// across the app's lifetime — handler rotation (DNS, socket pool refresh)
// still happens on the factory's own schedule.
public sealed class TeamsWebhookAlertNotifier(
    IHttpClientFactory httpFactory,
    IOptionsMonitor<AlertOptions> options,
    ILogger<TeamsWebhookAlertNotifier> logger) : IAlertNotifier
{
    public const string HttpClientName = "teams-webhook";

    public async Task NotifyAsync(string title, string message, IReadOnlyDictionary<string, string>? facts = null, CancellationToken ct = default)
    {
        var url = options.CurrentValue.TeamsWebhookUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            logger.LogDebug("Alert dropped — TeamsWebhookUrl not configured: {Title}", title);
            return;
        }

        var factItems = (facts ?? new Dictionary<string, string>())
            .Select(kv => new { title = kv.Key, value = kv.Value })
            .ToArray();

        var payload = new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    content = new
                    {
                        type = "AdaptiveCard",
                        version = "1.5",
                        body = new object[]
                        {
                            new { type = "TextBlock", size = "Large", weight = "Bolder", text = title },
                            new { type = "TextBlock", wrap = true, text = message },
                            new { type = "FactSet", facts = factItems }
                        }
                    }
                }
            }
        };

        try
        {
            var http = httpFactory.CreateClient(HttpClientName);
            using var content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync(url, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Teams webhook returned {StatusCode} for alert {Title}",
                    (int)response.StatusCode, title);
            }
        }
        catch (Exception ex)
        {
            // Never let an alert failure escalate — log and move on. The
            // underlying critical event is already written at LogCritical.
            logger.LogWarning(ex, "Teams webhook post failed for alert {Title}", title);
        }
    }
}
