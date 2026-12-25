using System.Security.Claims;
using System.Text;
using Azure.Messaging.ServiceBus;
using Azure.Messaging.ServiceBus.Administration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TrainingProject.Api.Messaging;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;

namespace TrainingProject.Api.Controllers;

[ApiController]
[Route("api/admin/messaging")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
public class AdminMessagingController(
    ApplicationDbContext db,
    ILogger<AdminMessagingController> logger,
    ServiceBusClient? serviceBusClient = null,
    ServiceBusAdministrationClient? adminClient = null) : ControllerBase
{
    private const int MaxReplayCount = 5000;
    private static readonly TimeSpan MaxReplayWallClock = TimeSpan.FromSeconds(60);

    [HttpGet("stats")]
    [ProducesResponseType(typeof(MessagingHealthViewModel), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetStats(CancellationToken ct)
    {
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

        // Bounded sample: cap materialised rows so a busy outbox doesn't dominate the stats call.
        // EF.Functions.DateDiffSecond is SQL Server only; SQLite tests force a client-side compute,
        // so we bound the sample instead of streaming every processed row into memory.
        const int LagSampleSize = 5000;
        var lagRows = await db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt >= hourAgo)
            .OrderByDescending(m => m.ProcessedAt)
            .Take(LagSampleSize)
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
            foreach (var sub in MessagingTopology.Subscriptions)
            {
                try
                {
                    var props = await adminClient.GetSubscriptionRuntimePropertiesAsync(MessagingTopology.TopicName, sub, ct);
                    vm.Subscriptions.Add(new DlqSubscriptionStatsViewModel
                    {
                        Topic = MessagingTopology.TopicName,
                        Subscription = sub,
                        ActiveMessageCount = props.Value.ActiveMessageCount,
                        DeadLetterMessageCount = props.Value.DeadLetterMessageCount
                    });
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to read runtime props for {Topic}/{Sub}", MessagingTopology.TopicName, sub);
                }
            }
        }

        return Ok(vm);
    }

    [HttpGet("dlq/{subscription}")]
    [ProducesResponseType(typeof(List<DlqMessageViewModel>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PeekDlq(string subscription, [FromQuery] int take = 20, CancellationToken ct = default)
    {
        if (!MessagingTopology.Subscriptions.Contains(subscription)) return NotFound();
        if (serviceBusClient is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        take = Math.Clamp(take, 1, 100);

        await using var receiver = serviceBusClient.CreateReceiver(MessagingTopology.TopicName, subscription,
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
    [EnableRateLimiting("dlq-replay")]
    [ProducesResponseType(typeof(DlqReplayResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ReplayAllDlq(string subscription, CancellationToken ct)
    {
        if (!MessagingTopology.Subscriptions.Contains(subscription)) return NotFound();
        if (serviceBusClient is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        await using var receiver = serviceBusClient.CreateReceiver(MessagingTopology.TopicName, subscription,
            new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter,
                ReceiveMode = ServiceBusReceiveMode.PeekLock
            });
        await using var sender = serviceBusClient.CreateSender(MessagingTopology.TopicName);

        var replayed = 0;
        var failed = 0;
        // NameIdentifier GUID — Identity.Name on the API JWT principal is the
        // email claim (PII) and would get exported to OTLP/Azure Monitor via
        // the logger provider. The audit SQL row keeps the readable UserName.
        var user = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown";

        // Bound a single replay-all call: either MaxReplayCount processed or MaxReplayWallClock
        // elapsed, whichever comes first. Prevents an unbounded loop against a poisoned
        // redelivery storm; operator can re-invoke to continue draining.
        var deadline = DateTime.UtcNow + MaxReplayWallClock;
        var bounded = false;
        while (!ct.IsCancellationRequested)
        {
            if (replayed + failed >= MaxReplayCount || DateTime.UtcNow >= deadline)
            {
                bounded = true;
                break;
            }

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
                    OutboxDispatchJob.DlqReplayedCounter.Add(1,
                        new KeyValuePair<string, object?>("subscription", subscription),
                        new KeyValuePair<string, object?>("mode", "all"));
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Replay failed for {MessageId} in {Subscription}", msg.MessageId, subscription);
                    await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
                    failed++;
                    OutboxDispatchJob.DlqReplayFailedCounter.Add(1,
                        new KeyValuePair<string, object?>("subscription", subscription),
                        new KeyValuePair<string, object?>("mode", "all"));
                }
            }
        }

        logger.LogWarning("DLQ replay-all: user={User} subscription={Subscription} replayed={Replayed} failed={Failed} bounded={Bounded}",
            user, subscription, replayed, failed, bounded);

        await WriteAuditAsync("DlqReplayAll", subscription,
            success: failed == 0,
            notes: $"replayed={replayed} failed={failed} bounded={bounded}",
            ct);

        return Ok(new DlqReplayResult { Replayed = replayed, Failed = failed, Bounded = bounded });
    }

    [HttpPost("dlq/{subscription}/replay/{sequenceNumber:long}")]
    [EnableRateLimiting("dlq-replay")]
    [ProducesResponseType(typeof(DlqReplayResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ReplayOne(string subscription, long sequenceNumber, CancellationToken ct)
    {
        if (!MessagingTopology.Subscriptions.Contains(subscription)) return NotFound();
        if (serviceBusClient is null) return StatusCode(StatusCodes.Status503ServiceUnavailable, "Service Bus not configured");

        await using var peekReceiver = serviceBusClient.CreateReceiver(MessagingTopology.TopicName, subscription,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });

        // Confirm the target is still in the DLQ before locking anything; cheap + non-destructive.
        var peeked = await peekReceiver.PeekMessageAsync(fromSequenceNumber: sequenceNumber, cancellationToken: ct);
        if (peeked is null || peeked.SequenceNumber != sequenceNumber)
            return NotFound(new { message = "Sequence number not found in DLQ" });

        await using var receiver = serviceBusClient.CreateReceiver(MessagingTopology.TopicName, subscription,
            new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter,
                ReceiveMode = ServiceBusReceiveMode.PeekLock
            });
        await using var sender = serviceBusClient.CreateSender(MessagingTopology.TopicName);

        var replayed = 0;
        var failed = 0;
        var found = false;
        var user = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown";

        // No SDK API to receive by sequence number on DLQ — we receive in batches and abandon
        // non-matches. Peek above guards against a doomed scan when the target is already gone.
        // Once found, abandon the rest of the current batch eagerly rather than waiting for lock expiry.
        for (var pass = 0; pass < 20 && !found && !ct.IsCancellationRequested; pass++)
        {
            var batch = await receiver.ReceiveMessagesAsync(maxMessages: 50,
                maxWaitTime: TimeSpan.FromSeconds(2), cancellationToken: ct);
            if (batch.Count == 0) break;

            for (var i = 0; i < batch.Count; i++)
            {
                var msg = batch[i];
                if (msg.SequenceNumber == sequenceNumber)
                {
                    try
                    {
                        await sender.SendMessageAsync(BuildReplayMessage(msg), ct);
                        await receiver.CompleteMessageAsync(msg, ct);
                        replayed++;
                        OutboxDispatchJob.DlqReplayedCounter.Add(1,
                            new KeyValuePair<string, object?>("subscription", subscription),
                            new KeyValuePair<string, object?>("mode", "one"));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Replay failed for seq={Seq} in {Subscription}", sequenceNumber, subscription);
                        await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
                        failed++;
                        OutboxDispatchJob.DlqReplayFailedCounter.Add(1,
                            new KeyValuePair<string, object?>("subscription", subscription),
                            new KeyValuePair<string, object?>("mode", "one"));
                    }
                    found = true;

                    // Release remaining locked messages in this batch straight away.
                    for (var j = i + 1; j < batch.Count; j++)
                        await receiver.AbandonMessageAsync(batch[j], cancellationToken: ct);
                    break;
                }

                await receiver.AbandonMessageAsync(msg, cancellationToken: ct);
            }
        }

        logger.LogWarning("DLQ replay-one: user={User} subscription={Subscription} seq={Seq} replayed={Replayed} failed={Failed} found={Found}",
            user, subscription, sequenceNumber, replayed, failed, found);

        await WriteAuditAsync("DlqReplayOne", $"{subscription}#{sequenceNumber}",
            success: found && failed == 0,
            notes: found ? $"replayed={replayed} failed={failed}" : "not found",
            ct);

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

        var priorAttempts = row.Attempts;
        var priorError = row.LastError;
        row.Attempts = 0;
        row.LastError = null;
        row.ClaimedBy = null;
        row.ClaimedUntil = null;
        await db.SaveChangesAsync(ct);

        OutboxDispatchJob.RetriedCounter.Add(1,
            new KeyValuePair<string, object?>("event_type", row.EventType));
        logger.LogWarning(
            "Outbox retry reset: user={User} rowId={RowId} eventType={EventType} priorAttempts={PriorAttempts} priorError={PriorError}",
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown", id, row.EventType, priorAttempts, priorError);

        await WriteAuditAsync("OutboxRetry", $"row:{id}",
            success: true,
            notes: $"eventType={row.EventType} priorAttempts={priorAttempts}",
            ct);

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

    [HttpPost("outbox/{id:int}/discard")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DiscardOutboxRow(int id, CancellationToken ct)
    {
        var row = await db.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (row is null) return NotFound();
        if (row.ProcessedAt is not null) return BadRequest("Row already processed");
        if (row.Attempts < OutboxDispatchJob.MaxAttempts)
            return BadRequest("Row is not poisoned (attempts below max)");

        var priorError = row.LastError;
        row.ProcessedAt = DateTime.UtcNow;
        row.LastError = $"DISCARDED by admin: {priorError}";
        row.ClaimedBy = null;
        row.ClaimedUntil = null;
        await db.SaveChangesAsync(ct);

        OutboxDispatchJob.DiscardedCounter.Add(1,
            new KeyValuePair<string, object?>("event_type", row.EventType));
        logger.LogWarning(
            "Outbox row discarded: user={User} rowId={RowId} eventType={EventType} priorError={PriorError}",
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown", id, row.EventType, priorError);

        await WriteAuditAsync("OutboxDiscard", $"row:{id}",
            success: true,
            notes: $"eventType={row.EventType} priorError={priorError}",
            ct);

        return NoContent();
    }

    private async Task WriteAuditAsync(string action, string? target, bool success, string? notes, CancellationToken ct)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? string.Empty;
        var userName = User.Identity?.Name ?? "unknown";
        db.AdminActionAuditLogs.Add(new AdminActionAuditLog
        {
            UserId = userId,
            UserName = userName,
            Action = action,
            Target = target,
            OccurredAt = DateTime.UtcNow,
            Success = success,
            Notes = notes
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to write admin audit log for action={Action} target={Target}", action, target);
        }
    }

    // Publisher writes JSON (UTF-8). Guard against bodies that aren't valid
    // UTF-8 (something foreign dumped onto the topic, corruption) — a lossy
    // GetString would fill the preview with U+FFFD and render as mojibake.
    // Also truncate on a grapheme-cluster boundary so a surrogate pair or
    // combining mark is never split, which would otherwise render as a
    // replacement char in the admin table.
    private const int PreviewMaxChars = 500;
    private static readonly Encoding Utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static string Preview(byte[] body)
    {
        if (body.Length == 0) return string.Empty;

        string text;
        try
        {
            text = Utf8Strict.GetString(body);
        }
        catch (DecoderFallbackException)
        {
            return $"[binary, {body.Length} bytes]";
        }

        if (text.Length <= PreviewMaxChars) return text;

        var enumerator = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        var end = 0;
        while (enumerator.MoveNext())
        {
            var next = enumerator.ElementIndex + ((string)enumerator.Current).Length;
            if (next > PreviewMaxChars) break;
            end = next;
        }
        return text[..end] + "…";
    }
}

