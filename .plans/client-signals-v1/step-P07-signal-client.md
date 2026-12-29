# Step P07: `SignalClient` in `app-client`

**Depends on:** P06.
**Container plan:** D3, D8, A4.
**Start patch:** `runs/P07/start.patch`, the tested code of this step. Apply it, then complete and test it; do not type the
code below again. It covers `clients/app-client/src`. `clients/app-client/README.md` (task 5) is not in it.
**Planner:** not needed.
**Approval needed:** no.

## Goal

Front-ends can subscribe to a topic. One request waits for all topics, and only while the tab is visible and
the user was active in the last 5 minutes, or while someone holds it open (P08: a running task). When the
user returns, every listener is called at once. Errors, such as the 503 of an unreachable table, back off up to a
minute; after three in a row `available` is false until a wait succeeds. `createPlatformClient()` returns the
client as `signals`.

The client is on only when `/configuration.json` says `signals.enabled: true`; a missing value means off (D8).
When it is off, `subscribe()` throws an error that names the setting, and nothing calls the wait endpoint.

## Risks

None.

## Files

| File | Change |
|---|---|
| `clients/app-client/src/contracts.ts` | `PlatformSignals` |
| `clients/app-client/src/config.ts` | `signals` in `AppConfig` |
| `clients/app-client/src/signal-client.ts`, `signal-client.test.ts` | new |
| `clients/app-client/src/index.ts` | export it; create it in `createPlatformClient` |
| `clients/app-client/src/platform-client.test.ts` | three tests; clean-up |
| `clients/app-client/README.md` | a section |

## Tasks

### 1. `clients/app-client/src/contracts.ts`

Add at the end:

```ts
/** What apps use of the signal client. */
export interface PlatformSignals {
  /**
   * Calls the listener when the topic changed, and once shortly after subscribing. Returns the unsubscribe
   * function. Throws when the app has signals off.
   */
  subscribe(topic: string, listener: () => void): () => void;
  /** Keeps waiting while the user is away. Returns the release function. */
  hold(): () => void;
}
```

In `clients/app-client/src/config.ts`, in `AppConfig`, before the comment of `title`:

```ts
  /** Whether the server uses signals. Missing means off. */
  signals?: { enabled?: boolean };
```

### 2. `clients/app-client/src/signal-client.ts` (new)

