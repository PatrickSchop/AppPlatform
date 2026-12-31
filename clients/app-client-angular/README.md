# @patrickschop/app-client-angular

Angular 19+ adapter for the PS App Platform. Provides DI configuration, signals-based task service, HTTP interceptor, and unstyled task progress component.

## Installation

```bash
npm install @patrickschop/app-client @patrickschop/app-client-angular
```

## Usage

In your Angular app's bootstrap or component providers:

```typescript
import { provideAppPlatform } from '@patrickschop/app-client-angular';

bootstrapApplication(AppComponent, {
  providers: [
    provideAppPlatform(),
    provideHttpClient(withInterceptors([platformAuthInterceptor])),
  ],
});
```

## Services

### BackgroundTaskService

```typescript
export class MyComponent {
  private tasks = inject(BackgroundTaskService);

  get isWorking(): boolean {
    return this.tasks.hasRunningTasks();
  }

  async createTask(): Promise<void> {
    const taskId = await this.tasks.createTask('MyTask', { data: 'test' });
  }

  ngOnInit(): void {
    this.tasks.tasks$.subscribe(tasks => {
      console.log('Tasks updated:', tasks);
    });
  }
}
```

### onServerSignal

```typescript
export class NotesComponent {
  constructor() {
    onServerSignal('notes', () => void this.load());
  }
}
```

Calls the listener when the topic changed on the server. See "Signals" in the README of
`@patrickschop/app-client`.

For a resource topic, the third argument sends headers with every wait request, for example a player's
token:

```typescript
onServerSignal('poll-control', () => void this.load(), { headers: () => ({ 'X-Player-Token': token }) });
```

### ConfigService

```typescript
const config = inject(ConfigService);
const apiRoot = config.get('api.root');
```

### Injection Tokens

- `APP_CONFIG` — the loaded AppConfig
- `API_CLIENT` — typed as the structural `PlatformApi` interface, so `inject(API_CLIENT)` returns the platform's API client with no cast
- `AUTH_CLIENT` — typed as the structural `PlatformAuth | null` interface; `null` when auth is not configured
- `TASK_POLLER` — the background-task poller used by `BackgroundTaskService` (apps don't usually inject this directly; use the service)
- `SIGNAL_CLIENT`: the signal client; components use `onServerSignal()`
- `TENANT_SESSION`, `TENANT_SWITCHED` — the current tenant and the switch signal

> **Why `PlatformApi` / `PlatformAuth` and not the classes?** `ApiClient` and `AuthClient` have
> private members and TypeScript compares such classes nominally. When an app links
> `@patrickschop/app-client` from this monorepo with `file:`, two copies of the class can end up on
> the type-checker's path; the cast `as unknown as ApiClient` worked around it but was a code smell.
> `PlatformApi` / `PlatformAuth` are interfaces, so two copies stay compatible.

### Linking the libraries with `file:`

When an app in this repo depends on the libraries by `file:../../clients/...` path, add
`"preserveSymlinks": true` to both `tsconfig.json` (under `compilerOptions`) and `angular.json`
(under `architect.build.options`) so TypeScript resolves the libraries from the app's location,
deduplicating them. The starter does this; see `starters/angular/tsconfig.json` and
`starters/angular/angular.json`.

## Components

### TaskProgressComponent

An unstyled component showing running tasks with their progress percentages:

```html
<PS-task-progress></PS-task-progress>
```

Style the following CSS classes:
- `.ps-task-progress` — container
- `.ps-task-item` — individual task
- `.ps-task-header` — title area
- `.ps-task-type` — task type label
- `.ps-task-status` — status label
- `.ps-task-description` — task description
- `.ps-task-progress-bar` — progress bar container
- `.ps-task-progress-fill` — filled progress bar
- `.ps-task-percentage` — percentage text
## Toasts

Short messages in the corner of the screen. Place `<ps-toast />` once in your root template, then call `inject(ToastService).show(...)` to display messages:

```typescript
export class MyComponent {
  private toast = inject(ToastService);

  async loadData(): Promise<void> {
    try {
      await this.api.get('/api/data');
    } catch (error) {
      this.toast.show('Failed to load data', 'error');
    }
  }

  success(): void {
    this.toast.show('Data saved!', 'info', 3000);
  }
}
```

**API:**
- `show(message: string, type?: 'info' | 'error' | 'warning', durationMs?: number)` — Show a toast. Defaults: type `'info'`, duration `5000` ms.
- `remove(id: string)` — Dismiss a specific toast.

Style the following CSS classes:
- `.ps-toast-container` — container with `aria-live="polite"`
- `.ps-toast` — individual toast
- `.ps-toast-info`, `.ps-toast-error`, `.ps-toast-warning` — type variants

## Waiting for the database

Before the first navigation, route guards query the database. Wait for it to be ready using `DatabaseStatusService`:

```typescript
// app.config.ts
provideRouter(routes, withDisabledInitialNavigation()),
```

```typescript
// app.ts
export class AppComponent {
  protected readonly db = inject(DatabaseStatusService);
  constructor() { void this.db.start(); }
}
```

```html
<!-- app.component.html -->
@if (db.status() === 'ready') {
  ...the shell with <router-outlet />...
} @else {
  <ps-startup message="My app is starting up." />
}
```

**Why disable initial navigation?** The router's guards query the database, so the first navigation must wait until `DatabaseStatusService` completes. After calling `start()`, the service automatically triggers `initialNavigation()` once the database is ready.

**Why use `@if` instead of a wrapping component?** Projected content is created even when hidden by `*ngIf`, which would cause the app's route guards to run while still waiting. Using a signal-based `@if` keeps the shell completely unmounted until ready.

Optionally override the time limit and retry delays with `DATABASE_WAIT_OPTIONS`:

```typescript
providers: [
  { provide: DATABASE_WAIT_OPTIONS, useValue: { timeoutMs: 60_000, delaysMs: [500, 1000, 2000] } }
]
```
