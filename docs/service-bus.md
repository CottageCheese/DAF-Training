# Azure Service Bus

## Overview

When a training-taker submits an attempt the API publishes a `TrainingAttemptCompletedEvent` to an Azure Service Bus topic. A background subscriber processes the event asynchronously — the HTTP response is returned to the user before the subscriber runs.

**Event flow:**

```
POST /api/trainings/attempts/{id}/submit
    → score saved to database
    → TrainingAttemptCompletedEvent published to topic: training-events
    → HTTP 200 returned to caller

    [background — decoupled from HTTP request]
    └── training-result-notification subscription
            writes TrainingAuditLog row + logs result stub
```

**When Service Bus is disabled** (empty `ConnectionStrings:ServiceBus`): a no-op `NullTrainingEventPublisher` is registered. The app runs normally without the audit log side-effect. No SDK is loaded, no background threads start.

---

## Prerequisites

- [Docker Desktop](https://www.docker.com/products/docker-desktop/) — required for the local emulator

---

## Local Setup — Azure Service Bus Emulator

Microsoft ships an official emulator that uses the same SDK and connection string format as production Azure.

### 1. Start the emulator

The emulator requires a SQL Server companion container. Use the provided compose file from the **repo root**:

```bash
docker compose -f docker-compose.servicebus.yml up -d
```

This starts:
- `sb-sqlserver` — Azure SQL Edge on port 1433 (backing store for the emulator)
- `sb-emulator` — Service Bus emulator on port 5672, config mounted from `docs/service-bus-emulator-config.json`

Pre-created on first run:
- Topic: `training-events`
- Subscription: `training-result-notification`

Stop with `docker compose -f docker-compose.servicebus.yml down`.

> Running the emulator alone (without the SQL sidecar) exits with code 139. The `SqlServer.ConnectionString` block in `service-bus-emulator-config.json` points at the `sqlserver` service hostname on the compose network.

### 2. Set the connection string

```bash
dotnet user-secrets set "ConnectionStrings:ServiceBus" \
  "Endpoint=sb://localhost;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;" \
  --project TrainingProject.Api
```

> `appsettings.json` already has `"ServiceBus": ""` as a placeholder. Never commit a real connection string there.

### 3. Run the API

```bash
cd TrainingProject.Api && dotnet run
```

No errors at startup = emulator connected. If the emulator is unreachable the `ServiceBusClient` surfaces errors when it first tries to send (not at startup).

---

## Verify It Is Working

Submit a training attempt (via the MVC app or Swagger at `https://localhost:7001/swagger`). Within a second the API logs should show:

```
info: TrainingProject.Api.Messaging.ServiceBusTrainingEventPublisher[0]
      Published TrainingAttemptCompletedEvent for attempt 42

info: TrainingProject.Api.Messaging.TrainingCompletionConsumer[0]
      RESULT NOTIFICATION [stub] — 'Alice' completed 'History Training': 8/10 (80.0%)
```

A `TrainingAuditLog` row is also written with the pass/fail verdict (threshold from `Training.PassingScorePercent`, default 70%).

**If publish fails** (emulator stopped mid-run): the API logs an `Error` but the training result is still returned to the caller. The score is already committed to the database.

**If audit write fails**: the consumer abandons the message so Service Bus redelivers it.

---

## Production / Azure

Use an Azure Service Bus **Standard tier** namespace (Basic tier does not support topics/subscriptions).

Create the required resources:

```bash
az servicebus namespace create --name daf-training-sb --resource-group <rg> --sku Standard
az servicebus topic create --name training-events --namespace-name daf-training-sb --resource-group <rg> \
    --enable-duplicate-detection true --duplicate-detection-history-time-window PT5M
az servicebus topic subscription create --name training-result-notification --topic-name training-events --namespace-name daf-training-sb --resource-group <rg>
```

Set the connection string in Azure App Service configuration or Key Vault (never in `appsettings.json`):

```
ConnectionStrings__ServiceBus=Endpoint=sb://daf-training-sb.servicebus.windows.net/;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=...
```

No code change is required — the same `ServiceBusTrainingEventPublisher` and consumer run against real Azure.

---

## How the Code Works

| File | Role |
|------|------|
| `TrainingProject.Contracts/ITrainingEventPublisher.cs` | Interface — lives in Contracts so `TrainingService` (Domain) can depend on it without referencing Api |
| `TrainingProject.Contracts/TrainingAttemptCompletedEvent.cs` | Message contract — flat record with all data consumer needs |
| `TrainingProject.Contracts/NullTrainingEventPublisher.cs` | No-op registered when connection string is empty (CI, tests) |
| `TrainingProject.Api/Messaging/ServiceBusTrainingEventPublisher.cs` | Serialises event to JSON and sends to `training-events` topic. Sets `MessageId = "attempt-{id}"` for idempotency |
| `TrainingProject.Api/Messaging/TrainingCompletionConsumer.cs` | `BackgroundService` — reads `training-result-notification` subscription, writes `TrainingAuditLog`, logs result stub |

`Program.cs` registration:

```csharp
var serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
if (!string.IsNullOrWhiteSpace(serviceBusConnection))
{
    builder.Services.AddSingleton(new ServiceBusClient(serviceBusConnection));
    builder.Services.AddSingleton<ITrainingEventPublisher, ServiceBusTrainingEventPublisher>();
    builder.Services.AddHostedService<TrainingCompletionConsumer>();
}
else
{
    builder.Services.AddSingleton<ITrainingEventPublisher, NullTrainingEventPublisher>();
}
```

`ServiceBusClient` is Singleton — the SDK is thread-safe and manages connection pooling internally.

---

## Admin: health + DLQ replay

The Admin site exposes an operator view at **`/Messaging/Health`** (nav link "Messaging") backed by API endpoints under `/api/admin/messaging` (Admin role required).

| Endpoint | Purpose |
|------|------|
| `GET  /api/admin/messaging/stats` | Outbox counters (pending, claimed, poisoned, processed-last-hour, oldest-unprocessed-age, avg-dispatch-lag) + top 20 poisoned rows + Service Bus subscription runtime props (active + DLQ counts) |
| `GET  /api/admin/messaging/dlq/{subscription}?take=N` | Peek top N dead-lettered messages (non-destructive — PeekMessagesAsync) with body preview + reason/description |
| `POST /api/admin/messaging/dlq/{subscription}/replay/{sequenceNumber}` | Replay single DLQ message by sequence number. Receives PeekLock → resends body to topic → completes. Non-matching messages in the batch are abandoned (returned to DLQ) |
| `POST /api/admin/messaging/dlq/{subscription}/replay-all` | Drain loop: receive → resend → complete each DLQ message. Abandons on resend failure so no data is lost |
| `POST /api/admin/messaging/outbox/{id}/retry` | Reset a poisoned outbox row (`Attempts=0`, `LastError=null`, claim cleared) so the dispatcher retries it |

**Safety:**
- Replay uses `ReceiveMode.PeekLock` + explicit Complete only after successful resend. If the resend fails the message is Abandoned and stays in DLQ.
- All mutating actions log a warning with the admin user name + action for ad-hoc audit.
- When `ConnectionStrings:ServiceBus` is empty, stats returns outbox-only state; DLQ/replay endpoints return 503.

`ServiceBusAdministrationClient` is registered alongside `ServiceBusClient` (same connection string) to read subscription runtime properties.

---

## Outbox cleanup

Processed outbox rows are kept for operator visibility (replay stats, dispatch-lag metrics) and then purged by a background job.

| Config key | Default | Notes |
|------|------|------|
| `Outbox:Cleanup:Retention` | `7.00:00:00` (7 days) | TimeSpan; rows with `ProcessedAt < now - Retention` are deleted |
| `Outbox:Cleanup:Interval` | `01:00:00` (1 hour) | How often `OutboxCleanupHostedService` runs |
| `Outbox:Cleanup:BatchSize` | `1000` | Max rows deleted per SQL statement; the host drains repeated batches each tick until the table is below retention, then sleeps `Interval`. Caps lock duration, not throughput. |

Only processed rows are purged (`ProcessedAt != null`). Unprocessed and poisoned rows are never auto-deleted — they must be resolved via the admin retry endpoint. The job runs only when Service Bus is configured (same gate as the dispatcher).

### Admin audit retention

`AdminActionAuditLog` (DLQ replays, outbox retries/discards) is swept by a separate always-on background job — independent of Service Bus config, since the audit table exists either way.

| Config key | Default | Notes |
|------|------|------|
| `AdminAudit:Cleanup:Retention` | `90.00:00:00` (90 days) | `OccurredAt < now - Retention` rows are deleted |
| `AdminAudit:Cleanup:Interval` | `06:00:00` (6 hours) | How often `AdminAuditCleanupHostedService` runs |
| `AdminAudit:Cleanup:BatchSize` | `1000` | Max rows deleted per SQL statement; host drains repeated batches each tick until the table is below retention. |

---

## Consumer concurrency

| Config key | Default | Notes |
|------|------|------|
| `Messaging:Consumer:MaxConcurrentCalls` | `2` | Parallel in-flight messages per `ServiceBusProcessor`. Raise for CPU-light consumers; lower if downstream (DB, email) saturates. |
| `Messaging:Consumer:PrefetchCount` | `0` | Messages pulled into the client buffer ahead of processing. Non-zero reduces round-trips on high-throughput topics but increases redelivery risk on crash. |

Applied uniformly to every `SubscriptionConsumerBase`. To tune per-consumer, change the type to accept its own `IOptions<MessagingConsumerOptions>` under a dedicated section.

---

## Adding a new subscription

Topic + subscription names live in `TrainingProject.Api/Messaging/MessagingTopology.cs`. Add a third fan-out consumer:

1. **Topology** — add the subscription constant and include it in `Subscriptions`:
   ```csharp
   public const string MyNewSubscription = "training-my-new-thing";
   public static readonly string[] Subscriptions = { ..., MyNewSubscription };
   ```
   Admin stats, DLQ peek, and replay-all iterate `Subscriptions`; adding it here is enough to light up the UI.
2. **Emulator config** — append the subscription to `docs/service-bus-emulator-config.json` so local runs auto-create it. Production/Azure must be provisioned the same way.
3. **Consumer** — add a `BackgroundService` inheriting `SubscriptionConsumerBase<TEvent>`; pass `MessagingTopology.TopicName` + the new constant to the base ctor. Inject `IOptions<MessagingConsumerOptions>` for concurrency.
4. **Processor** — add a scoped processor class holding the handler logic. Register in `Program.cs` alongside the existing consumers (inside the `ConnectionStrings:ServiceBus` gate).
5. **Idempotency** — pick a dedup key for your handler (e.g. a unique DB index) so redelivery after a crash is safe. Do not rely on topic-level dedup alone: replay rewrites `MessageId` on purpose (see `BuildReplayMessage`).
6. **Tests** — add a `Category=Emulator` test under `TrainingProject.Api.Tests/Messaging` mirroring `TrainingCompletionProcessorTests`.

## Metrics

Meter name: `TrainingProject.Api.Messaging` (version `1.0.0`). Counters emitted by `OutboxDispatchJob`:

| Instrument | Unit | Tags | Meaning |
|------------|------|------|---------|
| `outbox.rows.dispatched` | `{row}` | `event_type` | Rows successfully published to Service Bus |
| `outbox.rows.failed` | `{row}` | `event_type`, `transient` | Dispatch failures (any exception); `transient=true` means the attempt was not burned |
| `outbox.rows.poisoned` | `{row}` | `event_type` | Transitions into the poisoned state (`Attempts == MaxAttempts`) — the one-shot companion to EventId 9001 |
| `outbox.rows.retried` | `{row}` | `event_type` | Admin-initiated resets via `POST /api/admin/messaging/outbox/{id}/retry`. A high `retried / poisoned` ratio means the same rows keep re-poisoning — the root cause is not fixed. |
| `dlq.messages.replayed` | `{message}` | `subscription`, `mode` (`all`\|`one`) | DLQ messages resubmitted to the topic via admin replay |
| `dlq.messages.replay_failed` | `{message}` | `subscription`, `mode` | Admin replay attempts that threw — message abandoned, stays in DLQ |
| `outbox.rows.discarded` | `{row}` | `event_type` | Admin-initiated discards via `POST /api/admin/messaging/outbox/{id}/discard` — row marked processed with `LastError="DISCARDED by admin: …"` and never dispatched. Use when a poisoned payload is genuinely unrecoverable. Discarded rows are swept by `OutboxCleanupJob` under the standard retention window (they set `ProcessedAt`, so no separate retention knob is needed). |

### OpenTelemetry pipeline

`Program.cs` registers a full OTel metrics + tracing pipeline. The meter above is always registered so `dotnet-counters monitor --name TrainingProject.Api --counters TrainingProject.Api.Messaging` works out of the box. Alongside the custom meter the pipeline includes:

- **Metrics**: ASP.NET Core, HttpClient, .NET runtime (GC, threads, exceptions)
- **Tracing**: ASP.NET Core, HttpClient

The OTLP exporter is **off by default**. It only attaches when either configuration key resolves to a non-empty value:

| Source | Key |
|--------|-----|
| `appsettings*.json` / env (`Otel__OtlpEndpoint`) | `Otel:OtlpEndpoint` |
| Env var | `OTEL_EXPORTER_OTLP_ENDPOINT` |

Set either to e.g. `http://otel-collector:4317` in deployed environments. Dev/test runs leave both unset so nothing is exported — observe locally via `dotnet-counters` instead. Service name defaults to `TrainingProject.Api`; override with `Otel:ServiceName`.

## Health check endpoint

`GET /health/messaging` (anonymous, same host as the API) returns:

| Status | Meaning |
|--------|---------|
| `Healthy` | Service Bus reachable, topic exists, no poisoned outbox rows (or Service Bus disabled entirely) |
| `Degraded` | Service Bus OK but ≥1 poisoned outbox row — pair with EventId 9001 alert to triage |
| `Unhealthy` | Topic missing or `ServiceBusAdministrationClient` throws on `TopicExistsAsync` |

Response body exposes `poisonedOutboxRows`, `serviceBusConfigured`, and `topicExists` for dashboards. Uses the existing `IHealthChecksBuilder`; filter by tag `messaging`.

## Poison alerting

When the dispatcher increments `Attempts` to `OutboxDispatchJob.MaxAttempts` (10), it emits `LogCritical` with stable `EventId(9001, "OutboxRowPoisoned")`. Alert sinks (Serilog, App Insights, Sentry) key off the event id rather than the message string, so renaming the log text does not break alerting.

Transient Service Bus faults (`ServiceBusException.IsTransient`) do not increment attempts, so transient outages cannot poison rows.

The alert fires **once**, on the transition `Attempts: 9 → 10`. A row left at `Attempts == MaxAttempts` is excluded from the claim query and will never be re-dispatched; it only re-enters play via the admin `RetryOutbox` endpoint, which resets `Attempts` to 0 and restarts the normal lifecycle. So there is no re-alert path for a stuck row — monitor the `Outbox.Poisoned` gauge on the admin health page alongside the EventId alert.
