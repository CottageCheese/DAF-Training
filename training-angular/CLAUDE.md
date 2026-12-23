# training-angular — CLAUDE.md

Angular 22 SPA frontend for the DAF-Training application. Communicates exclusively with the ASP.NET Core API (`TrainingProject.Api`) on port 7001. No server-side rendering, no lazy-loaded modules, no NgRx.

---

## Tech Stack

| Concern | Library / Version |
|---|---|
| Framework | Angular 22 (standalone components) |
| Language | TypeScript ~6.0 |
| Reactivity | RxJS ~7.8 + Angular Signals |
| Styling | Bootstrap 5.3 (CSS only — no `bootstrap.js`) |
| Testing | Karma + Jasmine |
| Build | Angular CLI 22 |

---

## Project Structure

```
src/app/
├── core/
│   ├── api.ts                        # api() URL helper — prepends environment.apiBase
│   ├── auth/
│   │   ├── auth.service.ts           # Login, register, logout, token refresh
│   │   └── token-storage.service.ts  # localStorage: access/refresh tokens + expiry
│   ├── guards/
│   │   ├── auth.guard.ts             # Redirects unauthenticated → /login
│   │   └── already-logged-in.guard.ts # Redirects authenticated away from /login, /register
│   ├── interceptors/
│   │   └── auth.interceptor.ts       # Injects Bearer token; proactive + reactive refresh
│   └── models/
│       ├── auth.models.ts            # AuthResponse, LoginRequest, RegisterRequest, AuthUser, JwtPayload
│       └── training.models.ts            # TrainingListViewModel, TakeTrainingViewModel, TrainingResultViewModel, etc.
├── features/
│   ├── auth/
│   │   ├── login/login.component.ts
│   │   └── register/register.component.ts
│   ├── training/
│   │   ├── training-list/training-list.component.ts
│   │   ├── take-training/take-training.component.ts
│   │   ├── training-result/training-result.component.ts
│   │   ├── training.service.ts
│   │   └── training.routes.ts            # Sub-routes for the training feature
│   └── history/
│       ├── history.component.ts
│       └── history.service.ts
└── shared/
    └── components/
        ├── navbar/navbar.component.ts
        ├── grade-badge/grade-badge.component.ts  # Input: grade string → coloured Bootstrap badge
        └── loading-spinner/loading-spinner.component.ts
```

All components use **inline templates** (no `.html` files).

---

## Architecture & Design Patterns

- **Standalone components** — no `NgModule`. All components declare their own `imports`.
- **Functional guards** — `CanActivateFn` functions, not classes.
- **Functional interceptor** — `HttpInterceptorFn`, registered in `app.config.ts`.
- **Service-based state** — no NgRx/store. Each service owns its state as private `BehaviorSubject`s.
- **Signal exposure** — BehaviorSubjects are converted to signals via `toSignal()` for template consumption.
- **Computed signals** — derived state lives in `computed()` (e.g. `isLoggedIn`, `canSubmit`, `progress`).
- **Component-local signals** — loading, error, and UI state use `signal()` directly in components.

---

## Data Flow

```
HTTP Response
  → service BehaviorSubject.next(value)
    → toSignal(bs$)               // read in templates as signal()
      → component template        // auto-updates via Angular change detection
```

Example — training list:
1. `TrainingListComponent.ngOnInit()` calls `trainingService.loadTrainings()`
2. `TrainingService` POSTs to API, calls `_trainings$.next(data)`
3. Template reads `trainingService.trainings()` (signal)

---

## State Management

No centralised store. State lives in services:

```typescript
// In a service:
private _items$ = new BehaviorSubject<Item[]>([]);
readonly items = toSignal(this._items$, { initialValue: [] });

loadItems(): void {
  this.http.get<Item[]>(api('/api/items')).subscribe(data => this._items$.next(data));
}
```

Each service also exposes `loading` and `error` signals the same way.

Component-local state (transient UI state):
```typescript
loading = signal(false);
error = signal<string | null>(null);
currentIndex = signal(0);
```