```ts
import { ApiError } from './api-client.js';
import type { PlatformApi, PlatformSignals } from './contracts.js';

export interface SignalClientOptions {
  api: PlatformApi;
  /** `signals.enabled` of /configuration.json. When false, nothing is sent and subscribe() throws. */
  enabled: boolean;
  /** False while a wait cannot succeed: nobody signed in, or no tenant selected. */
  canWait?: () => boolean;
  /** Stop waiting this long after the user's last activity. Default 5 minutes. */
  idleAfterMs?: number;
}

interface WaitResponse {
  topics?: Record<string, string>;
}

const ACTIVITY_EVENTS = ['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart'] as const;
/** Longer than any server-side wait: ends a request whose connection died, for example after sleep. */
const REQUEST_TIMEOUT_MS = 75_000;
/** Several quick changes become one signal. */
const AFTER_CHANGE_MS = 250;
/** An empty answer should take long. When it does not, do not hammer the server. */
const AFTER_EMPTY_MS = 1_000;
const MAX_BACKOFF_MS = 60_000;
/** After this many failures in a row, callers should fall back to polling. */
const FAILURES_UNTIL_UNAVAILABLE = 3;

/**
 * Tells the app that something changed on the server. One long-polling request covers all topics. It
 * waits only while the tab is visible and the user was active recently, or while someone holds it open.
 *
 * Events: `return` when the user comes back after being away; `availability` when {@link available} changes.
 */
export class SignalClient extends EventTarget implements PlatformSignals {
  /** Whether the app uses signals. Fixed for the life of the page. */
  readonly enabled: boolean;
  private readonly api: PlatformApi;
  private readonly canWait: () => boolean;
  private readonly idleAfterMs: number;

  private readonly listeners = new Map<string, Set<() => void>>();
  private readonly versions = new Map<string, string>();
  private readonly refused = new Set<string>();

  private holds = 0;
  private lastActivityAt = Date.now();
  private _present: boolean;
  private idleTimer: ReturnType<typeof setTimeout> | null = null;

  private looping = false;
  private request: AbortController | null = null;
  private wake: (() => void) | null = null;
  private failures = 0;
  private supported = true;
  private disposed = false;

  constructor(options: SignalClientOptions) {
    super();
    this.api = options.api;
    this.enabled = options.enabled;
    this.canWait = options.canWait ?? (() => true);
    this.idleAfterMs = options.idleAfterMs ?? 5 * 60_000;
    this._present = !document.hidden;
    if (!this.enabled) return;

    document.addEventListener('visibilitychange', this.onVisibilityChange);
    for (const name of ACTIVITY_EVENTS) {
      window.addEventListener(name, this.onActivity, { passive: true });
    }
    this.watchIdle();
  }

  /** The tab is visible and the user was active recently. */
  get present(): boolean {
    return this._present;
  }

  /** False when signals are off or the server keeps failing. Poll instead, until `availability` fires. */
  get available(): boolean {
    return this.enabled && this.supported && this.failures < FAILURES_UNTIL_UNAVAILABLE;
  }

  /**
   * Calls the listener when the topic changed: once shortly after subscribing, then after every change,
   * and when the user returns. Read the data in it. Returns the function that unsubscribes.
   * Throws when signals are off: a page that relies on them would otherwise silently never update.
   */
  subscribe(topic: string, listener: () => void): () => void {
    if (!this.enabled) {
      throw new Error(
        `Cannot subscribe to signal topic '${topic}': signals are off. Set signals:enabled to true in the back-end; see docs/signals.md.`);
    }
    // Its own function, so subscribing the same listener twice gives two subscriptions.
    const entry = () => listener();
    let entries = this.listeners.get(topic);
    if (!entries) {
      entries = new Set();
      this.listeners.set(topic, entries);
    }
    entries.add(entry);
    // Without a known version the server answers at once, which calls the listener the first time.
    this.versions.delete(topic);
    this.restart();

    return () => {
      const current = this.listeners.get(topic);
      if (!current?.delete(entry) || current.size > 0) return;
      this.listeners.delete(topic);
      this.versions.delete(topic);
      this.restart();
    };
  }

  /** Keeps waiting while the user is away, for example while a task runs. Returns the release function. */
  hold(): () => void {
    let held = true;
    this.holds++;
    this.sync();
    return () => {
      if (!held) return;
      held = false;
      this.holds--;
      this.sync();
    };
  }

  /** Forgets all versions and starts again. Call it when the tenant changes. */
  reset(): void {
    this.versions.clear();
    this.restart();
  }

  /** Ends the wait and removes the event handlers. The client cannot be used after this. */
  dispose(): void {
    this.disposed = true;
    document.removeEventListener('visibilitychange', this.onVisibilityChange);
    for (const name of ACTIVITY_EVENTS) {
      window.removeEventListener(name, this.onActivity);
    }
    if (this.idleTimer !== null) clearTimeout(this.idleTimer);
    this.restart();
  }

  private readonly onVisibilityChange = (): void => {
    if (!document.hidden) this.lastActivityAt = Date.now();
    this.updatePresence();
  };

  private readonly onActivity = (): void => {
    this.lastActivityAt = Date.now();
    if (!this._present) {
      this.updatePresence();
    } else if (!this.looping) {
      this.sync(); // canWait may have become true, for example after signing in
    }
  };

  private updatePresence(): void {
    const present = !document.hidden && Date.now() - this.lastActivityAt < this.idleAfterMs;
    const returned = present && !this._present;
    this._present = present;
    this.watchIdle();
    if (returned) {
      for (const topic of [...this.listeners.keys()]) this.notify(topic);
      this.dispatchEvent(new Event('return'));
      this.wake?.();
    }
    this.sync();
  }

  private watchIdle(): void {
    if (this.idleTimer !== null) clearTimeout(this.idleTimer);
    this.idleTimer = null;
    if (!this._present) return;
    // Activity only stores the time; when the timer ends too early, it is set again for the rest.
    const rest = this.lastActivityAt + this.idleAfterMs - Date.now();
    this.idleTimer = setTimeout(() => this.updatePresence(), Math.max(rest, 0));
  }

  private topics(): string[] {
    return [...this.listeners.keys()].filter(topic => !this.refused.has(topic));
  }

  private shouldWait(): boolean {
    return this.enabled && !this.disposed && this.supported && (this._present || this.holds > 0)
      && this.topics().length > 0 && this.canWait();
  }

  /** The question changed: end the current request, so the loop asks the new one. */
  private restart(): void {
    this.request?.abort();
    this.wake?.();
    this.sync();
  }

  private sync(): void {
    if (!this.shouldWait()) {
      this.request?.abort();
    } else if (!this.looping) {
      this.looping = true;
      void this.loop().finally(() => {
        this.looping = false;
        this.sync(); // something may have changed while the loop was ending
      });
    }
  }

  private async loop(): Promise<void> {
    // Lets the subscriptions made in the same tick share the first request.
    await Promise.resolve();
    while (this.shouldWait()) {
      const pauseMs = await this.waitOnce();
      if (pauseMs > 0) await this.sleep(pauseMs);
    }
  }

  /** One request. Returns how long to pause before the next one. */
  private async waitOnce(): Promise<number> {
    const query = this.topics()
      .map(topic => `topic=${encodeURIComponent(`${topic}:${this.versions.get(topic) ?? ''}`)}`)
      .join('&');
    const request = new AbortController();
    this.request = request;
    const timeout = setTimeout(() => request.abort(), REQUEST_TIMEOUT_MS);
    const startedAt = Date.now();

    try {
      const response = await this.api.get<WaitResponse | undefined>(`signals/wait?${query}`, { signal: request.signal });
      // An answer to the old question, for example of the previous tenant.
      if (request.signal.aborted) return 0;
      this.setHealth(true, 0);

      const changed = Object.entries(response?.topics ?? {});
      for (const [topic, version] of changed) {
        this.versions.set(topic, version);
        this.notify(topic);
      }
      if (changed.length > 0) return AFTER_CHANGE_MS;
      return Date.now() - startedAt < AFTER_EMPTY_MS ? AFTER_EMPTY_MS : 0;
    } catch (error) {
      if (request.signal.aborted) return 0;
      return this.handleError(error);
    } finally {
      clearTimeout(timeout);
      if (this.request === request) this.request = null;
    }
  }

  private handleError(error: unknown): number {
    if (error instanceof ApiError && error.status === 404) {
      this.setHealth(false, this.failures); // signals were turned off after this page loaded
      return 0;
    }
    if (error instanceof ApiError && error.code === 'unknown_topic') {
      const refused = ((error.body as { topics?: string[] }).topics ?? []).filter(topic => this.listeners.has(topic));
      if (refused.length > 0) {
        refused.forEach(topic => this.refused.add(topic));
        console.warn(`The server does not know these signal topics: ${refused.join(', ')}`);
        return 0;
      }
    }
    this.setHealth(true, this.failures + 1);
    // Half fixed, half random, so that clients do not all return at the same moment.
    const backoff = Math.min(1_000 * 2 ** (this.failures - 1), MAX_BACKOFF_MS);
    return backoff / 2 + Math.random() * (backoff / 2);
  }

  private setHealth(supported: boolean, failures: number): void {
    const before = this.available;
    this.supported = supported;
    this.failures = failures;
    if (this.available !== before) this.dispatchEvent(new Event('availability'));
  }

  private notify(topic: string): void {
    for (const listener of [...(this.listeners.get(topic) ?? [])]) {
      try {
        listener();
      } catch (error) {
        console.error(`A listener of signal topic '${topic}' failed`, error);
      }
    }
  }

  private sleep(ms: number): Promise<void> {
    return new Promise(resolve => {
      const done = () => {
        clearTimeout(timer);
        this.wake = null;
        resolve();
      };
      const timer = setTimeout(done, ms);
      this.wake = done;
    });
  }
}
```

