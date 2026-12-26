# Observability

Traces, logs, and metrics are wired through a single `AddServiceDefaults()` call in each web project (Api, Web, Web.Admin). The implementation lives in `TrainingProject.ServiceDefaults/Extensions.cs` so all three apps emit a consistent envelope.

## Signals at a glance

| Signal   | Pipeline                                         | Where to look                                                  |
|----------|--------------------------------------------------|----------------------------------------------------------------|
| Traces   | OpenTelemetry (AspNetCore + HttpClient + EF + ServiceBus) | OTLP endpoint and/or Azure Monitor (both optional, gated by config) |
| Logs     | Serilog console + OTEL `ILoggerProvider` fan-out | stdout (dev), OTLP/Azure Monitor (prod)                        |
| Metrics  | OTEL AspNetCore + HttpClient + Runtime + `TrainingProject.Training` | OTLP endpoint and/or Azure Monitor                            |

## Traces

`ConfigureOpenTelemetry` adds four trace sources:

- `AddAspNetCoreInstrumentation` — one span per inbound HTTP request. Health paths (`/health`, `/alive`) are filtered out to keep volume low on a healthy instance.
- `AddHttpClientInstrumentation` — one span per outbound HTTP call. Picked up on every `HttpClient` because `ConfigureHttpClientDefaults` also calls `AddServiceDiscovery` on every client.
- `AddSource("Microsoft.EntityFrameworkCore")` — EF Core 7+ emits spans on this source for each query/command.
- `AddSource("Azure.Messaging.ServiceBus")` — Producer spans on `SendMessage`, Consumer spans on `ProcessMessage`. The SDK propagates the W3C `traceparent` + `baggage` headers via `ApplicationProperties` automatically, so outbox-dispatched messages join the originating HTTP span end-to-end.

### Business span tags

Hot spots stamp first-party tags onto `Activity.Current` so operators can filter traces by domain entity without grepping payloads. Constants live in `TrainingProject.Domain.Observability.ObservabilityTags` — renaming is a breaking change for saved dashboard queries.

| Tag                        | Stamped at                                                 | Values                      |
|----------------------------|------------------------------------------------------------|-----------------------------|
| `training.id`              | `StartAttempt`, `SubmitAttempt`, outbox dispatch, cert     | int                         |
| `training.mode`            | `StartAttempt`, `SubmitAttempt`                            | `Training`/`Competitive`/`Survey` |
| `training.question_count`  | `StartAttempt`                                             | int                         |
| `training.attempt.id`      | `StartAttempt`, `SubmitAttempt`, outbox dispatch, cert     | int                         |
| `training.attempt.score`   | `SubmitAttempt`                                            | int                         |
| `training.attempt.total`   | `SubmitAttempt`                                            | int                         |
| `training.attempt.passed`  | `SubmitAttempt`                                            | bool                        |
| `certificate.serial`       | `CertificateIssuanceProcessor` on `Issued`                 | `CERT-YYYY-NNNNNNNN`        |
| `certificate.outcome`      | `CertificateIssuanceProcessor` (all terminal paths)        | `Issued`/`AlreadyIssued`/`DidNotPass`/`UserMissing` |

Tags land on the ambient AspNetCore / ServiceBus-Consumer span — no new ActivitySource needed. Outbox row span (`outbox.dispatch_row`) is tagged as well so a single `training.attempt.id` filter spans HTTP → outbox → consumer.

### Sampling

Head sampling is a `ParentBasedSampler` wrapping `TraceIdRatioBasedSampler`:

- **Parent-based** — upstream sampling decision wins. A request already sampled by an API gateway (or by the Web/Admin cookie site when calling the API) stays whole across HTTP → Service Bus → consumer. Avoids half-traces.
- **Ratio-based on new roots** — only unparented roots roll the dice. Default ratio **1.0** (sample everything), configurable via `OTEL_TRACES_SAMPLER_ARG` (W3C/Aspire standard) or `Otel:TracesSamplerArg` (legacy key). Values clamped to `[0.0, 1.0]`.

Strategy is switchable via the standard `OTEL_TRACES_SAMPLER` env var: `always_on`, `always_off`, `traceidratio`, `parentbased_always_on`, `parentbased_always_off`, `parentbased_traceidratio` (default). Unknown values fall back to the default so a typo doesn't silently disable tracing.

Pin ratio low in prod (e.g. `0.1`) to cap OTLP/App Insights ingestion cost. Set via env var, not appsettings — the knob belongs to ops, not the build.

Head sampling cannot favour error traces — that needs tail sampling at the collector. If you deploy a Collector, add a `tail_sampling` processor with a `status_code=ERROR` policy to backfill error coverage lost to the ratio sampler.

## Logs

Serilog is the primary logger (see `ConfigureSerilog`). The provider is registered alongside — not instead of — the OTEL logger provider, so every `ILogger<T>` call fans out to both the console sink and whatever OTEL exporter is configured.

