# Backlog

Deferred work with rationale. Updated 2026-12-26.

## Modernization — deferred (not cheap after inspection)

### JSON source generators (`[JsonSerializable]`)
- Status: deferred
- Rationale: non-AOT MVC app. Minimal real perf gain. Risks: `PagedResult<T>` is open-generic (needs closed instantiations declared); source-gen enum/polymorphism semantics differ subtly from reflection. Fallback through `TypeInfoResolverChain` possible but muddies the win.
- Revisit when: migrating API to AOT, or measuring a serialization hotspot.

### OutputCache for training list
- Status: deferred
- Rationale: `TrainingService.GetActiveTrainingsAsync` already caches via `IDistributedCache` with key `ActiveTrainingsCacheKey`. Admin writes bust it via `cache.RemoveAsync(ct)`. Adding HTTP OutputCache = second layer requiring separate tag-based eviction. Churn without measured gain.
- Revisit when: profiling shows the serialization/controller-pipeline cost is a hotspot above the domain cache.

## Modernization — candidates not yet attempted

### SignalR for admin DLQ realtime
- Replace admin DLQ page polling with push updates from `OutboxDispatcher` / `SubscriptionConsumerBase` error paths.
- Scope: hub in `TrainingProject.Api`, client in `TrainingProject.Web.Admin`.

### Dapr sidecars
- Candidate for the Service Bus + Blob + SMTP integration points to decouple from Azure SDK.
- Risk: large; conflicts with Aspire orchestration already in place. Low priority.

### OpenTelemetry trace export to Tempo/Jaeger
- Serilog + metrics already in `ServiceDefaults`. Traces currently exported to OTLP endpoint but no persistent backend wired in dev.
- Scope: AppHost Tempo container + Grafana dashboard.

### `dotnet user-jwts` for local dev
- Replace hand-rolled JWT seeding for Postman/manual local hits.
- Scope: docs only; no code change.

## Security — follow-ups from 2026-12-26 review

### Register race `DbUpdateException` catch too broad
- `AuthController.Register` catches any `DbUpdateException` → 409. Transient SQL faults would mis-map.
- Fix: inspect `SqlException.Number` for 2601/2627 (unique index violation) before mapping to 409; rethrow otherwise.
- Low priority — current behaviour fails safe (409 is never a 500).

### Email header injection (certificate email)
- `message.Subject = $"Your certificate for \"{trainingTitle}\""` stays raw. MailKit likely rejects CR/LF in headers already, but worth an explicit strip.
- Fix: strip `\r\n` from `trainingTitle` before interpolating into Subject.

### Integration tests missing for recent fixes
- No test for register-race → 409 (concurrent register with same email).
- No test for certificate email HTML encoding (crafted `DisplayName` with `<a>`).

## Known test gaps

- Playwright a11y pre-push step skipped unless all four dev servers already running. CI still runs it. Fine as-is.
