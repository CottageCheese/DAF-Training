# Certificate Issuance Showcase

End-to-end async certificate issuance driven by the existing Azure Service Bus topic. Demonstrates topic fan-out, QuestPDF rendering, Azure Blob Storage, and SMTP email in a single feature.

## Flow

```
POST /api/trainings/attempts/{id}/submit
    → score saved
    → TrainingAttemptCompletedEvent → topic: training-events
    → HTTP 200 returned

    [two parallel subscribers — topic fan-out]
    ├── training-result-notification → TrainingAuditLog (existing)
    └── training-certificate         → CertificateIssuanceConsumer (new)
            → CertificateIssuanceProcessor.ProcessAsync(evt)
                1. Already issued? (IssuedCertificates.AttemptId) → skip
                2. Below passing threshold? → skip
                3. User missing / no email? → skip
                4. Render PDF (QuestPDF)
                5. Upload to Azure Blob → SAS URL (7-day expiry)
                6. Send email (MailKit SMTP) with download link
                7. Insert IssuedCertificate row (idempotency guard)
```

Idempotency: unique index on `IssuedCertificates.AttemptId` + explicit duplicate check before work. Service Bus redelivery or restart-mid-processing never issues twice.

## Local Setup

### 1. Service Bus emulator
Already covered in `docs/service-bus.md`. The emulator config (`docs/service-bus-emulator-config.json`) now pre-creates the `training-certificate` subscription alongside `training-result-notification`.

If the emulator is already running from an earlier session, recreate the containers to pick up the new subscription:

```bash
docker compose -f docker-compose.servicebus.yml down
docker compose -f docker-compose.servicebus.yml up -d
```

### 2. Azurite (Blob storage)

```bash
docker run -d -p 10000:10000 --name azurite mcr.microsoft.com/azure-storage/azurite azurite-blob --blobHost 0.0.0.0
```

No connection string needed — `Program.cs` falls back to `UseDevelopmentStorage=true` (the well-known Azurite dev key) when `ConnectionStrings:BlobStorage` is empty. The `certificates` container is created on first boot.

To browse blobs, use [Microsoft Azure Storage Explorer](https://azure.microsoft.com/en-us/products/storage/storage-explorer) → **Attach to a local emulator**.

### 3. SMTP — Papercut

```bash
docker run -d -p 1025:25 -p 2525:80 --name papercut changemakerstudiosus/papercut-smtp
```

Browse captured emails at <http://localhost:2525>.

Then set the host (port 1025 is already the default in `appsettings.json`):

```bash
dotnet user-secrets set "Smtp:Host" "localhost" --project TrainingProject.Api
```

Leave `Smtp:Host` empty to use `NullEmailSender` (logs the would-be email instead of sending).

### 4. Run the API

```bash
cd TrainingProject.Api && dotnet run
```

Startup logs should show the hosted services registered for both `TrainingCompletionConsumer` and `CertificateIssuanceConsumer`.

## Demo Steps

1. Log in as a seeded user (`admin@training.local` / `Admin123!` works too).
2. Take a training with `PassingScorePercent = 70` (seeded trainings all use 70).
3. Score above the threshold.
4. Within ~1 second:
   - Papercut UI (<http://localhost:2525>) shows a new email: *Your certificate for "..."*
   - Click the download link → SAS URL → PDF opens.
5. Submit the same attempt again (or restart the API mid-flight) — no duplicate certificate, no duplicate email.
6. Score below 70 → audit log still written, but no certificate, no email.

## Configuration Reference

| Setting | Default | Purpose |
|---|---|---|
| `ConnectionStrings:ServiceBus` | empty | Enables **both** consumers + certificate pipeline. Empty → everything is a no-op. |
| `ConnectionStrings:BlobStorage` | empty → Azurite | Azure Blob connection string. Only consulted when ServiceBus is set. |
| `Certificates:ContainerName` | `certificates` | Blob container (auto-created). |
| `Smtp:Host` | empty → NullEmailSender | SMTP host. When empty, email is logged not sent. |
| `Smtp:Port` | 1025 | Papercut default. 587 for StartTLS. |
| `Smtp:UseSsl` | false | True → `SecureSocketOptions.StartTls`. |
| `Smtp:Username` / `Smtp:Password` | empty | Omit auth when both empty. |
| `Smtp:FromEmail` / `Smtp:FromName` | `no-reply@daf-training.local` / `DAF Training` | Sender identity. |

## Production

- Service Bus Standard (Basic has no topics). Add subscription:

  ```bash
  az servicebus topic subscription create \
    --name training-certificate --topic-name training-events \
    --namespace-name daf-training-sb --resource-group <rg>
  ```

- Real Azure Storage account for `ConnectionStrings:BlobStorage`. SAS URLs are generated against the account key embedded in the connection string.
- Real SMTP relay (SendGrid, Microsoft 365 SMTP, etc). Set `Smtp:UseSsl=true` for StartTLS on port 587.

## Files

| File | Role |
|---|---|
| `TrainingProject.Domain/Models/Domain/IssuedCertificate.cs` | Entity — unique index on `AttemptId` enforces idempotency |
| `TrainingProject.Api/Certificates/CertificateRenderModel.cs` | Immutable record passed to the renderer |
| `TrainingProject.Api/Certificates/QuestPdfCertificateRenderer.cs` | A4 landscape certificate, Lato font (shipped with QuestPDF; no system font dependency) |
| `TrainingProject.Api/Certificates/AzureBlobCertificateStore.cs` | Uploads PDF, returns 7-day SAS URL when key available |
| `TrainingProject.Api/Certificates/MailKitSmtpEmailSender.cs` | MailKit 4.x LTS |
| `TrainingProject.Api/Certificates/NullEmailSender.cs` | Fallback when `Smtp:Host` empty |
| `TrainingProject.Api/Messaging/CertificateIssuanceProcessor.cs` | Core logic — unit-testable, no Service Bus dependency |
| `TrainingProject.Api/Messaging/CertificateIssuanceConsumer.cs` | Thin `BackgroundService` wrapper; deserializes message, delegates, completes/abandons |
