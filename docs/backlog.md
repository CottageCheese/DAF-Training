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

### OpenTelemetry trace export to Tempo/Jaeger — shipped 2026-12-26
- AppHost now boots `grafana/tempo:2.6.1` + `grafana/grafana:11.3.0`. api/web/admin get `OTEL_EXPORTER_OTLP_ENDPOINT` pointed at Tempo's OTLP gRPC receiver. Grafana datasource pre-provisioned via `observability/grafana-datasources.yaml`, anonymous Admin, no login form. See `docs/observability.md#local-dev-traces-tempo--grafana-via-aspire`.

### `dotnet user-jwts` for local dev
- Replace hand-rolled JWT seeding for Postman/manual local hits.
- Scope: docs only; no code change.

## Security — follow-ups from 2026-12-26 review

### Register race `DbUpdateException` catch too broad
- `AuthController.Register` catches any `DbUpdateException` → 409. Transient SQL faults would mis-map.
- Fix: inspect `SqlException.Number` for 2601/2627 (unique index violation) before mapping to 409; rethrow otherwise.
- Low priority — current behaviour fails safe (409 is never a 500).

### Register race: Identity duplicate errors previously surfaced as 400 (fixed 2026-12-26)
- `UserManager.CreateAsync` re-validates uniqueness and returns `IdentityResult.Failed` with `DuplicateUserName`/`DuplicateEmail` before `DbUpdateException` ever fires, so the racing loser used to get 400 (`"Username ... is already taken"`), not 409. Found via `Register_ConcurrentSameEmail_YieldsExactlyOneSuccess_RestConflict`.
- Fix shipped: map those two error codes to 409 in `AuthController.Register`; `DbUpdateException` path retained as backstop for unique-index violations on other columns.

### Email header injection (certificate email) — fixed 2026-12-26
- `MailKitSmtpEmailSender` now strips CR/LF from `trainingTitle` before interpolating into `Subject`. Covered by `SendCertificateEmailAsync_StripsCrLf_FromTrainingTitleInSubject` (MailHog emulator; asserts no CR/LF in Subject and no `Bcc` header added).

### Integration tests missing for recent fixes (closed 2026-12-26)
- `Register_ConcurrentSameEmail_YieldsExactlyOneSuccess_RestConflict` — 8 parallel registers, asserts exactly one 200 and rest 409 (no 400/5xx). Flushed out the Identity-duplicate-as-400 bug above.
- `SendCertificateEmailAsync_EncodesHtml_WhenDisplayNameAndTitleContainMarkup` — MailHog emulator, crafted `<a href="...">` and `<script>` in display name / title; asserts raw markup absent and HTML-encoded form present.

## Known test gaps

- Playwright a11y pre-push step skipped unless all four dev servers already running. CI still runs it. Fine as-is.