### 3. `clients/app-client/src/index.ts`

```diff
--- clients/app-client/src/index.ts
+++ clients/app-client/src/index.ts
@@ -2,7 +2,8 @@
 export { ApiClient, ApiError, type ApiClientOptions } from './api-client.js';
 export { TaskPoller, type BackgroundTask, type TaskPollerOptions } from './task-poller.js';
 export { AuthClient, type AuthClientOptions, type AccountInfo } from './auth-client.js';
-export type { PlatformApi, PlatformAuth, AccountClaims } from './contracts.js';
+export { SignalClient, type SignalClientOptions } from './signal-client.js';
+export type { PlatformApi, PlatformAuth, PlatformSignals, AccountClaims } from './contracts.js';
 export {
   TenantSession,
   type TenantInfo,
@@ -24,6 +25,7 @@
 import { ApiClient } from './api-client.js';
 import { TaskPoller } from './task-poller.js';
 import { AuthClient } from './auth-client.js';
+import { SignalClient } from './signal-client.js';
 import { TenantSession } from './tenant-session.js';

 /**
@@ -36,6 +38,7 @@
   auth: AuthClient | null;
   api: ApiClient;
   tasks: TaskPoller;
+  signals: SignalClient;
   tenant: TenantSession | null;
 }> {
   const config = await loadConfig(options?.configUrl);
@@ -75,6 +78,11 @@

   // Polling waits for a selected tenant, or it would poll into 409s.
   const signedIn = () => !auth || auth.isSignedIn();
+  const signals = new SignalClient({
+    api,
+    enabled: config.signals?.enabled === true,
+    canWait: () => signedIn() && (!tenancy || tenant?.state.status === 'selected'),
+  });
   const tasks = new TaskPoller({ api, autoStart: !tenancy, canCheck: signedIn });

   if (tenancy) {
@@ -88,6 +96,7 @@

     // Task lists are per tenant: follow the selection.
     tenant.addEventListener('change', () => {
+      signals.reset(); // versions belong to a tenant
       if (tenant!.state.status === 'selected') {
         tasks.start();
         void tasks.refresh();
@@ -102,5 +111,5 @@
     }
   }

-  return { config, auth, api, tasks, tenant };
+  return { config, auth, api, tasks, signals, tenant };
 }
```

