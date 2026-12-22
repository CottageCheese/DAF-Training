namespace TrainingProject.Domain.Services;

public interface IOutbox
{
    Task EnqueueAsync(string eventType, object payload, CancellationToken ct = default);
}
