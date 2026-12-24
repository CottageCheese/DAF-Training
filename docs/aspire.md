# .NET Aspire orchestration

Aspire AppHost provisions SQL Server, Azure Service Bus emulator, and Azurite blob storage as containers, launches `TrainingProject.Api`, `TrainingProject.Web`, and `TrainingProject.Web.Admin`, and wires service discovery + OpenTelemetry between them. Angular is **not** orchestrated by Aspire — run it separately with `npm start` from `training-angular/` if you need the SPA.

## Prerequisites

- .NET 10 SDK
- Docker Desktop (running)
- Aspire CLI as a global tool:
  ```
  dotnet tool install -g Aspire.Cli --version 17.0.2
  ```
  Verify with `aspire --version`.

## Run

From the repo root, in a **real terminal** (Windows Terminal, PowerShell, cmd — not a non-interactive CI shell; the CLI needs a TTY for the dashboard handshake):

```
docker stop sqledge         # only if your existing sqledge container holds :1433
set ASPIRE_ALLOW_UNSECURED_TRANSPORT=true    # PowerShell: $env:ASPIRE_ALLOW_UNSECURED_TRANSPORT="true"
aspire run --project TrainingProject.AppHost
```

The Aspire dashboard opens automatically at `http://localhost:15200`. First run pulls ~3 GB of container images (SQL Server, Service Bus emulator, Azurite); subsequent runs reuse them. Stop with `Ctrl+C` — Aspire tears down the project processes; the SQL container is `ContainerLifetime.Persistent` so it survives between runs (data stays).

## What it wires

| Resource               | Injected as connection string | Consumer           |
|------------------------|-------------------------------|--------------------|
| `sql` → `TrainingDb`   | `ConnectionStrings__DefaultConnection` | Api                |
| `ServiceBus` (emulator)| `ConnectionStrings__ServiceBus`        | Api                |
| `storage` → `BlobStorage` (Azurite) | `ConnectionStrings__BlobStorage` | Api  |
| `api` project          | `services__api__*` (service discovery) | Web, Web.Admin     |

Redis is intentionally **not** wired — `Cache:Mode` defaults to `None`. Add a Redis container in `AppHost.cs` + flip `Cache:Mode=Redis` if you need distributed cache in local Aspire dev.

## Application Insights

Aspire pipes OTEL (traces, metrics, logs) to the dashboard by default. To **also** export to Azure Application Insights, set the connection string on each app before launching Aspire:

```
set APPLICATIONINSIGHTS_CONNECTION_STRING=InstrumentationKey=...;IngestionEndpoint=...
```

Or in `appsettings.Development.json`:

```json
{
  "ApplicationInsights": { "ConnectionString": "InstrumentationKey=...;IngestionEndpoint=..." }
}
```

Empty string = no-op; dashboard OTEL still works. Gating lives in `TrainingProject.ServiceDefaults/Extensions.cs` (`UseAzureMonitor`).

**Double-export caveat:** if both `OTEL_EXPORTER_OTLP_ENDPOINT` (or legacy `Otel:OtlpEndpoint`) **and** `APPLICATIONINSIGHTS_CONNECTION_STRING` are set, every trace/metric/log is exported to both backends. Intended for Aspire-in-Azure production; be deliberate about enabling both locally — Azure Monitor defaults to 100% sampling and will bill for every signal.

**Legacy config keys preserved**: ServiceDefaults still honours `Otel:OtlpEndpoint` and `Otel:ServiceName` from the pre-Aspire Api wiring, falling back to standard `OTEL_EXPORTER_OTLP_ENDPOINT` and `Environment.ApplicationName` respectively.

## Running without Aspire

Nothing changed about the per-project `dotnet run` flow — `TrainingProject.Api`, `TrainingProject.Web`, `TrainingProject.Web.Admin` still start standalone with `dotnet run`, read their own `appsettings.json` connection strings, and ignore Aspire. Use Aspire when you want the dashboard + container provisioning; use `dotnet run` when you want the lean path.

## Commit workflow after an Aspire change