The console template is environment-conditional. In Development it dumps the full `{Properties:j}` blob for local debugging; outside Development it emits only `[Level] TraceId Message` (plus any exception). The compact form matters in containerised prod: stdout is shipped to the platform log driver, so a verbose template pays the storage cost of every enriched event twice (container-log pipeline + OTEL exporter). It also keeps request-log `ClientIp` / `UserAgent` out of container logs — OTEL stays the source of truth for the enriched event.

Enrichers add:

- `WithSpan` — stamps `TraceId` and `SpanId` from the ambient `Activity` onto every log event. This is what joins a log line to its trace in Application Insights / Grafana.
- `ActivityBaggageEnricher` (custom, defined in `Extensions.cs`) — flattens every entry in `Activity.Current.Baggage` into log properties. Combined with `UseBaggageFromUser`, this means a Service Bus consumer's log lines carry `user.id` even though the consumer never saw the HTTP request.
- `WithMachineName`, `WithEnvironmentName`, `WithProperty("Service", ...)` — standard environment/service dimensions.
- `WithExceptionDetails` — Serilog.Exceptions destructures caught exceptions into nested properties (inner exception, stack, custom fields) rather than relying on `{Exception}` templating.

### Request logging

`UseDefaultRequestLogging` (called from each Program.cs before `UseHttpsRedirection`) emits one structured log per HTTP request, enriched with `UserId`, `ClientIp`, and `UserAgent`. Health probes (`/health`, `/alive`) log at `Verbose` so they don't dominate the stream; errors log at `Error`.

## Metrics

Instrumentation libraries cover the generic stuff: AspNetCore request duration, HttpClient outbound duration, Runtime (GC, threads, JIT).

First-party counters live in `TrainingProject.Domain/Observability/TrainingMetrics.cs`:

| Metric                              | Tags                                   | Where emitted                                       |
|-------------------------------------|----------------------------------------|-----------------------------------------------------|
| `training.attempts.completed`       | `training.mode`, `training.attempt.passed`                               | `TrainingService.SubmitAttemptAsync` after persist  |
| `training.attempt.duration` (ms)    | `training.id`, `training.mode`, `training.attempt.passed`                | `TrainingService.SubmitAttemptAsync` — StartedAt → CompletedAt |
| `training.question.answered`        | `training.id`, `training.question.id`, `training.answer.correct`         | `TrainingService.SubmitAttemptAsync` per selection — base for per-question difficulty |
| `training.certificates.issued`      | `training.title`                       | `CertificateIssuanceProcessor.ProcessAsync` on Issued result |
| `certificate.render.duration` (ms)  | —                                      | `CertificateIssuanceProcessor.ProcessAsync` around `_renderer.Render` |

The `TrainingProject.Training` Meter is registered in `ConfigureOpenTelemetry` via `.AddMeter("TrainingProject.Training")`. `TrainingMetrics` itself is a singleton in the API DI container; tests build a real `IMeterFactory` via `AddMetrics()` so the recording path is exercised end-to-end.

## User-identity baggage

`UseBaggageFromUser` middleware (after `UseAuthentication`) stamps `user.id` onto `Activity.Current.Baggage`. The propagation chain:

1. HTTP request arrives → auth middleware populates `ctx.User` → `UseBaggageFromUser` adds `user.id` to the ambient Activity's baggage.
2. Trace + baggage flow onto any outbound HttpClient call via W3C headers.
3. Outbox publishes a Service Bus message. The SDK writes baggage into `ApplicationProperties.Diagnostic-Id`-style headers.
4. Consumer `ProcessMessage` creates a child Activity with the inherited baggage.
5. `ActivityBaggageEnricher` surfaces `user.id` as a log property on every log line written during the consumer's work.

`user.id` is the stable `NameIdentifier` claim (JWT `sub` / AspNet Identity GUID) — **never** `Identity.Name`, which is DisplayName on the MVC cookie principal and email on the API JWT principal. Baggage is exported via OTLP and Azure Monitor, so emitting a name/email here would leak PII on every request.

Net effect: filter Application Insights / Grafana logs by `user.id = <guid>` to see the entire chain — HTTP request, outbox dispatch, consumer processing, certificate issuance — in one slice. Join to `AspNetUsers.Id` in SQL if you need the human-readable identity.

## Synthetic probe

Internal `SyntheticProbe` `BackgroundService` runs the registered **readiness** health checks on a fixed interval and emits:

| Metric                          | Tags       | Purpose                                              |
|---------------------------------|------------|------------------------------------------------------|
| `synthetic.probe.result`        | `outcome`  | Counter of probe executions by `Healthy`/`Degraded`/`Unhealthy` |
| `synthetic.probe.duration` (ms) | `outcome`  | Readiness-check wall-clock histogram                 |

