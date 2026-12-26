using Microsoft.Extensions.Logging;

namespace TrainingProject.Api.Observability;

// Default when no webhook configured. Logs at Warning so the alert still
// shows up somewhere operators can find it, just not pushed to a channel.
public sealed class NullAlertNotifier(ILogger<NullAlertNotifier> logger) : IAlertNotifier
{
    public Task NotifyAsync(string title, string message, IReadOnlyDictionary<string, string>? facts = null, CancellationToken ct = default)
    {
        logger.LogWarning(
            "Alert suppressed (no webhook configured): {Title} — {Message} {Facts}",
            title, message, facts);
        return Task.CompletedTask;
    }
}
