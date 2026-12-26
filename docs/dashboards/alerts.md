# Alert rules

Templates for the two signal sinks the stack is wired for: **Application Insights** (KQL) and **Prometheus** (scraped OTLP). Both reference the metrics + log signals documented in [`docs/observability.md`](../observability.md).

In-app push alerts fire through `IAlertNotifier` — set `Alerts:TeamsWebhookUrl` to post Adaptive Cards to a Microsoft Teams Incoming Webhook. Without it, `NullAlertNotifier` logs the alert at `Warning` so the signal is still visible in log sinks.

## Critical events (app-side push)

| Trigger | Where | Payload |
|---------|-------|---------|
| Outbox row poisoned (EventId 9001) | `OutboxDispatchJob.DispatchPendingAsync` on transition into `Attempts == MaxAttempts` | Row id, event type, attempt count, last error |

Keep this list short — every row here is something an operator is expected to act on immediately. Metrics-driven alerts below cover the slower-burn signals.

## Application Insights (KQL)

Use these as the condition body of a scheduled query alert rule in Azure Monitor. Default evaluation window 15m, fire at count > 0 unless noted.

```kql
// Alert: Outbox row poisoned (critical, EventId 9001)
traces
| where severityLevel == 4 // Critical
| where customDimensions.EventId == 9001
| project timestamp, message, customDimensions
```

```kql
// Alert: DLQ depth > 0 for either subscription
customMetrics
| where name == "dlq.messages.replay_failed"
| summarize failed = sum(value) by bin(timestamp, 5m)
| where failed > 0
```

```kql
// Alert: Certificate render p95 > 2s (QuestPDF regression)
customMetrics
| where name == "certificate.render.duration"
| summarize p95 = percentile(value, 95) by bin(timestamp, 10m)
| where p95 > 2000
```

```kql
// Alert: Attempt pass rate < 20% on any single training over 24h
// (content issue, not a system fault — route to content owners, not oncall)
customMetrics
| where name == "training.attempts.completed"
| extend passed = tostring(customDimensions.passed),
         trainingMode = tostring(customDimensions.mode)
| where trainingMode == "Training"
| summarize total = sum(value),
            passes = sumif(value, passed == "True")
    by bin(timestamp, 24h)
| extend passRate = iff(total > 0, passes * 100.0 / total, 100.0)
| where total >= 10 and passRate < 20
```

## Prometheus (OTLP scrape)

Drop into `prometheus-rules.yml` under `groups[].rules`. Assumes the standard OTLP collector that preserves OTEL metric names 1:1.

```yaml
groups:
  - name: training-outbox
    interval: 30s
    rules:
      - alert: OutboxRowPoisoned
        expr: increase(outbox_rows_poisoned_total[5m]) > 0
        for: 0m
        labels:
          severity: critical
        annotations:
          summary: "Outbox row poisoned — manual intervention required"
          runbook: "docs/dlq-runbook.md"

      - alert: DlqReplayFailing
        expr: increase(dlq_messages_replay_failed_total[15m]) > 0
        for: 5m
        labels:
          severity: warning
        annotations:
          summary: "DLQ admin replay is failing — message stays dead-lettered"

  - name: training-certificates
    interval: 1m
    rules:
      - alert: CertificateRenderP95Slow
        expr: histogram_quantile(0.95, sum(rate(certificate_render_duration_bucket[10m])) by (le)) > 2
        for: 10m
        labels:
          severity: warning
        annotations:
          summary: "QuestPDF render p95 > 2s (unit: seconds — metric exported in ms, rate quantile is unit-normalised)"

  - name: training-content
    interval: 5m
    rules:
      - alert: TrainingPassRateLow
        expr: |
          (
            sum by (training_id) (rate(training_attempt_duration_count{mode="Training",passed="true"}[24h]))
            /
            sum by (training_id) (rate(training_attempt_duration_count{mode="Training"}[24h]))
          ) < 0.2
        for: 1h
        labels:
          severity: info
          route: content-owners
        annotations:
          summary: "Training {{ $labels.training_id }} pass rate < 20% over 24h — content review"
```

## Routing

- **critical** → page oncall (PagerDuty/Opsgenie via Alertmanager, or Teams channel + phone escalation)
- **warning** → Teams channel, no page
- **info / content-owners** → separate low-urgency channel; do not wake anyone

The app-side `IAlertNotifier` handles **critical** push only — the rest flows through the metrics/logs sink's own routing so operators get one inbox, not three.
