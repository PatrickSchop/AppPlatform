import { ApiError } from './api-client.js';
import type { PlatformApi, PlatformSignals, SignalSubscribeOptions } from './contracts.js';

export interface SignalClientOptions {
  api: PlatformApi;
  /** `signals.enabled` of /configuration.json. When false, nothing is sent and subscribe() throws. */
  enabled: boolean;
  /** False while a wait cannot succeed: nobody signed in, or no tenant selected. */
  canWait?: () => boolean;
  /** Stop waiting this long after the user's last activity. Default 5 minutes. */
  idleAfterMs?: number;
  /** Wait without signing in. Only for resource topics that allow it; at most 5 topics. Default false. */
  anonymous?: boolean;
}

interface WaitResponse {
  topics?: Record<string, string>;
}

/** One subscription: the listener and the headers that go with it. */
interface Subscription {
  listener: () => void;
  headers?: () => Record<string, string>;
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
 * When the server refuses a topic, the listener of that topic is called once and waiting for that topic
 * stops, until it is subscribed again or reset() is called.
 *
 * Events: `return` when the user comes back after being away; `availability` when {@link available} changes.
 */
export class SignalClient extends EventTarget implements PlatformSignals {
  /** Whether the app uses signals. Fixed for the life of the page. */
  readonly enabled: boolean;
  private readonly api: PlatformApi;
  private readonly canWait: () => boolean;
  private readonly idleAfterMs: number;
  private readonly anonymous: boolean;

  private readonly listeners = new Map<string, Set<Subscription>>();
  private readonly versions = new Map<string, string>();
  /** Topics the server does not know. They stay refused for the life of the page. */
  private readonly refused = new Set<string>();
  /** Topics the app's resolver refused. Asked for again after a new subscription or a reset. */
  private readonly refusedByApp = new Set<string>();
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
    this.anonymous = options.anonymous ?? false;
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
   * When the server refuses the topic, the listener is called once and waiting for that topic stops, until it
   * is subscribed again or reset() is called.
   * @param options Headers for the wait request, for example a player's token.
   */
  subscribe(topic: string, listener: () => void, options?: SignalSubscribeOptions): () => void {
    if (!this.enabled) {
      throw new Error(
        `Cannot subscribe to signal topic '${topic}': signals are off. Set signals:enabled to true in the back-end; see docs/signals.md.`);
    }
    // Its own entry, so subscribing the same listener twice gives two subscriptions.
    const entry: Subscription = { listener: () => listener(), headers: options?.headers };
    let entries = this.listeners.get(topic);
    if (!entries) {
      entries = new Set();
      this.listeners.set(topic, entries);
    }
    entries.add(entry);
    // Without a known version the server answers at once, which calls the listener the first time.
    this.versions.delete(topic);
    this.notified.delete(topic);
    // A topic that the app's resolver refused is asked for again after a new subscription.
    this.refusedByApp.delete(topic);
    this.restart();

    return () => {
      const current = this.listeners.get(topic);
      if (!current?.delete(entry) || current.size > 0) return;
      this.listeners.delete(topic);
      this.versions.delete(topic);
      this.refusedByApp.delete(topic);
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

  /**
   * Counts as user activity: the idle time starts again. For example when a game changed.
   * Does nothing when signals are off or after dispose(). A hidden tab stays not present.
   */
  keepAlive(): void {
    if (!this.enabled || this.disposed) return;
    this.lastActivityAt = Date.now();
    if (!this._present) {
      this.updatePresence();
    } else if (!this.looping) {
      this.sync();
    }
  }

  /** Forgets all versions and starts again. Call it when the tenant changes. */
  reset(): void {
    this.versions.clear();
    this.notified.clear();
    this.refusedByApp.clear();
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
    return [...this.listeners.keys()].filter(topic => !this.refused.has(topic) && !this.refusedByApp.has(topic));
  }

  /**
   * The headers of all subscriptions to the topics of this request, in the order of the topics and, within a
   * topic, of subscribing. The functions are called again for every request, never stored.
   */
  private requestHeaders(): Headers {
    const headers = new Headers();
    for (const topic of this.topics()) {
      for (const entry of this.listeners.get(topic) ?? []) {
        if (!entry.headers) continue;
        let own: Headers;
        try {
          own = new Headers(entry.headers());
        } catch (error) {
          // One broken subscription does not stop the others.
          console.error(`The headers of signal topic '${topic}' could not be read`, error);
          continue;
        }
        // The last header of a name counts, also when the names differ in case.
        own.forEach((value, name) => headers.set(name, value));
      }
    }
    return headers;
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
      const path = this.anonymous ? 'signals/anonymous/wait' : 'signals/wait';
      const response = await this.api.get<WaitResponse | undefined>(`${path}?${query}`, {
        signal: request.signal,
        headers: this.requestHeaders(),
      });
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
    if (error instanceof ApiError && error.status === 403 && error.code === 'forbidden') {
      const named = (error.body as { topics?: unknown }).topics;
      if (Array.isArray(named)) {
        const refused = named.filter(
          (topic): topic is string => typeof topic === 'string' && this.listeners.has(topic));
        if (refused.length > 0) {
          // The server works; it is the app's resolver that refused these topics.
          this.setHealth(true, 0);
          // First all of them, then the listeners: a listener may subscribe again or reset, which wins.
          for (const topic of refused) this.refusedByApp.add(topic);
          for (const topic of refused) this.notify(topic);
          // A listener that subscribes again at once must not make a tight loop.
          return AFTER_EMPTY_MS;
        }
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
    for (const entry of [...(this.listeners.get(topic) ?? [])]) {
      try {
        entry.listener();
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
