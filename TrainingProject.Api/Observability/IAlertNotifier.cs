namespace TrainingProject.Api.Observability;

// Fan-out abstraction for critical-event alerts that need operator attention
// *now*, not next dashboard scrape. The one caller today is OutboxDispatchJob
// on the poisoned-row transition (EventId 9001); add others sparingly —
// over-alerting is how teams learn to ignore the channel.
public interface IAlertNotifier
{
    Task NotifyAsync(string title, string message, IReadOnlyDictionary<string, string>? facts = null, CancellationToken ct = default);
}
