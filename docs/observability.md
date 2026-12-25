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

| Metric                              | Tags                   | Where incremented                                   |
|-------------------------------------|------------------------|-----------------------------------------------------|
| `training.attempts.completed`       | `mode`, `passed`       | `TrainingService.SubmitAttemptAsync` after persist  |
| `training.certificates.issued`      | `training.title`       | `CertificateIssuanceProcessor.ProcessAsync` on Issued result |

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

## Exporters

Both exporters are **gated on config**; with neither set, OTEL buffers in-process and nothing leaves the host.

- **OTLP** — set `OTEL_EXPORTER_OTLP_ENDPOINT` (Aspire-standard) or `Otel:OtlpEndpoint` (legacy key, preserved for pre-Aspire deployments).
- **Azure Monitor** — set `APPLICATIONINSIGHTS_CONNECTION_STRING` or `ApplicationInsights:ConnectionString`.

When **both** are configured, every signal double-exports. That's intentional for Aspire-in-Azure scenarios (Aspire dashboard via OTLP + App Insights for prod) but burns ingestion cost in local dev — check your config before leaving both on.

## Dashboards

Pre-built queries + Grafana panel JSON for the outbox/DLQ/training counters live in [docs/dashboards](dashboards/). Covers both Prometheus-scraped OTLP and Azure Monitor / Application Insights KQL.

## Adding a new signal

- **New counter/histogram:** add it to `TrainingMetrics.cs`. The Meter is already registered with OTEL, so no ServiceDefaults change is needed.
- **New trace source:** add `.AddSource("Your.Source.Name")` inside `WithTracing` in `ConfigureOpenTelemetry`.
- **New log property that should flow through baggage:** call `Activity.Current?.AddBaggage(key, value)` from middleware (or any code with an ambient Activity). The enricher picks it up automatically; no code change in the consumer is needed.