### 4. Tests

`clients/app-client/src/signal-client.test.ts` (new):

```ts
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiClient } from './api-client.js';
import { SignalClient } from './signal-client.js';

const MINUTE = 60_000;
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });

/** A long-polling server: every request stays open until the test answers it or the client aborts it. */
function server() {
  const requests: Array<{ topics: string[]; aborted: boolean; answer: (r: Response) => void; fail: () => void }> = [];
  const fetch = vi.fn((url: string, init: RequestInit) => new Promise<Response>((resolve, reject) => {
    const topics = new URL(url, 'http://x').searchParams.getAll('topic');
    const request = { topics, aborted: false, answer: resolve, fail: () => reject(new TypeError('network')) };
    init.signal!.addEventListener('abort', () => {
      request.aborted = true;
      reject(new DOMException('aborted', 'AbortError'));
    });
    requests.push(request);
  }));
  const api = new ApiClient({ baseUrl: '/api', fetch: fetch as any });
  return { api, requests, last: () => requests[requests.length - 1] };
}

function setHidden(hidden: boolean): void {
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
  document.dispatchEvent(new Event('visibilitychange'));
}

const tick = (ms = 0) => vi.advanceTimersByTimeAsync(ms);
const changed = (topics: Record<string, string>) => json({ topics });
const nothing = () => new Response(null, { status: 204 });

describe('SignalClient', () => {
  let client: SignalClient;
  const make = (options: Partial<ConstructorParameters<typeof SignalClient>[0]> = {}) => {
    const s = server();
    client = new SignalClient({ api: s.api, enabled: true, ...options });
    return s;
  };

  beforeEach(() => {
    vi.useFakeTimers();
    vi.spyOn(console, 'warn').mockImplementation(() => {});
  });
  afterEach(() => {
    client.dispose();
    setHidden(false);
    vi.restoreAllMocks();
    vi.useRealTimers();
  });

  it('asks nothing without a subscription', async () => {
    const s = make();
    await tick(MINUTE);
    expect(s.requests).toHaveLength(0);
  });

  it('holds one request for all topics and sends the last seen versions', async () => {
    const s = make();
    const notes = vi.fn();
    const tasks = vi.fn();
    client.subscribe('notes', notes);
    client.subscribe('tasks', tasks);
    await tick();
    expect(s.requests.map(r => r.topics)).toEqual([['notes:', 'tasks:']]);

    s.last().answer(changed({ notes: 'v1' }));
    await tick(250);

    expect(notes).toHaveBeenCalledTimes(1);
    expect(tasks).not.toHaveBeenCalled();
    expect(s.last().topics).toEqual(['notes:v1', 'tasks:']);
    expect(s.requests.filter(r => !r.aborted)).toHaveLength(2);
  });

  it('asks again right after a long wait without changes', async () => {
    const s = make();
    client.subscribe('notes', () => {});
    await tick(30_000);
    s.last().answer(nothing());
    await tick();
    expect(s.requests).toHaveLength(2);
  });

  it('does not hammer a server that answers empty at once', async () => {
    const s = make();
    client.subscribe('notes', () => {});
    await tick();
    s.last().answer(nothing());
    await tick(999);
    expect(s.requests).toHaveLength(1);
    await tick(1);
    expect(s.requests).toHaveLength(2);
  });

  it('ends the wait when the last subscription goes', async () => {
    const s = make();
    const off = client.subscribe('notes', () => {});
    await tick();
    off();
    await tick(MINUTE);
    expect(s.requests).toHaveLength(1);
    expect(s.last().aborted).toBe(true);
  });

  it('stops while the tab is hidden and refreshes at once on return', async () => {
    const s = make();
    const listener = vi.fn();
    const returned = vi.fn();
    client.addEventListener('return', returned);
    client.subscribe('notes', listener);
    await tick();

    setHidden(true);
    await tick(MINUTE);
    expect(s.requests).toHaveLength(1);
    expect(s.last().aborted).toBe(true);

    setHidden(false);
    expect(listener).toHaveBeenCalledTimes(1);
    expect(returned).toHaveBeenCalledTimes(1);
    await tick();
    expect(s.requests).toHaveLength(2);
  });

  it('stops 5 minutes after the last activity and goes on at the next one', async () => {
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick(4 * MINUTE);
    window.dispatchEvent(new Event('keydown'));
    await tick(4 * MINUTE);
    expect(client.present).toBe(true);

    await tick(MINUTE);
    expect(client.present).toBe(false);
    expect(s.last().aborted).toBe(true);
    const before = s.requests.length;
    await tick(10 * MINUTE);
    expect(s.requests).toHaveLength(before);

    window.dispatchEvent(new Event('pointermove'));
    expect(listener).toHaveBeenCalledTimes(1);
    await tick();
    expect(s.requests).toHaveLength(before + 1);
  });

  it('keeps waiting while held, also when hidden and idle', async () => {
    const s = make();
    client.subscribe('tasks', () => {});
    const release = client.hold();
    await tick();
    setHidden(true);
    await tick();
    expect(s.last().aborted).toBe(false);

    release();
    release(); // releasing twice counts once
    await tick();
    expect(s.last().aborted).toBe(true);
  });

  it.each([
    ['a network error', undefined],
    ['503, the store cannot be reached', { error: 'signals_unavailable' }],
  ])('backs off on %s, reports that it is unavailable, and recovers', async (_, body) => {
    vi.spyOn(Math, 'random').mockReturnValue(1);
    const s = make();
    const availability = vi.fn();
    client.addEventListener('availability', availability);
    client.subscribe('notes', () => {});
    await tick();

    for (const [failures, pause] of [[1, 1_000], [2, 2_000], [3, 4_000]] as const) {
      if (body) s.last().answer(json(body, 503));
      else s.last().fail();
      await tick(pause - 1);
      expect(s.requests).toHaveLength(failures);
      expect(client.available).toBe(failures < 3);
      await tick(1);
      expect(s.requests).toHaveLength(failures + 1);
    }

    s.last().answer(changed({ notes: 'v1' }));
    await tick();
    expect(client.available).toBe(true);
    expect(availability).toHaveBeenCalledTimes(2);
  });

  it('gives up when the server says that signals are off', async () => {
    const s = make();
    client.subscribe('notes', () => {});
    await tick();
    s.last().answer(json({ error: 'signals_disabled' }, 404));
    await tick(10 * MINUTE);
    expect(s.requests).toHaveLength(1);
    expect(client.available).toBe(false);
  });

  it('when signals are off, subscribing throws an error that names the setting, and nothing is sent', async () => {
    const s = make({ enabled: false });
    const returned = vi.fn();
    client.addEventListener('return', returned);

    expect(() => client.subscribe('notes', () => {})).toThrow(/'notes'.*signals:enabled/);
    client.hold();
    setHidden(true);
    setHidden(false);
    await tick(10 * MINUTE);

    expect(client.available).toBe(false);
    expect(returned).not.toHaveBeenCalled();
    expect(s.requests).toHaveLength(0);
  });

  it('drops a refused topic and keeps the others', async () => {
    const s = make();
    client.subscribe('notes', () => {});
    client.subscribe('typo', () => {});
    await tick();
    s.last().answer(json({ error: 'unknown_topic', topics: ['typo'] }, 400));
    await tick();
    expect(s.last().topics).toEqual(['notes:']);
    expect(client.available).toBe(true);
  });

  it('forgets versions and ignores the old answer after reset', async () => {
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick();
    s.last().answer(changed({ notes: 'v1' }));
    await tick(250);
    listener.mockClear();

    client.reset();
    await tick();
    expect(s.last().topics).toEqual(['notes:']);
    expect(listener).not.toHaveBeenCalled();
  });

  it('waits only when canWait allows it, and notices at the next activity', async () => {
    let signedIn = false;
    const s = make({ canWait: () => signedIn });
    client.subscribe('notes', () => {});
    await tick(MINUTE);
    expect(s.requests).toHaveLength(0);

    signedIn = true;
    window.dispatchEvent(new Event('pointerdown'));
    await tick();
    expect(s.requests).toHaveLength(1);
  });
});
```