Derived state:
```typescript
canSubmit = computed(() => this.selections().size === this.training()?.totalQuestions);
```

---

## API Integration

### URL helper (`core/api.ts`)

```typescript
export function api(path: string): string {
  return `${apiBase}${path}`;
}
```

`apiBase` is a module-level string seeded from `environment.apiBase`
(`https://localhost:7001` in dev; `environment.ci.ts` swaps to
`http://localhost:7000` under the `ci` build configuration). On
bootstrap, `provideAppInitializer` calls `loadRuntimeConfig()`
which fetches `/assets/config.json` and overwrites `apiBase` if
the response is a 200 with an `apiBase` field. No file is committed
in the repo — dev and CI rely on the compiled-in env defaults;
production deployments write `public/assets/config.json` before
serving. CI does the same via the "Write Angular runtime config"
workflow step.

### Endpoints

```
POST   /api/auth/login
POST   /api/auth/register
POST   /api/auth/refresh
POST   /api/auth/revoke

GET    /api/trainings
POST   /api/trainings/{trainingId}/start
POST   /api/trainings/attempts/{attemptId}/submit
GET    /api/trainings/attempts/{attemptId}/result
GET    /api/trainings/my-history
```

### Auth Interceptor (`core/interceptors/auth.interceptor.ts`)

Two-phase token strategy:
1. **Proactive** — if `TokenStorageService.isAccessTokenExpired()` (with 30 s buffer), refresh before sending request
2. **Reactive** — if response returns 401, refresh and retry the original request once

Auth endpoints (`/api/auth/`) are excluded from interception to prevent loops.
Concurrent refresh requests are deduplicated via `shareReplay(1)`.

---

## Routing

Defined in `app.routes.ts` and `features/training/training.routes.ts`.

```
''                                    → redirect → /trainings
/login                                → LoginComponent          [alreadyLoggedInGuard]
/register                             → RegisterComponent       [alreadyLoggedInGuard]
/trainings                              → (training sub-routes)       [authGuard]
  /trainings                            → TrainingListComponent
  /trainings/:trainingId/take               → TakeTrainingComponent
  /trainings/attempts/:attemptId/result → TrainingResultComponent
/history                              → HistoryComponent        [authGuard]
/**                                   → redirect → /trainings
```

`withComponentInputBinding()` is NOT used on training routes — components read route params via `ActivatedRoute.snapshot`.

---

## Testing Strategy

**Framework:** Karma + Jasmine
**Run:** `npm test`

17 spec files exist (services, guards, interceptor, components):

| File | Covers |
|---|---|
| `core/api.spec.ts` | Runtime config precedence, URL builder |
| `core/auth/auth.service.spec.ts` | Login, register, refresh, deduplication |
| `core/auth/token-storage.service.spec.ts` | localStorage get/set/clear/expiry |
| `core/guards/auth.guard.spec.ts` | Redirect when unauthenticated |
| `core/guards/already-logged-in.guard.spec.ts` | Redirect when authenticated |
| `core/interceptors/auth.interceptor.spec.ts` | Token injection, 401 retry, refresh |
| `features/history/history.component.spec.ts` | History list rendering |
| `features/history/history.service.spec.ts` | History loading |
| `features/training/training.service.spec.ts` | Training CRUD operations |
| `features/training/take-training/take-training.component.spec.ts` | Training UI state |
| `features/training/training-list/training-list.component.spec.ts` | Training list rendering |
| `shared/components/grade-badge/grade-badge.component.spec.ts` | Grade → CSS class |
| `shared/components/navbar/navbar.component.spec.ts` | Navbar auth state |

**Patterns:**
- `TestBed.configureTestingModule()` for dependency injection
- `jasmine.createSpyObj()` for service mocks
- `HttpClientTestingModule` + `HttpTestingController` for HTTP
- Signal inputs set via `fixture.componentRef.setInput()`

**E2E / a11y:** Playwright + axe-core suite lives at `../tests/playwright/` (shared with the MVC hosts). Requires API 7000, Web 5001, Admin 5003, and Angular 4200 all running. See `tests/playwright/README.md`.

