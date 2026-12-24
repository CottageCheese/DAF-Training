# DAF-Training

ASP.NET Core (net10.0) training application with JWT authentication and admin management.

## Solution Structure

```
TrainingProject.sln
├── TrainingProject.Contracts/        # Pure DTOs/ViewModels — no dependencies
├── TrainingProject.Domain/           # Entities, EF Core, domain services
├── TrainingProject.Api/              # REST API (JWT Bearer, ASP.NET Identity)
├── TrainingProject.Web.Common/       # Shared web infrastructure (session, cookie auth, ApiClientBase)
├── TrainingProject.Web/              # Public MVC site (training-taking, registration, history)
├── TrainingProject.Web.Admin/        # Admin MVC site (training/question CRUD, admin-only)
├── training-angular/                 # Angular SPA client (separate frontend)
├── TrainingProject.Domain.Tests/     # xUnit unit tests for domain services (SQLite in-memory)
├── TrainingProject.Api.Tests/        # xUnit unit tests for API controllers/services (SQLite in-memory)
├── TrainingProject.Tests.Integration/  # xUnit integration tests (HTTP surface)
├── TrainingProject.AppHost.Tests/     # Aspire.Hosting.Testing smoke tests (Category=Aspire, Docker required)
└── tests/playwright/             # Playwright + axe-core a11y E2E tests (WCAG 2 AA)
```

## Project Reference Graph

```
TrainingProject.Contracts       (no deps)
       ↑          ↑
TrainingProject.Domain    TrainingProject.Web.Common (+ JWT, SqlServer cache)
       ↑  ↑                  ↑              ↑
TrainingProject.Api  TrainingProject.Domain.Tests  TrainingProject.Web  TrainingProject.Web.Admin
       ↑
TrainingProject.Tests.Integration
```

## Build & Run

```bash
dotnet restore
dotnet build
dotnet format TrainingProject.sln   # lint/format

# Run API (https://localhost:7001)
cd TrainingProject.Api && dotnet run

# Run Public Web (https://localhost:5001) — separate terminal
cd TrainingProject.Web && dotnet run

# Run Admin Web (https://localhost:5003) — separate terminal
cd TrainingProject.Web.Admin && dotnet run

# Run Angular SPA (http://localhost:4200) — separate terminal
cd training-angular && npm start

# Run integration tests
cd TrainingProject.Tests.Integration && dotnet test
```

## Key Architectural Patterns

> **AVOID the Repository pattern.** Do not introduce `IRepository<T>` or any repository abstraction. Services use `ApplicationDbContext` (EF Core) directly.

- **Services**: `ITrainingService`, `IAdminTrainingService` in `TrainingProject.Domain.Services`; `ITokenService` stays in `TrainingProject.Api.Services` (JWT infrastructure, not domain logic)
- **Contracts**: all shared DTOs/ViewModels live in `TrainingProject.Contracts` (flat namespace, no sub-namespaces)
- **Web has no DB access**: all data flows through `IPublicApiClient` / `IAdminApiClient` (HttpClient wrappers) → API
- **Shared web infra**: `TrainingProject.Web.Common` holds `ApiClientBase`, `AccountControllerBase`, `ITokenStorageService`, `WebCommonServiceExtensions` — consumed by both Web projects
- **Auth flow**: API issues JWT (with role claims) → Web stores in cookie → `AccountControllerBase.SignInFromTokensAsync` extracts roles → `ClaimTypes.Role` on cookie principal
- **Cookie isolation**: Public site uses `.TrainingProject.Session`/`.TrainingProject.Auth`; Admin uses `.TrainingProject.Admin.Session`/`.TrainingProject.Admin.Auth`
- **Seeded admin**: `admin@training.local` / `Admin123!` with `Admin` role (via `SeedData.InitialiseAsync`)

## Messaging (Azure Service Bus)

Topic `training-events` fans out to two subscriptions:
- `training-result-notification` → `TrainingCompletionConsumer` (audit log)
- `training-certificate` → `CertificateIssuanceConsumer` (PDF + blob + email on pass)

Both are gated by `ConnectionStrings:ServiceBus`; empty → all messaging disabled, `NullTrainingEventPublisher` registered. Idempotency: `IssuedCertificates.AttemptId` unique index. See `docs/service-bus.md` and `docs/showcase-certificates.md`.

Certificate pipeline deps also soft-fail: empty `Smtp:Host` → `NullEmailSender` (logs instead), empty `ConnectionStrings:BlobStorage` → Azurite (`UseDevelopmentStorage=true`).

QuestPDF renderer uses **Lato** (shipped with QuestPDF); do not reintroduce `Helvetica` — since QuestPDF 2026.9, missing font families throw instead of falling back to system fonts.

