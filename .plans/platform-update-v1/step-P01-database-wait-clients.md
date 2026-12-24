# Step P1: Database wait in the client libraries

**Depends on:** nothing (first step).
**Container plan:** A1, S2.
**Working directory:** `C:\Dev\AppPlatform\clients`.

## Goal

Every app on a serverless database must wait until the database answers before its route guards
query it. Today only `apps/Management/WebApp/src/app/shared/database-availability.service.ts` does
this, and it polls every second forever. This step moves the behaviour into the three client
libraries, with backoff, a time limit, a pause while the tab is hidden, and a retry action.

Read `apps/Management/WebApp/src/app/shared/database-availability.service.ts` and
`apps/Management/WebApp/src/app/app.ts` first. They are the behaviour you are generalising.
**Do not change them** in this step.

## The health contract this step relies on

`GET {apiRoot}/health` is anonymous and returns:

```json
{ "status": "ok", "version": "0.2.1.0", "environment": "production", "database": "ok" }
```

`database` is `"ok"`, `"unavailable"` or `"skipped"`. `"skipped"` means the server does not check
the database (the setting `health:checkDatabase` is off). While the Function App cold-starts, the
request may fail entirely (network error or 5xx).

## Tasks

### 1. Core: `clients/app-client/src/database-wait.ts` (new file)

Write this file exactly:

```ts
/** What /api/health returns. `database` is absent on platform versions before 0.2.1. */
export interface HealthResponse {
  status: string;
  version?: string;
  environment?: string;
  database?: 'ok' | 'unavailable' | 'skipped';
}

/** The one call the wait needs; an ApiClient satisfies it. */
export interface HealthApi {
  get<T>(path: string): Promise<T>;
}

export type DatabaseStatus = 'waiting' | 'ready' | 'failed';

export interface WaitForDatabaseOptions {
  /** Give up after this long, not counting time the tab was hidden. Default 180 000 ms. */
  timeoutMs?: number;
  /** Delays between attempts; the last one repeats. Default [1000, 2000, 5000]. */
  delaysMs?: number[];
  /** Stops waiting; the result is then 'failed'. */
  signal?: AbortSignal;
  /** Called after every attempt, with the response or null when the request failed. */
  onAttempt?(attempt: number, health: HealthResponse | null): void;
  /** @internal Test seam: the clock. */
  now?: () => number;
  /** @internal Test seam: waiting between attempts. */
  sleep?: (ms: number, signal?: AbortSignal) => Promise<void>;
}

const DEFAULT_TIMEOUT_MS = 180_000;
const DEFAULT_DELAYS_MS = [1000, 2000, 5000];

function defaultSleep(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise(resolve => {
    const timer = setTimeout(resolve, ms);
    signal?.addEventListener('abort', () => {
      clearTimeout(timer);
      resolve();
    }, { once: true });
  });
}

/** Resolves when the document is visible (at once outside a browser, or when aborted). */
function whenVisible(signal?: AbortSignal): Promise<void> {
  if (typeof document === 'undefined' || !document.hidden) {
    return Promise.resolve();
  }
  return new Promise(resolve => {
    const done = () => {
      document.removeEventListener('visibilitychange', onChange);
      resolve();
    };
    const onChange = () => {
      if (!document.hidden) done();
    };
    document.addEventListener('visibilitychange', onChange);
    signal?.addEventListener('abort', done, { once: true });
  });
}

function isReady(health: HealthResponse | null): boolean {
  if (!health) return false;
  // 'skipped' (the server does not check) and an absent field (an older server) both mean
  // there is nothing to wait for.
  return health.database === undefined || health.database === 'ok' || health.database === 'skipped';
}

/**
 * Polls /api/health until the database answers. A serverless Azure SQL database pauses when idle
 * and needs up to a minute to resume; the health request starts that resume. Resolves 'ready', or
 * 'failed' when the time limit passes or the signal aborts. Never throws.
 */
export async function waitForDatabase(
  api: HealthApi,
  options: WaitForDatabaseOptions = {},
): Promise<'ready' | 'failed'> {
  const now = options.now ?? (() => Date.now());
  const sleep = options.sleep ?? defaultSleep;
  const delays = options.delaysMs && options.delaysMs.length > 0 ? options.delaysMs : DEFAULT_DELAYS_MS;
  let deadline = now() + (options.timeoutMs ?? DEFAULT_TIMEOUT_MS);

  for (let attempt = 1; ; attempt++) {
    if (options.signal?.aborted) return 'failed';

    // Time spent hidden does not count against the limit.
    const hiddenSince = now();
    await whenVisible(options.signal);
    deadline += now() - hiddenSince;
    if (options.signal?.aborted) return 'failed';

    let health: HealthResponse | null = null;
    try {
      health = await api.get<HealthResponse>('health');
    } catch {
      // The Function App itself may still be starting: keep waiting.
      health = null;
    }
    options.onAttempt?.(attempt, health);

    if (isReady(health)) return 'ready';

    const delay = delays[Math.min(attempt - 1, delays.length - 1)];
    if (now() + delay > deadline) return 'failed';
    await sleep(delay, options.signal);
  }
}

/**
 * Observable wrapper around waitForDatabase for UI frameworks: one wait at a time, a status the
 * UI can render, and a retry after 'failed'.
 */
export class DatabaseStatusStore {
  private status: DatabaseStatus = 'waiting';
  private readonly listeners = new Set<() => void>();
  private running: Promise<void> | null = null;

  constructor(
    private readonly api: HealthApi,
    private readonly options: WaitForDatabaseOptions = {},
  ) {}

  getStatus(): DatabaseStatus {
    return this.status;
  }

  /** Returns an unsubscribe function. */
  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  /** Starts waiting. Calling it again while waiting or after 'ready' does nothing new. */
  start(): Promise<void> {
    this.running ??= this.run();
    return this.running;
  }

  /** After 'failed', waits again. Otherwise the same as start(). */
  retry(): Promise<void> {
    if (this.status === 'failed') {
      this.running = null;
    }
    return this.start();
  }

  private async run(): Promise<void> {
    this.set('waiting');
    const result = await waitForDatabase(this.api, this.options);
    this.set(result);
  }

  private set(status: DatabaseStatus): void {
    if (status === this.status) return;
    this.status = status;
    for (const listener of this.listeners) listener();
  }
}
```

