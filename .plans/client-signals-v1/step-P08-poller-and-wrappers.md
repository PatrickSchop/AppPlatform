# Step P08: `TaskPoller` uses signals; Angular and React wrappers

**Depends on:** P07.
**Container plan:** D3, D8, A4, A5.
**Start patch:** `runs/P08/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers the `src` folders of the three packages. Their `README.md` files (task 5) are not in it.
**Planner:** not needed.
**Approval needed:** no.

## Goal

The task list follows signals instead of a poll every second. A refresh every 5 minutes stays, with a
`tasks/check`. While a task runs, the poller holds the wait open, so progress continues in a hidden tab.
When signals are off, it ignores the signal client and polls exactly as after P05. When they are on but keep
failing (503), it falls back to the same intervals until a wait succeeds. Angular and React apps get a one-line
subscription, which throws when signals are off.

## Risks

None.

## Files

| File | Change |
|---|---|
| `clients/app-client/src/task-poller.ts`, `index.ts` | use the signal client |
| `clients/app-client/src/task-poller-signals.test.ts` | new |
| `clients/app-client-angular/src/lib/injection-tokens.ts`, `src/lib/provide-app-platform.ts`, `src/public-api.ts` | token `SIGNAL_CLIENT` |
| `clients/app-client-angular/src/lib/on-server-signal.ts`, `on-server-signal.spec.ts` | new |
| `clients/app-client-react/src/hooks.ts`, `index.ts` | `useSignal` |
| `clients/app-client-react/src/signals.test.tsx` | new |
| `README.md` of each of the three packages | documentation |

## Tasks

### 1. `clients/app-client/src/task-poller.ts`

```diff
--- clients/app-client/src/task-poller.ts
+++ clients/app-client/src/task-poller.ts
@@ -1,4 +1,5 @@
 import { ApiClient } from './api-client.js';
+import type { SignalClient } from './signal-client.js';

 export interface BackgroundTask {
   id: string;
@@ -22,6 +23,13 @@
   autoStart?: boolean;
   /** Whether the server may be asked to run tasks now. False while nobody is signed in. */
   canCheck?: () => boolean;
+  /**
+   * With signals, tasks are read when they change, and the timer is only a slow safety net. A client with
+   * signals off is ignored: the poller then polls at its normal intervals.
+   */
+  signals?: SignalClient;
+  /** The interval of that safety net. Default 5 minutes. */
+  signalRefreshMs?: number;
 }

 /** A task that is still queued makes the poller ask again, at most this often. */
@@ -46,6 +54,11 @@
   private running = false;
   private canCheck: () => boolean;
   private lastCheckAt = Number.NEGATIVE_INFINITY;
+  private pollAgain = false;
+  private signals: SignalClient | null;
+  private signalRefreshMs: number;
+  private unsubscribe: (() => void) | null = null;
+  private releaseHold: (() => void) | null = null;

   readonly tasks!: readonly BackgroundTask[];

@@ -57,6 +70,8 @@
     this.expectTaskStartMs = options.expectTaskStartMs ?? 10000;
     this.currentIntervalMs = this.idleIntervalMs;
     this.canCheck = options.canCheck ?? (() => true);
