# Integration Tests

Project: `TrainingProject.Tests.Integration`

Full HTTP stack via `WebApplicationFactory<Program>`. Tests hit real endpoints with real middleware, auth, routing, and validation — only the database is swapped (SQL Server → SQLite in-memory).

## Run

```bash
# All integration tests
dotnet test TrainingProject.Tests.Integration

# Single collection
dotnet test TrainingProject.Tests.Integration --filter "Category=Auth"

# Single test
dotnet test TrainingProject.Tests.Integration --filter "FullyQualifiedName~Login_ValidCredentials"
```

## Infrastructure

### CustomWebApplicationFactory

Replaces production wiring for the test environment:

- **Database**: SQL Server → SQLite in-memory (unique per factory instance, GUID in connection string)
- **Config**: loads `appsettings.Test.json` overrides
- **Seed**: skips `SeedData.InitialiseAsync` (production seeder); runs `TestDatabaseSeeder` instead
- **Rate limiting**: disabled
- **Environment**: `"Testing"`

Implements `IAsyncLifetime`. Database is created and seeded in `InitializeAsync()`.

### IntegrationTestBase

Abstract base all test classes extend. Uses `IClassFixture<CustomWebApplicationFactory>`.

```csharp
protected CustomWebApplicationFactory Factory { get; }
protected HttpClient Client { get; }          // unauthenticated
protected TestSeedContext Seed { get; }
```

Authentication helpers:

```csharp
await CreateAdminClientAsync()   // HttpClient with admin Bearer token
await CreateUserClientAsync()    // HttpClient with user Bearer token
await GetAdminTokenAsync()       // raw JWT string
await GetUserTokenAsync()        // raw JWT string
```

### TestDatabaseSeeder

Seeded credentials used across all integration tests:

| Account | Email | Password |
|---------|-------|----------|
| Admin | `admin@test.local` | `Admin@123Test!` |
| User | `user@test.local` | `User@123Test!` |

Seeded data:

| Entity | Details |
|--------|---------|
| Published training | 3 questions, 4 answers each (1 correct, 3 wrong) |
| Draft training | No `PublishedAt` |
| Pre-completed attempt | User has a 3/3 attempt on the published training |

All IDs and credentials are exposed via `TestSeedContext`.

### AuthHelper

Calls `POST /api/auth/login` to get real tokens. Caches `AuthResponse` per `(email, password)` to avoid repeated roundtrips within the same factory lifetime.

### Test Collections

Three xUnit collection fixtures isolate factory instances per domain:

| Collection | Factory |
|------------|---------|
| `AuthTestsCollection` | Shared across Auth tests |
| `TrainingTestsCollection` | Shared across Training tests |
| `AdminTestsCollection` | Shared across Admin tests |

Each collection gets its own `CustomWebApplicationFactory` and seeded database.

---

## Test Classes

### Auth/RegisterTests (6 methods)

`POST /api/auth/register`

| Test | Expected |
|------|----------|
| `Register_ValidRequest_Returns200WithTokens` | 200, tokens in body |
| `Register_DuplicateEmail_Returns409` | 409 Conflict |
| `Register_DuplicateDisplayName_Returns409` | 409 Conflict |
| `Register_WeakPassword_Returns400` | 400 validation error |
| `Register_MissingEmail_Returns400` | 400 validation error |
| `Register_MissingDisplayName_Returns400` | 400 validation error |

---

### Auth/LoginTests (5 methods)

`POST /api/auth/login`

| Test | Expected |
|------|----------|
| `Login_ValidCredentials_Returns200WithTokens` | 200, `expiresIn = 900` (15 min) |
| `Login_WrongPassword_Returns401` | 401 |
| `Login_NonExistentEmail_Returns401` | 401 |
| `Login_EmptyBody_Returns400` | 400 validation error |
| `Login_AccountLockout_Returns429After5Failures` | 429 after 5 bad attempts |

---

### Auth/RefreshTests & Auth/RevokeTests

`POST /api/auth/refresh` and `POST /api/auth/revoke`

Cover token rotation, replay detection, and explicit revocation.

---

### Trainings/GetTrainingsTests (4 methods)

`GET /api/trainings`

| Test | Expected |
|------|----------|
| `GetTrainings_Authenticated_Returns200WithList` | 200, published trainings only |
| `GetTrainings_DoesNotReturnDraftTraining` | Draft training absent from response |
| `GetTrainings_NoAuth_Returns401` | 401 |
| `GetTrainings_ResponseShape_HasAllRequiredFields` | `Title`, `QuestionCount`, `CreatedAt` present |

---

### Trainings/StartAttemptTests (5 methods)

`POST /api/trainings/{id}/start`

| Test | Expected |
|------|----------|
| `StartAttempt_PublishedTraining_Returns200WithViewModel` | 200, attempt returned |
| `StartAttempt_EachQuestionHasAnswers_IsCorrectNotExposed` | `isCorrect` absent from JSON |
| `StartAttempt_DraftTraining_Returns404` | 404 |
| `StartAttempt_NonExistentTraining_Returns404` | 404 |
| `StartAttempt_NoAuth_Returns401` | 401 |

---

### Trainings/SubmitAttemptTests & Trainings/GetResultTests

`POST /api/trainings/{id}/submit` and `GET /api/trainings/{id}/result`

Cover score calculation, grade labels, and result access authorization.

---

### Admin/AdminTrainingCrudTests (14 methods)

`/api/admin/trainings` — requires `Admin` role.

| Test | Expected |
|------|----------|
| `GetAllTrainings_Admin_Returns200WithDraftsAndPublished` | Admin sees draft + published |
| `GetAllTrainings_RegularUser_Returns403` | 403 Forbidden |
| `GetAllTrainings_NoAuth_Returns401` | 401 |
| `GetTraining_ExistingId_Returns200WithQuestionsAndAnswers` | `isCorrect` exposed to admin |
| `GetTraining_NonExistentId_Returns404` | 404 |
| `CreateTraining_ValidRequest_Returns201WithId` | 201, ID in body |
| `CreateTraining_MissingTitle_Returns400` | 400 validation error |
| `CreateTraining_TitleTooLong_Returns400` | Title max 200 chars |
| `UpdateTraining_SetPublishedAt_IsPublishedTrue` | Training becomes visible to users |
| `UpdateTraining_ClearPublishedAt_IsPublishedFalse` | Training hidden from users |
| `UpdateTraining_NonExistentId_Returns404` | 404 |
| `DeleteTraining_ExistingId_Returns204` | 204 No Content |
| `DeleteTraining_NonExistentId_Returns404` | 404 |

Admin tests call `EvictTrainingCacheAsync()` before assertions that depend on fresh data.

---

### Admin/AdminQuestionCrudTests

`/api/admin/trainings/{id}/questions` — add, update, delete questions within a training.
