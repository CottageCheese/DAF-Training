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