1. `dotnet build TrainingProject.sln` — must pass (ignore the 4 Aspire-17.0.2 transitive-CVE NU1903 warnings; they're in Microsoft's package graph).
2. `dotnet test TrainingProject.sln --filter "Category!=Aspire"` — unit + integration tests must pass. Tests do **not** use Aspire; `CustomWebApplicationFactory` still hosts the API via SQLite in-memory.
3. `aspire run --project TrainingProject.AppHost` locally — verify dashboard loads, each resource turns green, hit a Web page that round-trips to the Api.
4. (Optional, needs Docker) `dotnet test TrainingProject.AppHost.Tests --filter "Category=Aspire"` — boots the AppHost end-to-end and smoke-tests api/web/admin + ServiceBus. CI runs this as a separate `Aspire AppHost Tests` workflow gated on `TrainingProject.AppHost/**` + `TrainingProject.ServiceDefaults/**` paths.
5. Commit AppHost + ServiceDefaults changes separately from app code changes when possible — makes reverts cleaner if Aspire drift bites CI later.

## Health & liveness endpoints

- **Api** keeps its existing `/health` + `/health/messaging` writers (anonymous, custom JSON response via `HealthCheckResponseWriter`) in all environments, and now also exposes `/alive` — a shallow liveness probe that only runs the `self` check registered by `AddDefaultHealthChecks` (tag `live`). `/alive` is deliberately independent of the DB + Service Bus admin probes so orchestrators (k8s, ACA, Aspire test harness) can distinguish "process alive" from "dependencies healthy". Api does **not** call `MapDefaultEndpoints()` — these three endpoints are mapped explicitly so prod behaviour matches dev. All three are intentionally public so health is observable without a token; the response writer omits implementation details. If you need auth-gated variants, add `.RequireAuthorization()` per endpoint.
- **Web** and **Web.Admin** expose `/health` + `/alive` via `MapDefaultEndpoints()`, but **only in the Development environment**. In production neither Web nor Admin has a liveness endpoint — this is deliberate (public health endpoints leak information). If you need prod liveness on Web/Admin, map authenticated endpoints manually.

## HTTP resilience

ServiceDefaults wires service discovery onto every `HttpClient` globally but **does not** register `AddStandardResilienceHandler` globally. The Web/Web.Admin `ApiClientBase` relies on seeing the exact non-retried 401 from the Api to drive token refresh; wrapping it in a retry handler would mask that signal. Opt resilience in per-client where it makes sense (e.g. outbound calls to flaky third-party APIs).

## Known quirks

- **Aspire 17 CLI needs a TTY.** `aspire run` from a non-interactive shell (CI agent, redirected background process) can hang at *Starting dashboard...* because the DCP → dashboard-EXE handoff awaits an interactive handshake. Run from an actual terminal.
- **`Aspire.AppHost.Sdk` is marked obsolete (ASPIRE012)** in 17.0.2 but required for DCP path resolution. Keep the `<Sdk Name="Aspire.AppHost.Sdk" Version="17.0.2" />` import until Microsoft publishes a working SDK-less migration path.
- **Transitive CVEs** in Aspire 17.0.2's own graph (`YamlDotNet` 18.1.0, `Microsoft.Bcl.Cryptography` 10.0.15) fire NU1903 on every build. Fix lands when Microsoft publishes 17.0.3+.
- **Port 1433 conflict** — if you already run `sqledge` or another SQL container on 1433, Aspire's SQL container gets a random host port, but tooling expecting `localhost:1433` will hit the old container. Stop the stray container.
- **Windows dynamic TCP range collides with Hyper-V/WSL/Docker reservations.** First-run symptom: `aspire run` hangs on *Starting dashboard...* for ~6 min, then crashes with `System.IO.InvalidDataException: Service ServiceBus-emulatorhealth should have valid address at this point` (or `storage-blob`, `storage-table`, etc.). Windows' default ephemeral range `49152–65535` overlaps Docker Desktop / Hyper-V TCP reservations (visible via `netsh int ipv4 show excludedportrange protocol=tcp`), so DCP's random port picks keep hitting reserved ports. Permanent fix — in an **elevated** cmd/PowerShell, move the dynamic range below the reservations:
  ```
  netsh int ipv4 set dynamic tcp start=10000 num=20000
  netsh int ipv4 set dynamic udp start=10000 num=20000
  ```
  Verify with `netsh int ipv4 show dynamicport tcp` (should read `Start Port: 10000 / Number of Ports: 20000`). Survives reboot. Running `net stop winnat && net start winnat` only clears current reservations; Docker re-grabs ports on next start.