`clients/app-client/src/platform-client.test.ts`:

```diff
--- clients/app-client/src/platform-client.test.ts
+++ clients/app-client/src/platform-client.test.ts
@@ -51,7 +51,7 @@
 const multi = { api: { root: '/api' }, tenancy: { mode: 'Multi', header: 'X-Tenant-Id' } };
 const registered = (...tenants: unknown[]) => ({ registered: true, displayName: 'P', tenants });

-const created: Array<{ tasks: { stop(): void } }> = [];
+const created: Array<{ tasks: { stop(): void }; signals: { dispose(): void } }> = [];
 const make = async () => {
   const client = await createPlatformClient();
   created.push(client);
@@ -64,7 +64,7 @@
     localStorage.clear();
   });
   afterEach(() => {
-    created.splice(0).forEach(c => c.tasks.stop());
+    created.splice(0).forEach(c => { c.tasks.stop(); c.signals.dispose(); });
     vi.restoreAllMocks();
   });

@@ -120,6 +120,35 @@

     await vi.waitFor(() => expect(server.to('/api/tasks')).toHaveLength(2));
     expect(server.to('/api/tasks')[1].headers.get('X-Tenant-Id')).toBe(B.tenantId);
+  });
+
+  it('waits for signals only with a selected tenant, and asks again for another tenant', async () => {
+    const server = fakeServer({ ...multi, signals: { enabled: true } }, registered(A, B));
+    const { tenant, signals } = await make();
+    const waits = () => server.calls.filter(c => c.url.includes('/api/signals/wait'));
+    signals.subscribe('notes', () => {});
+    await vi.waitFor(() => expect(tenant!.state.status).toBe('selecting'));
+    expect(waits()).toHaveLength(0);
+
+    tenant!.select(A.tenantId);
+    await vi.waitFor(() => expect(waits()).toHaveLength(1));
+    expect(waits()[0].headers.get('X-Tenant-Id')).toBe(A.tenantId);
+
+    tenant!.select(B.tenantId);
+    await vi.waitFor(() => expect(waits()[waits().length - 1].headers.get('X-Tenant-Id')).toBe(B.tenantId));
+  });
+
+  it.each([
+    ['missing', {}],
+    ['false', { signals: { enabled: false } }],
+  ])('has signals off when signals.enabled is %s, and never calls the wait endpoint', async (_, config) => {
+    const server = fakeServer({ ...multi, ...config }, registered(A));
+    const { tenant, signals, tasks } = await make();
+    await vi.waitFor(() => expect(tenant!.state.status).toBe('selected'));
+    await tasks.refresh();
+
+    expect(() => signals.subscribe('notes', () => {})).toThrow(/signals:enabled/);
+    expect(server.calls.filter(c => c.url.includes('/signals/'))).toHaveLength(0);
   });

   it('goes back to the picker when the server says a tenant is required, and stops polling', async () => {
@@ -173,7 +202,7 @@
     localStorage.clear();
   });
   afterEach(() => {
-    created.splice(0).forEach(c => c.tasks.stop());
+    created.splice(0).forEach(c => { c.tasks.stop(); c.signals.dispose(); });
     vi.restoreAllMocks();
   });
```

