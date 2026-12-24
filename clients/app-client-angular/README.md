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

### ConfigService

```typescript
const config = inject(ConfigService);
const apiRoot = config.get('api.root');
```

### Injection Tokens

- `APP_CONFIG` — the loaded AppConfig
- `API_CLIENT` — the ApiClient instance
- `AUTH_CLIENT` — the AuthClient instance (or null if auth not configured)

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