---

## Key Files Explained

| File | Purpose |
|---|---|
| `core/api.ts` | Single source of truth for API base URL |
| `core/auth/auth.service.ts` | Central auth state; login/logout/refresh; exposes `isLoggedIn` signal and `currentUser` signal |
| `core/auth/token-storage.service.ts` | Reads/writes JWT tokens from localStorage; `isAccessTokenExpired()` includes 30 s buffer |
| `core/interceptors/auth.interceptor.ts` | Proactive + reactive token refresh; never intercepts `/api/auth/` |
| `features/training/training.service.ts` | Training state hub; holds active training, result, and training list as signals |
| `app.config.ts` | Bootstraps `HttpClient` with interceptor, router with routes |
| `app.routes.ts` | Top-level route definitions with guards |
| `src/environments/environment.ts` | Dev API base: `https://localhost:7001` |

---

## How to Run & Develop

```bash
# Install dependencies
npm install

# Development server (http://localhost:4200)
# Requires TrainingProject.Api running on https://localhost:7001
npm start

# Run unit tests (Karma/Jasmine)
npm test

# Production build
npm run build
```

The dev server proxies nothing — the Angular app calls the API directly. CORS must be permissive on the API during development.

---

## How to Add a New Feature

Follow the pattern used by `history`:

### 1. Add model(s) to `core/models/`
```typescript
// core/models/my-feature.models.ts
export interface MyItemViewModel {
  id: number;
  title: string;
}
```

### 2. Create a service in `features/my-feature/`
```typescript
@Injectable({ providedIn: 'root' })
export class MyFeatureService {
  private http = inject(HttpClient);
  private _items$ = new BehaviorSubject<MyItemViewModel[]>([]);
  private _loading$ = new BehaviorSubject(false);

  readonly items = toSignal(this._items$, { initialValue: [] });
  readonly loading = toSignal(this._loading$, { initialValue: false });

  loadItems(): void {
    this._loading$.next(true);
    this.http.get<MyItemViewModel[]>(api('/api/my-feature'))
      .pipe(finalize(() => this._loading$.next(false)))
      .subscribe(data => this._items$.next(data));
  }
}
```

### 3. Create a component (inline template)
```typescript
@Component({
  selector: 'app-my-feature',
  standalone: true,
  imports: [CommonModule, LoadingSpinnerComponent],
  template: `
    @if (service.loading()) {
      <app-loading-spinner />
    } @else {
      <!-- render service.items() -->
    }
  `
})
export class MyFeatureComponent {
  service = inject(MyFeatureService);
  ngOnInit() { this.service.loadItems(); }
}
```

### 4. Add a route in `app.routes.ts`
```typescript
{ path: 'my-feature', component: MyFeatureComponent, canActivate: [authGuard] }
```

### 5. Add nav link in `NavbarComponent` if needed

---

## Known Issues / Technical Debt

- **Production API URL** — set at deploy time by overwriting `public/assets/config.json`; fallback is `environment.apiBase` (dev URL) if fetch fails
- **Dual API surface on services** — each service exposes both `_items$` (BehaviorSubject) and `items` (signal); only signals should be read in components
- **Partial test coverage** — 17 spec files; core services/guards/interceptor covered, some feature components still bare
- **No Angular-local E2E** — axe-core/Playwright a11y suite lives in the solution-level `tests/playwright/` and requires all four local servers up
- **Route params via snapshot** — `TakeTrainingComponent` and `TrainingResultComponent` read `ActivatedRoute.snapshot.params` rather than using `withComponentInputBinding()`; means no live param updates
- **No pagination** — history endpoint returns all records; could become a problem at scale
- **No retry on training start failure** — `TrainingListComponent` sets `startingId` to `null` on error but does not offer a retry path
- **Bootstrap JS not loaded** — collapse/dropdown/modal behaviour requires `bootstrap.bundle.js`; only CSS is imported. Navbar collapse is handled manually with a custom `menuOpen` signal
