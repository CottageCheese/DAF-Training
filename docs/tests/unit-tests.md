# Unit Tests

Two projects cover unit-level testing. No HTTP, no running servers — just services wired to an in-memory SQLite database.

## Projects

| Project | Tests Service(s) |
|---------|-----------------|
| `TrainingProject.Domain.Tests` | `TrainingService`, `AdminTrainingService` |
| `TrainingProject.Api.Tests` | `TokenService` (JWT) |

## Run

```bash
# Both projects
dotnet test TrainingProject.Domain.Tests
dotnet test TrainingProject.Api.Tests

# Single test by name
dotnet test TrainingProject.Domain.Tests --filter "FullyQualifiedName~SubmitAttemptAsync_AllCorrect"
```

## Infrastructure

### DomainTestBase (`TrainingProject.Domain.Tests/Infrastructure/`)

Abstract base class all domain tests extend.

```csharp
public abstract class DomainTestBase : IDisposable
{
    protected ApplicationDbContext Db { get; }
    protected IDistributedCache Cache { get; }  // MemoryDistributedCache
}
```

Each test class gets a fresh in-memory SQLite connection. Disposed after every test.

### DomainTestSeeder

Seeds a minimal fixture for domain tests:

| Seed | Value |
|------|-------|
| User | `testuser@test.local` |
| Published training | 2 questions, each with 1 correct + 1 wrong answer |
| Draft training | No `PublishedAt` |

Returns a `SeedContext` record exposing `User`, `PublishedTraining`, `DraftTraining`, `QuestionIds[]`, `CorrectAnswerIds[]`, `WrongAnswerIds[]`.

### ApiTestBase (`TrainingProject.Api.Tests/Infrastructure/`)

Extends domain test infrastructure. Adds:

```csharp
protected UserManager<ApplicationUser> UserManager { get; }
protected TokenService TokenService { get; }
```

Static JWT settings used in tests:

```
Issuer:   test-issuer
Audience: test-audience
Secret:   super-secret-key-for-testing-only-32chars!!
Access:   15 min expiry
Refresh:  7 day expiry
```

Helper: `CreateUserAsync(email, role)` — creates a user and assigns the given role.

---

## Test Classes

### TrainingServiceTests (8 methods)

Tests `TrainingService` — what regular users interact with.

| Test | Verifies |
|------|----------|
| `GetActiveTrainingsAsync_ReturnsPublished_ExcludesDraft` | Only trainings with `PublishedAt <= now` returned |
| `GetActiveTrainingsAsync_ExcludesFuturePublishedAt` | Future `PublishedAt` excluded |
| `StartAttemptAsync_Published_ReturnsViewModel` | Attempt initialised for published training |
| `StartAttemptAsync_Draft_ReturnsNull` | Draft training returns null |
| `SubmitAttemptAsync_AllCorrect_ScoreEqualsTotal` | Perfect score calculated correctly |
| `SubmitAttemptAsync_AllWrong_ScoreIsZero` | Zero score on all wrong answers |
| `GetResultAsync_CompletedAttempt_ReturnsResult` | Result retrieved after completion |
| `GetResultAsync_WrongUser_ReturnsNull` | Users cannot view other users' results |

Plus 5 inline theory tests on `TrainingResultViewModel.Grade`:

| Score | Label |
|-------|-------|
| 90–100% | Excellent |
| 70–89% | Good |
| 50–69% | Pass |
| < 50% | Needs Improvement |

---

### AdminTrainingServiceTests (11 methods)

Tests `AdminTrainingService` — admin CRUD over trainings and questions.

| Test | Verifies |
|------|----------|
| `GetAllTrainingsAsync_ReturnsBothPublishedAndDraft` | Admin sees all trainings regardless of `PublishedAt` |
| `GetAllTrainingsAsync_OrderedByCreatedAtDescending` | Newest first |
| `CreateTrainingAsync_PersistsWithCorrectMetadata` | Creates with correct fields |
| `UpdateTrainingAsync_UpdatesFields` | Title, description, `PublishedAt` all update |
| `UpdateTrainingAsync_NonExistent_ReturnsNull` | Returns null for missing training |
| `DeleteTrainingAsync_RemovesTraining` | Training removed from DB |
| `DeleteTrainingAsync_NonExistent_ReturnsFalse` | Returns false for missing training |
| `AddQuestionAsync_PersistsQuestionAndAnswers` | Creates question with answers |
| `UpdateQuestionAsync_ReplacesAllAnswers` | Update replaces entire answer set |
| `DeleteQuestionAsync_NonExistent_ReturnsFalse` | Returns false for missing question |

---

### TrainingModeBehaviorTests (19 methods)

Tests mode-specific rules (Training / Survey / Competitive) across `AdminTrainingService` and `TrainingService`.

