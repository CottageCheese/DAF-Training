using System.Text;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;

namespace TrainingProject.Api.Controllers;

[ApiController]
[Route("api/admin/messaging")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
public class AdminMessagingController(
    ApplicationDbContext db,
    IServiceProvider services,
    ILogger<AdminMessagingController> logger) : ControllerBase
{
    private const string TopicName = "training-events";
    private static readonly string[] Subscriptions =
    {
        "training-result-notification",
        "training-certificate"
    };

    [HttpGet("stats")]
    [ProducesResponseType(typeof(MessagingHealthViewModel), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStats(CancellationToken ct)
    {
        var adminClient = services.GetService<ServiceBusAdministrationClient>();
        var now = DateTime.UtcNow;
        var hourAgo = now.AddHours(-1);

        var pending = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Attempts < OutboxDispatchJob.MaxAttempts
                             && (m.ClaimedUntil == null || m.ClaimedUntil < now), ct);
        var claimedActive = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.ClaimedUntil != null && m.ClaimedUntil >= now, ct);
        var poisoned = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Attempts >= OutboxDispatchJob.MaxAttempts, ct);
        var processedLastHour = await db.OutboxMessages
            .CountAsync(m => m.ProcessedAt != null && m.ProcessedAt >= hourAgo, ct);

        var oldestUnprocessedCreated = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.CreatedAt)
            .Select(m => (DateTime?)m.CreatedAt)
            .FirstOrDefaultAsync(ct);

        var lagRows = await db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt >= hourAgo)
            .Select(m => new { m.CreatedAt, m.ProcessedAt })
            .ToListAsync(ct);
        double? avgLag = lagRows.Count == 0
            ? null
            : lagRows.Average(r => (r.ProcessedAt!.Value - r.CreatedAt).TotalSeconds);

        var poisonedRows = await db.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.Attempts >= OutboxDispatchJob.MaxAttempts)
            .OrderByDescending(m => m.CreatedAt)
            .Take(20)
            .Select(m => new PoisonedOutboxRowViewModel
            {
                Id = m.Id,
                EventType = m.EventType,
                CreatedAt = m.CreatedAt,
                Attempts = m.Attempts,
                LastError = m.LastError
            })
            .ToListAsync(ct);

        var vm = new MessagingHealthViewModel
        {
            ServiceBusEnabled = adminClient is not null,
            Outbox = new OutboxStatsViewModel
            {
                Pending = pending,
                ClaimedActive = claimedActive,
                Poisoned = poisoned,
                ProcessedLastHour = processedLastHour,
                OldestUnprocessedAgeSeconds = oldestUnprocessedCreated is null
                    ? null
                    : (now - oldestUnprocessedCreated.Value).TotalSeconds,
                AverageDispatchLagSeconds = avgLag,
                PoisonedRows = poisonedRows
            }
        };

        if (adminClient is not null)
        {
            foreach (var sub in Subscriptions)
            {
                try
                {
                    var props = await adminClient.GetSubscriptionRuntimePropertiesAsync(TopicName, sub, ct);
                    vm.Subscriptions.Add(new DlqSubscriptionStatsViewModel
                    {
                        Topic = TopicName,
                        Subscription = sub,
                        ActiveMessageCount = props.Value.ActiveMessageCount,
                        DeadLetterMessageCount = props.Value.DeadLetterMessageCount
                    });
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to read runtime props for {Topic}/{Sub}", TopicName, sub);
                }
            }
        }

        return Ok(vm);
    }

    [HttpGet("dlq/{subscription}")]
    [ProducesResponseType(typeof(List<DlqMessageViewModel>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PeekDlq(string subscription, [FromQuery] int take = 20, CancellationToken ct = default)
    {
        if (!Subscriptions.Contains(subscription)) return NotFound();
        var client = services.GetService<ServiceBusClient>();
        if (client is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        take = Math.Clamp(take, 1, 100);

        await using var receiver = client.CreateReceiver(TopicName, subscription,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });

        var messages = await receiver.PeekMessagesAsync(take, cancellationToken: ct);
        var vms = messages.Select(m => new DlqMessageViewModel
        {
            SequenceNumber = m.SequenceNumber,
            MessageId = m.MessageId,
            Subject = m.Subject,
            EnqueuedTime = m.EnqueuedTime.UtcDateTime,
            DeliveryCount = m.DeliveryCount,
            DeadLetterReason = m.DeadLetterReason,
            DeadLetterErrorDescription = m.DeadLetterErrorDescription,
            BodyPreview = Preview(m.Body.ToArray())
        }).ToList();

        return Ok(vms);
    }

    [HttpPost("dlq/{subscription}/replay-all")]
    [ProducesResponseType(typeof(DlqReplayResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReplayAllDlq(string subscription, CancellationToken ct)
    {
        if (!Subscriptions.Contains(subscription)) return NotFound();
        var client = services.GetService<ServiceBusClient>();
        if (client is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        await using var receiver = client.CreateReceiver(TopicName, subscription,
            new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter,
                ReceiveMode = ServiceBusReceiveMode.PeekLock
            });
        await using var sender = client.CreateSender(TopicName);

        var replayed = 0;
        var failed = 0;
        var user = User.Identity?.Name ?? "unknown";

        while (!ct.IsCancellationRequested)
        {
            var batch = await receiver.ReceiveMessagesAsync(maxMessages: 20,
                maxWaitTime: TimeSpan.FromSeconds(2), cancellationToken: ct);
            if (batch.Count == 0) break;

            foreach (var msg in batch)
            {
                try
                {
                    var resend = BuildReplayMessage(msg);
                    await sender.SendMessageAsync(resend, ct);
                    await receiver.CompleteMessageAsync(msg, ct);
                    replayed++;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Replay failed for {MessageId} in {Subscription}", msg.MessageId, subscription);
                    await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
                    failed++;
                }
            }
        }

        logger.LogWarning("DLQ replay-all: user={User} subscription={Subscription} replayed={Replayed} failed={Failed}",
            user, subscription, replayed, failed);

        return Ok(new DlqReplayResult { Replayed = replayed, Failed = failed });
    }

    [HttpPost("dlq/{subscription}/replay/{sequenceNumber:long}")]
    [ProducesResponseType(typeof(DlqReplayResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> ReplayOne(string subscription, long sequenceNumber, CancellationToken ct)
    {
        if (!Subscriptions.Contains(subscription)) return NotFound();
        var client = services.GetService<ServiceBusClient>();
        if (client is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        await using var receiver = client.CreateReceiver(TopicName, subscription,
            new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter,
                ReceiveMode = ServiceBusReceiveMode.PeekLock
            });
        await using var sender = client.CreateSender(TopicName);

        var replayed = 0;
        var failed = 0;
        var found = false;
        var user = User.Identity?.Name ?? "unknown";

        // Drain in bounded passes; messages whose sequence does not match are abandoned
        // (returned to DLQ) so other operators can still see them.
        for (var pass = 0; pass < 20 && !found && !ct.IsCancellationRequested; pass++)
        {
            var batch = await receiver.ReceiveMessagesAsync(maxMessages: 50,
                maxWaitTime: TimeSpan.FromSeconds(2), cancellationToken: ct);
            if (batch.Count == 0) break;

            foreach (var msg in batch)
            {
                if (msg.SequenceNumber == sequenceNumber)
                {
                    try
                    {
                        var resend = new ServiceBusMessage(msg.Body)
                        {
                            ContentType = msg.ContentType,
                            Subject = msg.Subject,
                            MessageId = msg.MessageId
                        };
                        await sender.SendMessageAsync(resend, ct);
                        await receiver.CompleteMessageAsync(msg, ct);
                        replayed++;
                        found = true;
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Replay failed for seq={Seq} in {Subscription}", sequenceNumber, subscription);
                        await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
                        failed++;
                        found = true;
                    }
                }
                else
                {
                    await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
                }
            }
        }

        logger.LogWarning("DLQ replay-one: user={User} subscription={Subscription} seq={Seq} replayed={Replayed} failed={Failed} found={Found}",
            user, subscription, sequenceNumber, replayed, failed, found);

        if (!found) return NotFound(new { message = "Sequence number not found in DLQ" });
        return Ok(new DlqReplayResult { Replayed = replayed, Failed = failed });
    }

    [HttpPost("outbox/{id:int}/retry")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> RetryOutboxRow(int id, CancellationToken ct)
    {
        var row = await db.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row is null) return NotFound();
        if (row.ProcessedAt is not null) return BadRequest("Row already processed");

        row.Attempts = 0;
        row.LastError = null;
        row.ClaimedBy = null;
        row.ClaimedUntil = null;
        await db.SaveChangesAsync(ct);

        logger.LogWarning("Outbox retry reset: user={User} rowId={RowId}",
            User.Identity?.Name ?? "unknown", id);

        return NoContent();
    }

    // Topic has RequiresDuplicateDetection=true; reusing the original MessageId causes
    // the replay to be silently dropped within the dedup window. Downstream consumers
    // guard idempotency at the DB layer (unique AttemptId), not MessageId, so a fresh
    // MessageId is safe. Keep the original in ApplicationProperties for correlation.
    private static ServiceBusMessage BuildReplayMessage(ServiceBusReceivedMessage msg)
    {
        var resend = new ServiceBusMessage(msg.Body)
        {
            ContentType = msg.ContentType,
            Subject = msg.Subject,
            MessageId = $"replay-{Guid.NewGuid():N}"
        };
        if (!string.IsNullOrEmpty(msg.MessageId))
            resend.ApplicationProperties["OriginalMessageId"] = msg.MessageId;
        return resend;
    }

    private static string Preview(byte[] body)
    {
        if (body.Length == 0) return string.Empty;
        var text = Encoding.UTF8.GetString(body);
        return text.Length > 500 ? text[..500] + "…" : text;
    }
}