+    this.signals = options.signals?.enabled ? options.signals : null;
+    this.signalRefreshMs = options.signalRefreshMs ?? 5 * 60 * 1000;

     Object.defineProperty(this, 'tasks', {
       get: () => this._tasks,
@@ -73,12 +88,16 @@
   start(): void {
     this.running = true;
     this.check();
+    this.listen();
     if (this.pollTimer !== null) return;
+    this.updatePollingInterval();
     this.schedulePoll();
   }

   stop(): void {
     this.running = false;
+    this.unsubscribe?.();
+    this.unsubscribe = null;
     if (this.pollTimer !== null) {
       clearTimeout(this.pollTimer);
       this.pollTimer = null;
@@ -87,6 +106,7 @@
       clearTimeout(this.expectTaskStartTimer);
       this.expectTaskStartTimer = null;
     }
+    this.updateHold();
   }

   async refresh(): Promise<void> {
@@ -107,9 +127,10 @@
       clearTimeout(this.expectTaskStartTimer);
     }
     this.expectTaskStartTimer = setTimeout(() => {
+      this.expectTaskStartTimer = null;
       this.updatePollingInterval();
-      this.expectTaskStartTimer = null;
     }, this.expectTaskStartMs);
+    this.updateHold();
   }

   async createTask(
@@ -149,12 +170,15 @@
   }

   private async poll(): Promise<void> {
-    if (this.pollInFlight) return;
+    if (this.pollInFlight) {
+      this.pollAgain = true; // this read may have started before the change
+      return;
+    }
     this.pollInFlight = true;

     try {
       const reading = this.api.get<BackgroundTask[]>('tasks');
-      if (Date.now() - this.lastCheckAt >= this.idleIntervalMs) {
+      if (!this.signals?.available && Date.now() - this.lastCheckAt >= this.idleIntervalMs) {
         this.check();
       }
       const tasks = await reading;
@@ -171,13 +195,63 @@
       this.errorCount++;
       const backoffMs = Math.min(1000 * Math.pow(2, this.errorCount), 5 * 60 * 1000);
       this.currentIntervalMs = backoffMs;
+      if (this.signals && this.pollTimer !== null) {
+        this.schedulePoll(); // the pending timer may have the slow interval
+      }
     } finally {
       this.pollInFlight = false;
     }
+    if (this.pollAgain) {
+      this.pollAgain = false;
+      await this.poll();
+    }
   }

   private updatePollingInterval(): void {
-    this.currentIntervalMs = this._tasks.some(isPending) ? this.activeIntervalMs : this.idleIntervalMs;
+    this.updateHold();
+    if (this.signals?.available) {
+      this.currentIntervalMs = this.signalRefreshMs;
+    } else {
+      this.currentIntervalMs = this._tasks.some(isPending) ? this.activeIntervalMs : this.idleIntervalMs;
+    }
+  }
+
+  private listen(): void {
+    const signals = this.signals;
+    if (!signals || this.unsubscribe) return;
+    const stopTopic = signals.subscribe('tasks', () => void this.poll());
+    // The signal client also calls the topic's listener on return, which reads the tasks.
+    const onReturn = () => {
+      this.check();
+      if (this.pollTimer === null) this.schedulePoll();
+    };
+    const onAvailability = () => {
+      this.updatePollingInterval();
+      this.schedulePoll();
+    };
+    signals.addEventListener('return', onReturn);
+    signals.addEventListener('availability', onAvailability);
+    this.unsubscribe = () => {
+      stopTopic();
+      signals.removeEventListener('return', onReturn);
+      signals.removeEventListener('availability', onAvailability);
+    };
+  }
+
+  /** Keeps the signal wait open while a task runs, also when the user looks at something else. */
+  private updateHold(): void {
+    const following = this.running && (this.expectTaskStartTimer !== null || this._tasks.some(isPending));
+    if (following) {
+      this.releaseHold ??= this.signals?.hold() ?? null;
+    } else {
+      this.releaseHold?.();
+      this.releaseHold = null;
+    }
+  }
+
+  /** The timer pauses while nobody looks. With signals that includes a visible tab nobody uses. */
+  private mayPoll(): boolean {
+    return this.signals?.available ? this.signals.present : this.isVisible;
   }

   private schedulePoll(): void {
@@ -186,7 +260,8 @@
     }
     this.pollTimer = setTimeout(() => {
       this.pollTimer = null;
-      if (this.isVisible) {
+      if (this.mayPoll()) {
+        if (this.signals?.available) this.check(); // every slow refresh
         this.poll().finally(() => this.schedulePoll());
       }
     }, this.currentIntervalMs);
@@ -195,7 +270,8 @@
   private handleVisibilityChange(): void {
     this.isVisible = !document.hidden;
     // A poller that was never started, or was stopped, must stay quiet when the tab comes back.
-    if (this.isVisible && this.running) {
+    // With signals, the `return` event does this.
+    if (this.isVisible && this.running && !this.signals) {
       this.check();
       this.poll().finally(() => {
         if (this.pollTimer === null && this.isVisible) {
```

In `clients/app-client/src/index.ts`, pass the signal client:

```ts
  const tasks = new TaskPoller({ api, autoStart: !tenancy, canCheck: signedIn, signals });
```

`signals.reset()` must stay the first line of the tenant `change` handler (P07), before `tasks.start()`.

### 2. `clients/app-client/src/task-poller-signals.test.ts` (new)

```ts
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiClient } from './api-client.js';
import { SignalClient } from './signal-client.js';
import { TaskPoller, type BackgroundTask } from './task-poller.js';

/** Stands in for SignalClient: the test decides when a signal arrives and whether the user is there. */
class FakeSignals extends EventTarget {
  enabled = true;
  available = true;
  present = true;
  holds = 0;
  listener: (() => void) | null = null;
  subscribe(topic: string, listener: () => void) {
    expect(topic).toBe('tasks');
    this.listener = listener;
    return () => { this.listener = null; };
  }
  hold() {
    this.holds++;
    return () => { this.holds--; };
  }
}

const MINUTE = 60_000;
const task = (status: BackgroundTask['status']) => ({ id: '1', status, createdDate: '2026-12-28' }) as BackgroundTask;
const tick = (ms = 0) => vi.advanceTimersByTimeAsync(ms);

describe('TaskPoller with signals', () => {
  let signals: FakeSignals;
  let poller: TaskPoller;
  let tasks: BackgroundTask[];
  const get = vi.fn(async () => tasks);
  const post = vi.fn(async () => ({ taskId: '1' }));
  const checks = () => post.mock.calls.filter(c => (c as unknown[])[0] === 'tasks/check').length;

  beforeEach(() => {
    vi.useFakeTimers();
    get.mockReset().mockImplementation(async () => tasks);
    post.mockClear();
    tasks = [];
    signals = new FakeSignals();
    poller = new TaskPoller({ api: { get, post } as unknown as ApiClient, signals: signals as unknown as SignalClient });
  });
  afterEach(() => {
    poller.stop();
    vi.useRealTimers();
  });

  it('reads on a signal, and otherwise only every 5 minutes', async () => {
    signals.listener!();
    await tick();
    expect(get).toHaveBeenCalledTimes(1);

    await tick(4 * MINUTE);
    expect(get).toHaveBeenCalledTimes(1);
    expect(checks()).toBe(1);

    await tick(MINUTE);
    expect(get).toHaveBeenCalledTimes(2);
    expect(checks()).toBe(2);
  });

  it('reads again when a signal arrives during a read', async () => {
    let finish!: (t: BackgroundTask[]) => void;
    get.mockImplementationOnce(() => new Promise(resolve => { finish = resolve; }));
    signals.listener!();
    await tick();
    signals.listener!();
    signals.listener!();
    expect(get).toHaveBeenCalledTimes(1);

    tasks = [task('Completed')];
    finish([task('Running')]);
    await tick();
    expect(get).toHaveBeenCalledTimes(2);
    expect(poller.tasks[0].status).toBe('Completed');
  });

  it('holds the wait open while a task runs', async () => {
    tasks = [task('Running')];
    signals.listener!();
    await tick();
    expect(signals.holds).toBe(1);

    tasks = [task('Completed')];
    signals.listener!();
    await tick();
    expect(signals.holds).toBe(0);
  });

  it('holds the wait open after creating a task until it appears or 10 seconds pass', async () => {
    await poller.createTask('t', {});
    expect(signals.holds).toBe(1);
    await tick(10_000);
    expect(signals.holds).toBe(0);
  });

  it('does nothing while the user is away, and checks on return', async () => {
    signals.present = false;
    await tick(20 * MINUTE);
    expect(get).not.toHaveBeenCalled();
    expect(checks()).toBe(1);

    signals.present = true;
    signals.dispatchEvent(new Event('return'));
    expect(checks()).toBe(2);
    await tick(5 * MINUTE);
    expect(get).toHaveBeenCalledTimes(1);
  });

  it('polls as before while signals are unavailable', async () => {
    tasks = [task('Running')];
    signals.listener!();
    await tick();
    get.mockClear();

    signals.available = false;
    signals.dispatchEvent(new Event('availability'));
    await tick(3_000);
    expect(get).toHaveBeenCalledTimes(3);
  });

  it('ignores a client with signals off, and polls at the normal intervals', async () => {
    poller.stop();
    get.mockClear();
    signals = new FakeSignals();
    signals.enabled = false;
    signals.available = false;
    signals.present = false; // must not matter
    poller = new TaskPoller({ api: { get, post } as unknown as ApiClient, signals: signals as unknown as SignalClient });
    expect(signals.listener).toBeNull();

    await tick(MINUTE);
    expect(get).toHaveBeenCalledTimes(2); // every 30 seconds

    tasks = [task('Running')];
    await tick(30_000);
    get.mockClear();
    await tick(3_000);
    expect(get).toHaveBeenCalledTimes(3); // every second while a task runs
    expect(signals.holds).toBe(0);
  });

  it('falls back to polling when the server answers 503 to every wait', async () => {
    poller.stop();
    let reads = 0;
    let waits = 0;
    const api = new ApiClient({
      baseUrl: '/api',
      fetch: vi.fn(async (url: string) => {
        if (url.includes('signals/wait')) {
          waits++;
          return new Response(JSON.stringify({ error: 'signals_unavailable' }), { status: 503 });
        }
        if (url.endsWith('/tasks')) reads++;
        return new Response('[]');
      }) as any,
    });
    const real = new SignalClient({ api, enabled: true });
    poller = new TaskPoller({ api, signals: real });

    await tick(10_000);
    expect(real.available).toBe(false);
    const before = { reads, waits };
    await tick(MINUTE);
    expect(reads - before.reads).toBe(2); // every 30 seconds, not every 5 minutes
    expect(waits - before.waits).toBeLessThan(10); // backed off
    real.dispose();
  });

  it('stop ends the subscription and the hold', async () => {
    tasks = [task('Running')];
    signals.listener!();
    await tick();
    poller.stop();
    expect(signals.listener).toBeNull();
    expect(signals.holds).toBe(0);
  });
});
```

### 3. Angular

`injection-tokens.ts`: add `PlatformSignals` to the type import, and:

```ts
/** Tells the app that something changed on the server. Components use onServerSignal() instead. */
export const SIGNAL_CLIENT = new InjectionToken<PlatformSignals>('SIGNAL_CLIENT');
```

`provide-app-platform.ts`: import `SIGNAL_CLIENT`, and after the `TASK_POLLER` provider:

```ts
    {
      provide: SIGNAL_CLIENT,
      useFactory: () => requireClient().signals,
    },
```

`on-server-signal.ts` (new). The name avoids confusion with Angular's own signals:

```ts
import { DestroyRef, inject } from '@angular/core';
import { SIGNAL_CLIENT } from './injection-tokens';

/**
 * Calls the listener when the topic changed on the server: once shortly after subscribing, then after
 * every change, and when the user returns to the tab. Load your data in it. Call this in a constructor or
 * field initializer; the subscription ends with the component. The topic must be registered in the
 * back-end (AddSignalTopic).
 * Throws when the app has signals off (signals:enabled in the back-end).
 */
export function onServerSignal(topic: string, listener: () => void): void {
  const stop = inject(SIGNAL_CLIENT).subscribe(topic, listener);
  inject(DestroyRef).onDestroy(stop);
}
```

`src/public-api.ts`: add `export * from './lib/on-server-signal';`.

`on-server-signal.spec.ts` (new):

```ts
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { describe, expect, it, vi } from 'vitest';
import { SIGNAL_CLIENT } from './injection-tokens';
import { onServerSignal } from './on-server-signal';

describe('onServerSignal', () => {
  it('subscribes with the component and unsubscribes when it is destroyed', () => {
    const listeners = new Map<string, () => void>();
    const client = {
      subscribe: (topic: string, listener: () => void) => {
        listeners.set(topic, listener);
        return () => void listeners.delete(topic);
      },
      hold: () => () => {},
    };
    const load = vi.fn();

    @Component({ selector: 'test-notes', standalone: true, template: '' })
    class NotesComponent {
      constructor() {
        onServerSignal('notes', load);
      }
    }

    TestBed.configureTestingModule({ providers: [{ provide: SIGNAL_CLIENT, useValue: client }] });
    const fixture = TestBed.createComponent(NotesComponent);

    listeners.get('notes')!();
    expect(load).toHaveBeenCalledTimes(1);

    fixture.destroy();
    expect(listeners.size).toBe(0);
  });
});
```

### 4. React

`clients/app-client-react/src/hooks.ts`: add `useRef` to the React import, and after `useBackgroundTasks`:

```tsx
/**
 * Calls onChange when the topic changed on the server: once shortly after mounting, then after every
 * change, and when the user returns to the tab. Load your data in it. The topic must be registered in
 * the back-end (AddSignalTopic).
 * Throws when the app has signals off (signals:enabled in the back-end).
 */
export function useSignal(topic: string, onChange: () => void): void {
  const { signals } = usePlatformContext();
  // The latest callback, so that a new function on every render does not subscribe again.
  const latest = useRef(onChange);
  useEffect(() => {
    latest.current = onChange;
  });
  useEffect(() => signals.subscribe(topic, () => latest.current()), [signals, topic]);
}
```

In `src/index.ts`, export `useSignal` after `useBackgroundTasks`. `src/signals.test.tsx` (new):

```tsx
import { describe, it, expect, vi } from 'vitest';
import { render } from '@testing-library/react';
import { PlatformContext } from './context';
import { useSignal } from './hooks';

describe('useSignal', () => {
  function setup() {
    const listeners = new Map<string, () => void>();
    const signals = {
      subscribe: vi.fn((topic: string, listener: () => void) => {
        listeners.set(topic, listener);
        return () => void listeners.delete(topic);
      }),
    };
    function Notes({ onChange }: { onChange: () => void }) {
      useSignal('notes', onChange);
      return null;
    }
    const ui = (onChange: () => void) => (
      <PlatformContext.Provider value={{ signals } as any}>
        <Notes onChange={onChange} />
      </PlatformContext.Provider>
    );
    return { listeners, signals, ui };
  }

  it('calls the latest callback without subscribing again, and unsubscribes on unmount', () => {
    const { listeners, signals, ui } = setup();
    const first = vi.fn();
    const second = vi.fn();
    const view = render(ui(first));
    view.rerender(ui(second));

    listeners.get('notes')!();

    expect(first).not.toHaveBeenCalled();
    expect(second).toHaveBeenCalledTimes(1);
    expect(signals.subscribe).toHaveBeenCalledTimes(1);

    view.unmount();
    expect(listeners.size).toBe(0);
  });
});
```

### 5. Documentation

`clients/app-client-angular/README.md`, before "### ConfigService":

````markdown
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
````

and in the list under "### Injection Tokens":

```markdown
- `SIGNAL_CLIENT`: the signal client; components use `onServerSignal()`
```

`clients/app-client-react/README.md`, before "### useApiQuery":

````markdown
### useSignal

```tsx
const { data, refetch } = useApiQuery<Note[]>('notes');
useSignal('notes', () => void refetch());
```

Calls the function when the topic changed on the server. See "Signals" in the README of
`@patrickschop/app-client`.
````

`clients/app-client/README.md`, import list: change the comment of `TaskPoller` to
`// Background tasks: follows signals, polls when they are off or fail`.

## Verify

Run the client block of the standard commands.

**Expected:** the builds succeed; app-client 115 passed (9 new); app-client-angular 57 (1 new);
app-client-react 25 (1 new). Then the apps that use the libraries:

```bash
(cd apps/Management/WebApp && npm test 2>&1 | grep "Tests ") & (cd starters/angular && npm test 2>&1 | grep "Tests ") & wait   # all passed
(cd apps/Management/WebApp && npm run build 2>&1 | tail -3)    # no errors
```

## Done when

- [ ] `reads again when a signal arrives during a read` passes: a running read never swallows a signal.
- [ ] `ignores a client with signals off, and polls at the normal intervals` and `falls back to polling when the
      server answers 503 to every wait` pass.
- [ ] CI is green.

## Commit

```
P08: the task list follows signals; onServerSignal for Angular and useSignal for React
```