**Mode validation / transitions**

| Test | Verifies |
|------|----------|
| `CreateTrainingAsync_TrainingWithoutPassingScore_Throws` | Training mode requires `PassingScorePercent` |
| `CreateTrainingAsync_ForcesTrainingModeRegardlessOfRequest_Survey` | Survey requests coerced server-side |
| `CreateTrainingAsync_ForcesTrainingModeRegardlessOfRequest_Competitive` | Competitive requests coerced server-side |
| `UpdateTrainingAsync_ChangingModeAfterAttempts_Throws` | Mode locked once attempts exist |
| `UpdateTrainingAsync_SameModeAfterAttempts_Succeeds` | Same-mode updates still allowed |

**Survey results aggregation**

| Test | Verifies |
|------|----------|
| `GetSurveyResultsAsync_NonSurveyMode_ReturnsNull` | Only valid for Survey mode |
| `GetSurveyResultsAsync_AggregatesAnswerCountsAndPercentages` | Per-answer counts + percentages |
| `GetSurveyResultsAsync_IgnoresIncompleteAttempts` | Only completed attempts counted |

**Training results**

| Test | Verifies |
|------|----------|
| `GetTrainingResultsAsync_NonTrainingMode_ReturnsNull` | Only valid for Training mode |
| `GetTrainingResultsAsync_DerivesPassFailFromThreshold` | Pass/fail derived from `PassingScorePercent` |
| `GetTrainingResultsAsync_UsesBestAttemptPerUser` | Best score per user when multiple attempts |

**Active trainings — per-user flags**

| Test | Verifies |
|------|----------|
| `GetActiveTrainingsForUserAsync_NoAttempts_FlagsAllFalse` | Default flags when user has no attempts |
| `GetActiveTrainingsForUserAsync_CompetitiveAttempt_SetsCompletedFlag` | Competitive attempt flips completed flag |
| `GetActiveTrainingsForUserAsync_TrainingFailure_PassedIsFalse` | Failing training attempt leaves passed=false |
| `GetActiveTrainingsForUserAsync_DoesNotMutateCachedList` | Per-user flags computed off a copy — cache untouched |

**Attempt start rules**

| Test | Verifies |
|------|----------|
| `StartAttemptAsync_Competitive_SecondAttempt_Throws` | One attempt per user in Competitive |
| `StartAttemptAsync_Survey_SecondAttempt_Throws` | One attempt per user in Survey |
| `StartAttemptAsync_Training_RetakeAllowedUntilPass` | Training retakes allowed while failing |
| `StartAttemptAsync_Training_AfterPass_Throws` | No retakes once user has passed |

---

### TokenServiceTests (16 methods)

Tests `TokenService` — JWT access tokens and refresh token lifecycle.

**GenerateAccessTokenAsync**

| Test | Verifies |
|------|----------|
| `GenerateAccessTokenAsync_ContainsExpectedClaims` | JWT contains `sub`, `email` claims |
| `GenerateAccessTokenAsync_TokenIsValid` | Token is well-formed |

**CreateRefreshTokenAsync**

| Test | Verifies |
|------|----------|
| `CreateRefreshTokenAsync_PersistsHashedToken_RawNotStored` | Raw token never stored, only hash |
| `CreateRefreshTokenAsync_ExpirySetCorrectly` | 7-day expiry window |

**RotateRefreshTokenAsync**

| Test | Verifies |
|------|----------|
| `RotateRefreshTokenAsync_ValidToken_ReturnsNewTokenPair` | Fresh token pair on valid rotation |
| `RotateRefreshTokenAsync_ValidToken_MarksOldTokenAsUsed` | Old token flagged as used |
| `RotateRefreshTokenAsync_UsedToken_RevokesAllAndReturnsNull` | Reuse detection — all tokens revoked |
| `RotateRefreshTokenAsync_ExpiredToken_ReturnsNull` | Expired tokens rejected |
| `RotateRefreshTokenAsync_UnknownToken_ReturnsNull` | Unknown token rejected |

**RevokeRefreshTokenAsync**

| Test | Verifies |
|------|----------|
| `RevokeRefreshTokenAsync_ActiveToken_SetsRevokedAt` | Sets `RevokedAt` timestamp |
| `RevokeRefreshTokenAsync_AlreadyRevoked_ReturnsFalse` | Can't revoke twice |
| `RevokeRefreshTokenAsync_UnknownToken_ReturnsFalse` | Returns false for missing token |

**RevokeAllRefreshTokensForUserAsync**

| Test | Verifies |
|------|----------|
| `RevokeAllRefreshTokensForUserAsync_RevokesOnlyActiveTokens` | Only active tokens revoked; already-revoked left alone |
