namespace TrainingProject.Contracts;

public class MessagingHealthViewModel
{
    public bool ServiceBusEnabled { get; set; }
    public OutboxStatsViewModel Outbox { get; set; } = new();
    public List<DlqSubscriptionStatsViewModel> Subscriptions { get; set; } = new();
}

public class OutboxStatsViewModel
{
    public int Pending { get; set; }
    public int ClaimedActive { get; set; }
    public int Poisoned { get; set; }
    public int ProcessedLastHour { get; set; }
    public double? OldestUnprocessedAgeSeconds { get; set; }
    public double? AverageDispatchLagSeconds { get; set; }
    public List<PoisonedOutboxRowViewModel> PoisonedRows { get; set; } = new();
}

public class PoisonedOutboxRowViewModel
{
    public int Id { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

public class DlqSubscriptionStatsViewModel
{
    public string Topic { get; set; } = string.Empty;
    public string Subscription { get; set; } = string.Empty;
    public long ActiveMessageCount { get; set; }
    public long DeadLetterMessageCount { get; set; }
}

public class DlqReplayResult
{
    public int Replayed { get; set; }
    public int Failed { get; set; }
    public bool Bounded { get; set; }
}

public class DlqMessageViewModel
{
    public long SequenceNumber { get; set; }
    public string MessageId { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public DateTime EnqueuedTime { get; set; }
    public int DeliveryCount { get; set; }
    public string? DeadLetterReason { get; set; }
    public string? DeadLetterErrorDescription { get; set; }
    public string BodyPreview { get; set; } = string.Empty;
}
