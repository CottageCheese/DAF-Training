using System.Text.Json;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Domain.Services;

public sealed class DbOutbox(ApplicationDbContext db) : IOutbox
{
    public Task EnqueueAsync(string eventType, object payload, CancellationToken ct = default)
    {
        db.OutboxMessages.Add(new OutboxMessage
        {
            EventType = eventType,
            Payload = JsonSerializer.Serialize(payload),
            CreatedAt = DateTime.UtcNow
        });
        return Task.CompletedTask;
    }
}

public sealed class NullOutbox : IOutbox
{
    public Task EnqueueAsync(string eventType, object payload, CancellationToken ct = default) => Task.CompletedTask;
}
