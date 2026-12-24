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
