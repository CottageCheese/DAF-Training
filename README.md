# DAF-Training

[![Unit Tests](https://github.com/CottageCheese/DAF-Training/actions/workflows/unit-tests.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/unit-tests.yml)
[![Accessibility](https://github.com/CottageCheese/DAF-Training/actions/workflows/playwright-accessibility.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/playwright-accessibility.yml)
[![Postman](https://github.com/CottageCheese/DAF-Training/actions/workflows/postman-tests.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/postman-tests.yml)
[![Format](https://github.com/CottageCheese/DAF-Training/actions/workflows/format.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/format.yml)
[![CodeQL](https://github.com/CottageCheese/DAF-Training/actions/workflows/codeql.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/codeql.yml)
[![Gitleaks](https://github.com/CottageCheese/DAF-Training/actions/workflows/gitleaks.yml/badge.svg)](https://github.com/CottageCheese/DAF-Training/actions/workflows/gitleaks.yml)

ASP.NET Core 10 training/survey platform with JWT-authenticated REST API, two MVC frontends (public + admin), and an Angular SPA client.

## Stack

- **Backend**: ASP.NET Core 10, EF Core (SQL Server), ASP.NET Identity, JWT Bearer
- **Frontends**: Razor MVC (public + admin) and Angular 22 SPA
- **Infra**: SQL Server distributed session cache, optional Redis (`IDistributedCache`), optional Azure Service Bus
- **Tests**: xUnit (unit + integration), Playwright + axe-core (WCAG 2 AA), Postman/Newman (E2E)

## Layout

```
TrainingProject.Contracts/        # DTOs/ViewModels — no dependencies
TrainingProject.Domain/           # Entities, EF Core, domain services
TrainingProject.Api/              # REST API (JWT Bearer, Identity)
TrainingProject.Web.Common/       # Shared web infra (session, cookie auth, ApiClientBase)
TrainingProject.Web/              # Public MVC site
TrainingProject.Web.Admin/        # Admin MVC site
training-angular/                 # Angular SPA
TrainingProject.*.Tests*/         # xUnit test projects
tests/playwright/                 # Playwright + axe a11y E2E
tests/postman/                    # Postman/Newman E2E collection
```

## Quick Start

Prerequisites: .NET 10 SDK, Node 20+, SQL Server (or LocalDB).

```bash
dotnet restore
dotnet build

# Each app in its own terminal
cd TrainingProject.Api        && dotnet run   # https://localhost:7001
cd TrainingProject.Web        && dotnet run   # https://localhost:5001
cd TrainingProject.Web.Admin  && dotnet run   # https://localhost:5003
cd training-angular           && npm install && npm start   # http://localhost:4200
```

Seeded admin: `admin@training.local` / `Admin123!`

### One-shot with Aspire

Alternatively, launch all three .NET apps + SQL Server + Service Bus emulator + Azurite via .NET Aspire. Requires Docker Desktop + `dotnet tool install -g Aspire.Cli --version 17.0.2`:

```bash
aspire run --project TrainingProject.AppHost
```

Dashboard at `http://localhost:15200`. Full guide: [docs/aspire.md](docs/aspire.md).

## Tests

```bash
dotnet test TrainingProject.sln                     # all .NET tests
cd tests/playwright && npm test                     # a11y E2E (requires apps running)
./scripts/run-postman-tests.ps1 -AdminPassword <p> -UserPassword <p>
```

## Database

SQL Server via `ConnectionStrings:DefaultConnection`. Migrations in `TrainingProject.Domain`:

```bash
dotnet ef database update --project TrainingProject.Domain --startup-project TrainingProject.Api
```

Tests run against SQLite in-memory.

## Further Reading

- [CLAUDE.md](CLAUDE.md) — architecture, patterns, feature-add workflow
- [docs/aspire.md](docs/aspire.md) — .NET Aspire local orchestration + App Insights wiring
- [docs/azure-deployment.md](docs/azure-deployment.md) — manually triggered Azure deployment setup
- [docs/redis-caching.md](docs/redis-caching.md) — optional Redis cache
- [docs/service-bus.md](docs/service-bus.md) — optional Azure Service Bus
- [docs/observability.md](docs/observability.md) — traces/logs/metrics pipeline, user-id baggage, exporters
- [docs/dlq-runbook.md](docs/dlq-runbook.md) — poisoned outbox + Service Bus DLQ operator runbook
- [docs/dashboards/](docs/dashboards/) — Grafana + App Insights dashboard pack for the counters above
- [docs/tests/overview.md](docs/tests/overview.md) — test suite guide