### 2. Core: export it

In `clients/app-client/src/index.ts`, add after the `tenant-session.js` export block:

```ts
export {
  waitForDatabase,
  DatabaseStatusStore,
  type DatabaseStatus,
  type HealthApi,
  type HealthResponse,
  type WaitForDatabaseOptions,
} from './database-wait.js';
```

Do **not** call `waitForDatabase` from `createPlatformClient()`. Waiting is the app's decision.

### 3. Core tests: `clients/app-client/src/database-wait.test.ts` (new file)

Use a fake clock and a fake `sleep` that advances it, so no real time passes:

```ts
import { describe, it, expect, vi, afterEach } from 'vitest';
import { waitForDatabase, DatabaseStatusStore, type HealthResponse } from './database-wait.js';

function fakeTime() {
  let t = 0;
  const slept: number[] = [];
  return {
    now: () => t,
    sleep: async (ms: number) => { slept.push(ms); t += ms; },
    slept,
  };
}

function apiReturning(...results: Array<HealthResponse | Error>) {
  const get = vi.fn(async () => {
    const next = results.length > 1 ? results.shift()! : results[0];
    if (next instanceof Error) throw next;
    return next;
  });
  return { get } as { get: typeof get } & { get<T>(p: string): Promise<T> };
}

const ok: HealthResponse = { status: 'ok', database: 'ok' };
const down: HealthResponse = { status: 'ok', database: 'unavailable' };

afterEach(() => {
  Object.defineProperty(document, 'hidden', { configurable: true, value: false });
});
```

