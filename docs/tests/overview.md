# Test Overview

Four test suites at different layers of the stack.

| Suite | Project | Scope | Speed |
|-------|---------|-------|-------|
| Unit | `TrainingProject.Domain.Tests`, `TrainingProject.Api.Tests` | Services in isolation, SQLite in-memory | Fast |
| Integration | `TrainingProject.Tests.Integration` | Full HTTP stack via WebApplicationFactory | Medium |
| Postman/Newman | `tests/postman/` | E2E against a running API | Slow |
| Playwright + axe | `tests/playwright/` | WCAG 2 AA scans across MVC + Angular | Slow |

## Quick Run

```bash
# All unit + integration tests
dotnet test TrainingProject.sln

# Domain unit tests only
dotnet test TrainingProject.Domain.Tests

# API unit tests only
dotnet test TrainingProject.Api.Tests

# Integration tests only
dotnet test TrainingProject.Tests.Integration

# Postman/Newman E2E (API must be running)
./scripts/run-postman-tests.ps1 -AdminPassword "Admin123!" -UserPassword "User123!"
```

## What Each Suite Covers

**Unit tests** verify business logic in isolation — scoring, grading, token generation/rotation. No HTTP involved.

**Integration tests** verify the HTTP surface — status codes, response shapes, auth enforcement, admin authorization, training visibility rules.

**Postman tests** verify the full E2E flow — register, login, create training, publish, take training, submit, get result — against a live running server.

## Further Reading

- [Unit Tests](unit-tests.md) — Domain + API test structure, base classes, seeder
- [Integration Tests](integration-tests.md) — WebApplicationFactory setup, test collections, seeded data
- [Postman Tests](postman-tests.md) — Newman CLI, environment variables, CI setup
- [Playwright a11y](../../tests/playwright/README.md) — axe-core scans, auth setup, project matrix
