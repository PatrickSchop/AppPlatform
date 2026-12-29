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
  /** Topics whose listeners were called since the last subscription or reset. */
  private readonly notified = new Set<string>();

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
    this.notified.delete(topic);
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
    this.notified.clear();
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
    if (error instanceof ApiError && error.code === 'signals_disabled') {
      this.setHealth(false, this.failures); // signals were turned off after this page loaded
      this.notifyFirst();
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
    // Refused: reading the data would be refused too, and the sign-in or tenant handling is already at work.
    if (!(error instanceof ApiError && [401, 403, 409].includes(error.status))) this.notifyFirst();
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

  /** Waiting fails, but a page that loads its data in the listener must still get its first call. */
  private notifyFirst(): void {
    for (const topic of this.topics()) {
      if (!this.notified.has(topic)) this.notify(topic);
    }
  }

  private notify(topic: string): void {
    this.notified.add(topic);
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