Write one `it` per case:

1. `database: 'ok'` → resolves `'ready'` after 1 call; `slept` is `[]`.
2. `database: 'skipped'` → `'ready'` after 1 call.
3. No `database` field (`{ status: 'ok' }`) → `'ready'`.
4. `down, down, ok` → `'ready'`; `get` called 3 times; `slept` equals `[1000, 2000]`.
5. `Error, ok` → `'ready'`; `get` called 2 times (a failed request is retried).
6. Always `down`, `timeoutMs: 10_000` → `'failed'`; `slept` equals `[1000, 2000, 5000]`. The next
   5000 would pass the deadline, so it stops.
7. `get` is called with the path `'health'`.
8. An already aborted `signal` → `'failed'` and `get` never called.
9. `onAttempt` receives `(1, null)` for a failed request and `(2, ok)` for the next.
10. Hidden tab: set `document.hidden` to `true` with
    `Object.defineProperty(document, 'hidden', { configurable: true, value: true })`, start the
    wait, `await Promise.resolve()` a few times, and assert that `get` was not called. Then set
    `hidden` to `false`, `document.dispatchEvent(new Event('visibilitychange'))`, await the
    promise, and assert `'ready'`.
11. `DatabaseStatusStore`:
    - status starts `'waiting'`;
    - after `await start()` with an `ok` API it is `'ready'` and a subscriber was called once;
    - `start()` twice makes only one wait (`get` called once);
    - with a down API and `timeoutMs: 1000` it ends `'failed'`;
    - `retry()` with the API now returning `ok` ends `'ready'`.

    Pass `{ now, sleep, timeoutMs }` through the store's options.

### 4. Angular: `clients/app-client-angular/src/lib/database-status.service.ts` (new file)

```ts
import { Injectable, InjectionToken, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { DatabaseStatusStore, type DatabaseStatus, type WaitForDatabaseOptions } from '@patrickschop/app-client';
import { API_CLIENT } from './injection-tokens';

/** Optional: override the wait's time limit or delays. */
export const DATABASE_WAIT_OPTIONS = new InjectionToken<WaitForDatabaseOptions>('DATABASE_WAIT_OPTIONS');

/**
 * Waits for the database before the router navigates. Use with
 * provideRouter(routes, withDisabledInitialNavigation()) and call start() from the root component;
 * the first navigation runs once the database answers, because route guards query it.
 */
@Injectable({ providedIn: 'root' })
export class DatabaseStatusService {
  private readonly router = inject(Router);
  private readonly store = new DatabaseStatusStore(
    inject(API_CLIENT) as { get<T>(path: string): Promise<T> },
    inject(DATABASE_WAIT_OPTIONS, { optional: true }) ?? {},
  );
  private readonly state = signal<DatabaseStatus>(this.store.getStatus());
  private navigated = false;

  /** 'waiting', 'ready' or 'failed'. */
  readonly status = this.state.asReadonly();

  constructor() {
    this.store.subscribe(() => {
      const status = this.store.getStatus();
      this.state.set(status);
      if (status === 'ready' && !this.navigated) {
        this.navigated = true;
        this.router.initialNavigation();
      }
    });
  }

  /** Idempotent. */
  start(): Promise<void> {
    return this.store.start();
  }

  /** After 'failed': wait again. */
  retry(): Promise<void> {
    return this.store.retry();
  }
}
```

The `as { get... }` cast is temporary. Step P9 types `API_CLIENT` structurally and removes it.

### 5. Angular: `clients/app-client-angular/src/lib/components/startup/startup.component.ts` (new file)