### 5. `clients/app-client/README.md`

Add to the import list, after `TaskPoller`:

```typescript
  SignalClient,        // Hears within about a second that something changed on the server
```

Add this section before "## Waiting for the database":

````markdown
## Signals

`createPlatformClient()` returns `signals`. Subscribe to a topic that the back-end registered:

```typescript
const stop = signals.subscribe('notes', () => void loadNotes());
```

The listener is called once shortly after subscribing, after every change, and when the user returns to the
tab. A signal carries no data, and several quick changes may arrive as one: read the current data in the
listener.

Signals are off by default. `subscribe()` then throws an error, so that a page never waits for updates that cannot
come. Turn them on in the back-end with `signals:enabled`; `/configuration.json` passes that on to the client.

One request waits for all topics. It stops while the tab is hidden, and 5 minutes after the last activity.
`signals.hold()` keeps it open, for example while a job runs; call the function it returns when the job ends.
````

## Verify

Run the client block of the standard commands.

**Expected:** the builds succeed; app-client 106 passed (18 new); app-client-angular 56; app-client-react 24.

```bash
grep -nE "@ts-ignore|@ts-expect-error|as unknown as|as any\b" clients/app-client/src/signal-client.ts clients/app-client/src/index.ts   # prints nothing
```

## Done when

- [ ] The tests for the hidden tab, 5 idle minutes, hold and back-off pass.
- [ ] The tests for signals off pass: `subscribe` throws, and no request goes to the wait endpoint.
- [ ] CI is green.

## Commit

```
P07: SignalClient waits for topics while the user is there, and refreshes when they return
```