## Training Visibility

Trainings have `PublishedAt` (nullable `DateTime`), **not** an `IsActive` boolean:
- Regular users only see trainings where `PublishedAt <= now`
- Admins see all trainings

## Adding a New Feature

New features require all layers:
1. **Contracts**: add ViewModel/request types to `TrainingProject.Contracts` (flat namespace `TrainingProject.Contracts`)
2. **Domain**: add service interface + implementation to `TrainingProject.Domain.Services`
3. **API**: add controller + register service in `Program.cs` (`[Authorize(Roles="Admin")]` for admin endpoints)
4. **Web (public)**: add `IPublicApiClient` method + `SendWithAuthAsync` call + controller + views in `TrainingProject.Web`
5. **Web (admin)**: add `IAdminApiClient` method + controller + views in `TrainingProject.Web.Admin`

## Admin API

Admin endpoints live at `/api/admin/trainings` and require `Admin` role JWT.

## Database

- **Production**: SQL Server (`ConnectionStrings:DefaultConnection` in `appsettings.json`)
- **Tests**: SQLite in-memory (`CustomWebApplicationFactory`)
- **Migrations**: EF Core code-first — single `InitialCreate` migration
- **Session storage**: SQL Server distributed cache (`SessionCache` table, auto-created)

Migrations live in `TrainingProject.Domain`. Run via:
```bash
dotnet ef migrations add <Name> --project TrainingProject.Domain --startup-project TrainingProject.Api
dotnet ef database update --project TrainingProject.Domain --startup-project TrainingProject.Api
```

## Pre-push hook (opt-in)

`.githooks/pre-push` runs the Angular CI build + unit tests locally so
CI-only regressions (e.g. `--configuration ci` env wiring) surface
before push. It also runs the Playwright a11y suite **if** the four
dev servers (API 7000, Web 5001, Admin 5003, Angular 4200) are already
up locally; if any server is down the a11y step is skipped with a
warning (CI still runs it). Enable once per clone:

```bash
git config core.hooksPath .githooks
```

## Ports

| Project | HTTPS | HTTP |
|---------|-------|------|
| TrainingProject.Api | 7001 | 7000 |
| TrainingProject.Web (Public) | 5001 | 5000 |
| TrainingProject.Web.Admin | 5003 | 5002 |
| training-angular | — | 4200 |

## Tests

Five test suites:

**Domain unit tests** (`TrainingProject.Domain.Tests`) — SQLite in-memory, no HTTP:
- `DomainTestBase`: wires services + `MemoryCache` directly; `IDisposable`
- `DomainTestSeeder`: seeds entities via `ApplicationDbContext` directly (no `UserManager`)

**API unit tests** (`TrainingProject.Api.Tests`) — SQLite in-memory, controller/service-level:
- `ApiTestBase` wires `ApplicationDbContext` with SQLite directly.

**Integration tests** (`TrainingProject.Tests.Integration`) — full HTTP stack via `WebApplicationFactory`:
- `CustomWebApplicationFactory`, `IntegrationTestBase`, `AuthHelper`, `TestDatabaseSeeder`

**Aspire smoke tests** (`TrainingProject.AppHost.Tests`) — `Aspire.Hosting.Testing` boots the AppHost, pulls SQL/Service Bus/Azurite containers, hits `/health` on api/web/admin. Trait `Category=Aspire`, excluded from the main unit workflow via `--filter "Category!=Aspire"`; dedicated `aspire.yml` workflow runs them on AppHost/ServiceDefaults path changes. Docker required.

**Playwright a11y tests** (`tests/playwright`) — WCAG 2 AA scans across MVC + Angular. Requires all four apps running locally. See `tests/playwright/README.md`.

```bash
# All .NET tests EXCEPT Aspire smoke (default local run)
dotnet test TrainingProject.sln --filter "Category!=Aspire"

# Aspire smoke tests (needs Docker, slow — pulls ~3GB first time)
dotnet test TrainingProject.AppHost.Tests --filter "Category=Aspire"

# Single project
dotnet test TrainingProject.Domain.Tests
dotnet test TrainingProject.Api.Tests
dotnet test TrainingProject.Tests.Integration

# Single test by name filter
dotnet test --filter "FullyQualifiedName~MyTestName"
dotnet test --filter "DisplayName~partial name"

# Postman/Newman tests
./scripts/run-postman-tests.ps1 -AdminPassword "xxx" -UserPassword "xxx"

# Playwright (from tests/playwright, requires apps running)
npm test              # all suites
npm run test:mvc      # MVC only
npm run test:angular  # Angular only
```