```ts
import { Component, inject, input } from '@angular/core';
import { DatabaseStatusService } from '../../database-status.service';

/**
 * What the app shows instead of its shell while the database resumes: a spinner, a message that
 * appears after 2 seconds (a warm database answers before then, so there is no flash), and on
 * failure the message plus a "Try again" button. It shows no content of its own when ready; the app
 * decides what to show then:
 *
 *   @if (db.status() === 'ready') { ...shell... } @else { <ps-startup message="..." /> }
 */
@Component({
  selector: 'ps-startup',
  standalone: true,
  template: `
    @if (db.status() === 'failed') {
      <div class="ps-startup ps-startup-failed" role="alert">
        <p class="ps-startup-message">{{ failedMessage() }}</p>
        <button type="button" class="ps-startup-retry" (click)="db.retry()">Try again</button>
      </div>
    } @else if (db.status() === 'waiting') {
      <div class="ps-startup" role="status">
        <div class="ps-startup-spinner" aria-hidden="true"></div>
        <p class="ps-startup-message ps-startup-message-delayed">{{ message() }}</p>
      </div>
    }
  `,
})
export class StartupComponent {
  protected readonly db = inject(DatabaseStatusService);
  readonly message = input('The application is starting up.');
  readonly failedMessage = input('The application did not start in time. Please try again.');
}
```

### 6. Angular: export both

Append to `clients/app-client-angular/src/public-api.ts`:

```ts
export * from './lib/database-status.service';
export * from './lib/components/startup/startup.component';
```

### 7. Angular tests: `clients/app-client-angular/src/lib/database-status.spec.ts` (new file)

Follow the style of `src/lib/components/tenancy/tenancy-components.spec.ts`. Provide:

```ts
TestBed.configureTestingModule({
  providers: [
    provideRouter([]),
    { provide: API_CLIENT, useValue: { get: vi.fn(...) } },
    { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 50 } },
  ],
});
const initialNavigation = vi.spyOn(TestBed.inject(Router), 'initialNavigation').mockImplementation(() => {});
```

Cases:

1. `get` resolves `{ status: 'ok', database: 'ok' }`: after `await service.start()`, `status()` is
   `'ready'` and `initialNavigation` was called once. Call `start()` again: it is still called once.
2. `get` always resolves `unavailable`: after `await service.start()`, `status()` is `'failed'`
   and `initialNavigation` was not called.
3. Then make `get` resolve `ok` and `await service.retry()`: `'ready'`, and `initialNavigation` was
   called once.
4. `StartupComponent`:
   - while waiting, it renders `.ps-startup-spinner`. Use a `get` that never resolves:
     `new Promise(() => {})`. Call `service.start()` without awaiting it, then
     `fixture.detectChanges()`;
   - when failed, it renders `.ps-startup-retry`, and clicking it calls `retry` (spy on the
     service);
   - when ready, it renders nothing (`fixture.nativeElement.textContent.trim()` is `''`).

### 8. React: `clients/app-client-react/src/startup.tsx` (new file)

```tsx
import { ReactNode, JSX, useEffect, useMemo, useSyncExternalStore } from 'react';
import { DatabaseStatusStore, type DatabaseStatus, type WaitForDatabaseOptions } from '@patrickschop/app-client';
import { usePlatformContext } from './context';

export function useDatabaseStatus(options?: WaitForDatabaseOptions): { status: DatabaseStatus; retry: () => void } {
  const { api } = usePlatformContext();
  // One store per ApiClient; options are read once.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const store = useMemo(() => new DatabaseStatusStore(api, options), [api]);
  useEffect(() => {
    void store.start();
  }, [store]);
  const status = useSyncExternalStore(
    listener => store.subscribe(listener),
    () => store.getStatus(),
    () => store.getStatus(),
  );
  return { status, retry: () => void store.retry() };
}

export interface StartupGateProps {
  children: ReactNode;
  message?: string;
  failedMessage?: string;
  options?: WaitForDatabaseOptions;
}

/** Renders its children once the database answers; until then a spinner, on failure a retry. */
export function StartupGate({
  children,
  message = 'The application is starting up.',
  failedMessage = 'The application did not start in time. Please try again.',
  options,
}: StartupGateProps): JSX.Element {
  const { status, retry } = useDatabaseStatus(options);
  if (status === 'ready') return <>{children}</>;
  if (status === 'failed') {
    return (
      <div className="ps-startup ps-startup-failed" role="alert">
        <p className="ps-startup-message">{failedMessage}</p>
        <button type="button" className="ps-startup-retry" onClick={retry}>Try again</button>
      </div>
    );
  }
  return (
    <div className="ps-startup" role="status">
      <div className="ps-startup-spinner" aria-hidden="true" />
      <p className="ps-startup-message ps-startup-message-delayed">{message}</p>
    </div>
  );
}
```