Config section `Observability:SyntheticProbe`:

```json
{
  "Observability": {
    "SyntheticProbe": {
      "Enabled": true,
      "IntervalSeconds": 300,
      "IncludeMessaging": false
    }
  }
}
```

**Disabled by default.** Opt in per environment. Default interval is 300s — the messaging readiness check hits the Service Bus admin API (quota ~100 ops/min/namespace across all admin operations), so a 60s cadence multiplied across N instances can starve legitimate admin ops. `IncludeMessaging` is off by default for the same reason; flip it on only in single-instance environments or when you've confirmed the quota budget. Interval is clamped to a 5s floor. First tick fires 10s after host start so cold-start work (migrations, seed) can settle.

Because the probe runs on every instance regardless of external traffic, a silent Blob / cache regression surfaces as a time-series dip before a real user hits a 503 — complementary to external uptime probes, not a replacement.

## Exporters

Both exporters are **gated on config**; with neither set, OTEL buffers in-process and nothing leaves the host.

- **OTLP** — set `OTEL_EXPORTER_OTLP_ENDPOINT` (Aspire-standard) or `Otel:OtlpEndpoint` (legacy key, preserved for pre-Aspire deployments).
- **Azure Monitor** — set `APPLICATIONINSIGHTS_CONNECTION_STRING` or `ApplicationInsights:ConnectionString`.

When **both** are configured, every signal double-exports. That's intentional for Aspire-in-Azure scenarios (Aspire dashboard via OTLP + App Insights for prod) but burns ingestion cost in local dev — check your config before leaving both on.

### Local dev traces (Tempo + Grafana via Aspire)

Running `TrainingProject.AppHost` boots a Tempo trace store and Grafana UI alongside the stack. The AppHost injects `OTEL_EXPORTER_OTLP_ENDPOINT` into api/web/admin so every request span lands in Tempo without any local config.

- **Config files**: `TrainingProject.AppHost/observability/tempo.yaml` (OTLP receivers, 1h retention), `grafana-datasources.yaml` (pre-provisioned Tempo datasource).
- **Grafana**: anonymous Admin, no login form. Open the `grafana` resource from the Aspire dashboard → Explore → `Tempo` → query by TraceID or search by service.
- **Retention**: 1h block retention + local filesystem backend — ephemeral, resets on container restart. This is a debugging aid, not a durable store.
- **Prod unchanged**: Tempo/Grafana only run under AppHost. Direct `dotnet run` on api/web/admin leaves `OTEL_EXPORTER_OTLP_ENDPOINT` unset and exporters stay off, same as before.

## Health endpoints

The API exposes three distinct health surfaces so orchestrators can probe liveness and readiness independently:

| Path                  | Scope                                              | Use case                                             |
|-----------------------|----------------------------------------------------|------------------------------------------------------|
| `/alive`              | `self` tag only                                    | k8s `livenessProbe`, Aspire smoke tests — must not touch DB/SB/Blob |
| `/health/ready`       | `ready` tag: DbContext + messaging + blob + cache  | k8s `readinessProbe` — pulls instance out of load balancer on failure |
| `/health`             | All registered checks                              | Operator dashboard, Azure Monitor pings              |
| `/health/messaging`   | `messaging` tag only                               | Deep-dive on outbox/Service Bus state                |

Readiness checks:

- `ApplicationDbContext` — EF Core `AddDbContextCheck` — one-shot connection + pending-migration probe
- `messaging` — Service Bus admin `TopicExists`; soft-fail (Healthy) when connection string unset; Degraded when poisoned outbox rows > 0
- `blobStorage` — `BlobContainerClient.ExistsAsync` on `certificates` container; soft-fail when `ConnectionStrings:BlobStorage` unset
- `distributedCache` — sentinel `SetStringAsync` round-trip; works uniformly for Redis / SQL Server cache / `NullDistributedCache`

All downstream probes **soft-fail on absent config** — the app runs in degraded modes when optional deps aren't wired (see `NullEmailSender`, `NullTrainingEventPublisher`, `NullOutbox`), and the health check reports Healthy with a note rather than lying about a missing dep.

## Dashboards

Pre-built queries + Grafana panel JSON for the outbox/DLQ/training counters live in [docs/dashboards](dashboards/). Covers both Prometheus-scraped OTLP and Azure Monitor / Application Insights KQL.

## Adding a new signal

- **New counter/histogram:** add it to `TrainingMetrics.cs`. The Meter is already registered with OTEL, so no ServiceDefaults change is needed.
- **New trace source:** add `.AddSource("Your.Source.Name")` inside `WithTracing` in `ConfigureOpenTelemetry`.
- **New log property that should flow through baggage:** call `Activity.Current?.AddBaggage(key, value)` from middleware (or any code with an ambient Activity). The enricher picks it up automatically; no code change in the consumer is needed.
