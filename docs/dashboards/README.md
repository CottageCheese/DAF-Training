# Dashboard pack

Pre-built queries + a Grafana panel bundle for the outbox + DLQ counters emitted by `TrainingProject.Api.Messaging` and the first-party `TrainingProject.Training` meter.

## Files

| File                              | Purpose                                                              |
|-----------------------------------|----------------------------------------------------------------------|
| `grafana-messaging.json`          | Grafana dashboard JSON — import via Dashboards → New → Import.       |
| `appinsights-queries.kql`         | KQL queries for Azure Monitor / Application Insights workbooks.      |
| `alerts.md`                       | KQL + Prometheus alert rule templates, routing conventions, app-side `IAlertNotifier` wiring. |

## Grafana import

1. Datasource: a Prometheus-compatible source scraping the OTLP collector (or the Azure Monitor datasource, if routing OTLP → AzMon).
2. **Dashboards → Import → Upload JSON** → pick `grafana-messaging.json`.
3. Set the datasource variable on first load.

Panels:

- **Outbox throughput** — `rate(outbox_rows_dispatched[5m])` by `event_type`
- **Non-transient failure rate** — `rate(outbox_rows_failed{transient="False"}[5m])` by `event_type`
- **Poisoned transitions** — `increase(outbox_rows_poisoned[1h])` — threshold alert at 1
- **Admin actions** — `rate(outbox_rows_retried[5m])` + `rate(outbox_rows_discarded[5m])`
- **DLQ replay** — `rate(dlq_messages_replayed[5m])` by `subscription`, `mode`
- **DLQ replay failures** — `rate(dlq_messages_replay_failed[5m])` by `subscription`
- **Training attempt mix** — `sum by (passed) (rate(training_attempts_completed[5m]))`
- **Certificates issued** — `rate(training_certificates_issued[5m])` by `training_title`

## App Insights

Both the Serilog pipeline and the OTEL meter export to Azure Monitor when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set (see `docs/observability.md`). Counters land in `customMetrics`; `LogCritical` + EventId lands in `traces` with `customDimensions.EventId`.

Key alert to wire (Azure Monitor → Alerts → New alert rule):

```kusto
traces
| where customDimensions.EventId == "9001"
| where customDimensions.EventName == "OutboxRowPoisoned"
```

Signal: static threshold `count > 0` over 5 min, severity 1. Pages on each new poisoned-row transition.

See `appinsights-queries.kql` for throughput, lag, and replay-activity queries.