If `eslint-disable` comments are not used in this package (check for an eslint config), drop that
line.

Append to `clients/app-client-react/src/index.ts`:

```ts
export { useDatabaseStatus, StartupGate } from './startup';
export type { StartupGateProps } from './startup';
```

### 9. React tests: `clients/app-client-react/src/startup.test.tsx` (new file)

Follow `src/tenancy.test.tsx`. Render inside
`<PlatformContext.Provider value={{ api: { get } } as any}>` (import `PlatformContext` from
`./context`). Cases:

1. `ok`: after `await act(async () => {})`, the children are shown.
2. Always `unavailable` with `options={{ delaysMs: [1], timeoutMs: 20 }}`: wait with
   `await screen.findByText('Try again')`; the children are not shown.
3. Click "Try again" with `get` now returning `ok`: the children appear.

### 10. READMEs

- `clients/app-client/README.md`: add a section "Waiting for the database" with the health
  contract (above), `waitForDatabase` and its options, and the defaults (180 s, 1 s / 2 s / 5 s,
  paused while hidden).
- `clients/app-client-angular/README.md`: add a section "Waiting for the database" with this
  usage, copied from Management's pattern:

```ts
// app.config.ts
provideRouter(routes, withDisabledInitialNavigation()),
```

```ts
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

  Explain both lines: route guards query the database, so the first navigation must wait; and
  projected content is created even when hidden, which is why the app keeps the `@if` instead of a
  wrapping component.

- `clients/app-client-react/README.md`: `<StartupGate>` around the routes, plus `useDatabaseStatus`.

## Verify

```bash
cd /c/Dev/AppPlatform
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client
(cd clients/app-client && npx vitest run)          # all pass, including database-wait.test.ts
npm run build --prefix clients --workspace @patrickschop/app-client-angular
(cd clients/app-client-angular && npm test)        # all pass, including database-status.spec.ts
(cd clients/app-client-react && npm test && npm run build)
(cd starters/angular && npm ci && npm test && npm run build)            # unchanged, still green
(cd apps/Management/WebApp && npm ci && npm test && npm run build)      # unchanged, still green
```

**Expected:**
- every command exits 0;
- the new core test file reports at least 11 passing tests;
- `grep -n "waitForDatabase" clients/app-client/dist/index.d.ts` prints a line;
- `grep -n "StartupComponent" clients/app-client-angular/dist/index.d.ts` prints a line. If the
  dist uses a different `.d.ts` name, grep `dist/` recursively.

## Done when

- [ ] `waitForDatabase` and `DatabaseStatusStore` are exported from `@patrickschop/app-client`, with tests.
- [ ] `DatabaseStatusService`, `DATABASE_WAIT_OPTIONS` and `<ps-startup>` are exported from the Angular adapter, with tests.
- [ ] `useDatabaseStatus` and `<StartupGate>` are exported from the React adapter, with tests.
- [ ] Three READMEs document the usage.
- [ ] The starter and Management WebApp still build and pass their tests (not yet changed).

## Commit

```
P1: database wait in the client libraries (waitForDatabase, ps-startup, StartupGate)
```
