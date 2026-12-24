# DLQ & Poisoned Outbox Runbook

Operator guide for the two failure sinks on the messaging path: **poisoned outbox rows** (publish-side, in SQL) and **dead-lettered Service Bus messages** (consume-side, in the broker). Both surface in the admin UI at `/Messaging` on the Admin site.

## The two failure sinks

| Sink                  | Where         | What put it there                                                | Visibility                                 |
|-----------------------|---------------|-------------------------------------------------------------------|--------------------------------------------|
| Poisoned outbox row   | `OutboxMessages` table, `Attempts >= MaxAttempts (10)` | `OutboxDispatchJob` couldn't publish to Service Bus after 10 non-transient failures | `/Messaging/Health` + `GET /api/admin/messaging/stats` |
| Service Bus DLQ       | `training-events/<subscription>/$DeadLetterQueue` | Consumer threw repeatedly; broker moved message after `MaxDeliveryCount` | `/Messaging/Dlq` + `GET /api/admin/messaging/dlq/{sub}` |

`MaxAttempts` lives in `OutboxDispatchJob.cs:21`. Transient `ServiceBusException` failures do **not** burn an attempt — only terminal errors (serialisation, unknown event type, auth, 4xx broker responses) drive a row toward poisoning.

## Alert hook: EventId 9001

On the transition **into** the poisoned state (`Attempts` hits `MaxAttempts`) the dispatcher emits one `LogCritical` with:

- EventId `9001` / name `OutboxRowPoisoned`
- `outbox.rows.poisoned` counter +1, tagged `event_type`

Key alerts off the EventId (App Insights: `customDimensions.EventId == 9001`; Serilog sinks: `EventId.Id == 9001`) rather than string-matching the message. It fires once per row, not once per retry — so the alert count equals the number of newly poisoned rows.

## Poisoned outbox: triage

1. **Open `/Messaging/Health`** — the "Poisoned rows" card lists the 20 most recent with `Id`, `EventType`, `LastError`, `Attempts`, `CreatedAt`.
2. **Decide: retry or discard.**
   - **Retry** if `LastError` suggests a now-fixed infra issue (Service Bus auth rotated, topology re-created, a deploy fixed a serialisation bug). Resets `Attempts = 0`, clears `LastError`, releases the claim. The background dispatcher picks it up on the next 2-second poll.
   - **Discard** if the event is stale/replayed/no longer meaningful (e.g. the attempt was deleted, the training was unpublished, the downstream consumer already got the data another way). Marks `ProcessedAt = now` and prepends `DISCARDED by admin:` to `LastError`. The row is **not** republished.
3. **Act via the UI buttons** (POST `/api/admin/messaging/outbox/{id}/retry` or `.../discard`). Both write an `AdminActionAuditLog` entry (`OutboxRetry` / `OutboxDiscard`) with the operator identity, row id, event type, and prior error — so post-incident review is available in SQL.

### What `Discard` guards against

`DiscardOutboxRow` returns `400 Bad Request` if `Attempts < MaxAttempts`. You cannot discard a row that is still in normal retry — it must be fully poisoned first. This prevents an operator from silencing a transient problem.

## Service Bus DLQ: triage

Two subscriptions can DLQ: `training-result-notification` and `training-certificate`. Both sit on topic `training-events`.

1. **Open `/Messaging/Dlq`** — peek shows up to 20 messages per subscription with `DeadLetterReason`, `DeadLetterErrorDescription`, `DeliveryCount`, and a UTF-8 body preview (bodies are JSON).
2. **Decide: replay-one or replay-all.**
   - **Replay-one** when a specific message needs to be re-processed (e.g. a late-arriving user record now exists). Pass the `SequenceNumber`.
   - **Replay-all** for bulk recovery after fixing a consumer bug. Bounded to **5000 messages or 60 seconds** per call (see `AdminMessagingController.cs:25-26`). Re-invoke to continue draining.
3. **Replay semantics** — see `BuildReplayMessage` (`AdminMessagingController.cs:342`):
   - A fresh `MessageId` is assigned (`replay-<guid>`). The topic has `RequiresDuplicateDetection=true`; reusing the original id would cause the broker to silently drop the replay inside the dedup window.
   - The original `MessageId` is preserved in `ApplicationProperties["OriginalMessageId"]` for correlation.
   - Downstream idempotency is enforced at the DB layer (`IssuedCertificates.AttemptId` unique index), **not** at the broker. Replaying a message that was already processed end-to-end is safe — the consumer short-circuits.

### Rate limiting

Both replay endpoints are rate-limited (`[EnableRateLimiting("dlq-replay")]`). A second concurrent replay-all gets `429 Too Many Requests`. This exists to prevent an operator accidentally fan-out replaying the same subscription twice.

## Counters to watch

Published via the `TrainingProject.Api.Messaging` Meter (OTLP + Azure Monitor):

| Counter                              | Tags                               | Signal                                                        |
|--------------------------------------|------------------------------------|----------------------------------------------------------------|
| `outbox.rows.dispatched`             | `event_type`                       | Steady-state publish throughput                                |
| `outbox.rows.failed`                 | `event_type`, `transient`          | Rising non-transient = heading for poisoning                   |
| `outbox.rows.poisoned`               | `event_type`                       | Transitions into poisoned — alert-grade                        |
| `outbox.rows.retried`                | `event_type`                       | Operator reset activity                                        |
| `outbox.rows.discarded`              | `event_type`                       | Operator discard activity                                      |
| `dlq.messages.replayed`              | `subscription`, `mode` (one/all)   | DLQ drain throughput                                           |
| `dlq.messages.replay_failed`         | `subscription`, `mode`             | Replay failures (broker reject, auth) — message stays in DLQ   |

`GET /api/admin/messaging/stats` surfaces current gauges (`Pending`, `ClaimedActive`, `Poisoned`, `ProcessedLastHour`, `OldestUnprocessedAgeSeconds`, `AverageDispatchLagSeconds`) alongside per-subscription DLQ counts pulled live from the broker admin API. The admin UI health page polls this.

## Common scenarios

**"Alerts firing for EventId 9001, same event type, different rows"** — a persistent non-transient fault (auth, topology, serialisation mismatch). Don't retry rows until the root cause is fixed; retries will just re-poison. Check `LastError` on the poisoned rows and look upstream.

**"DLQ growing on `training-certificate` only"** — certificate pipeline deps (SMTP, blob storage) are soft-failing to Null/Azurite in some envs; a mis-config in prod can make real SMTP the only hard failure path. Check consumer logs (`CertificateIssuanceConsumer`) for the exception; fix the dep; replay-all.

**"Replay-all returned `Bounded=true`"** — the 5000-message or 60-second cap hit before the DLQ was drained. Re-invoke. Not an error.

**"Replayed a message but nothing happened downstream"** — check idempotency: the consumer may have short-circuited because `IssuedCertificates.AttemptId` already exists. Not a bug.

## Audit trail

Every admin action (`DlqReplayAll`, `DlqReplayOne`, `OutboxRetry`, `OutboxDiscard`) writes to `AdminActionAuditLogs` with user id, target, success, and notes. Query by `UserName` or `Action` for post-incident review.
