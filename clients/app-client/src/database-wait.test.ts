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

describe('waitForDatabase', () => {
  // Case 1: database: 'ok' → resolves 'ready' after 1 call; slept is []
  it('case 1: returns ready on first ok response', async () => {
    const api = apiReturning(ok);
    const time = fakeTime();
    const result = await waitForDatabase(api, { now: time.now, sleep: time.sleep });
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(1);
    expect(time.slept).toEqual([]);
  });

  // Case 2: database: 'skipped' → 'ready' after 1 call
  it('case 2: returns ready on skipped response', async () => {
    const skipped: HealthResponse = { status: 'ok', database: 'skipped' };
    const api = apiReturning(skipped);
    const time = fakeTime();
    const result = await waitForDatabase(api, { now: time.now, sleep: time.sleep });
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(1);
  });

  // Case 3: No database field → 'ready'
  it('case 3: returns ready when database field is absent', async () => {
    const noDb: HealthResponse = { status: 'ok' };
    const api = apiReturning(noDb);
    const time = fakeTime();
    const result = await waitForDatabase(api, { now: time.now, sleep: time.sleep });
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(1);
  });

  // Case 4: down, down, ok → 'ready'; get called 3 times; slept equals [1000, 2000]
  it('case 4: retries on unavailable with correct delays', async () => {
    const api = apiReturning(down, down, ok);
    const time = fakeTime();
    const result = await waitForDatabase(api, { now: time.now, sleep: time.sleep });
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(3);
    expect(time.slept).toEqual([1000, 2000]);
  });

  // Case 5: Error, ok → 'ready'; get called 2 times
  it('case 5: retries on network error', async () => {
    const api = apiReturning(new Error('Network failed'), ok);
    const time = fakeTime();
    const result = await waitForDatabase(api, { now: time.now, sleep: time.sleep });
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalledTimes(2);
  });

  // Case 6: Always down, timeoutMs: 10_000 → 'failed'; slept equals [1000, 2000, 5000]
  it('case 6: timeout with correct sleep sequence', async () => {
    const api = apiReturning(down, down, down, down);
    const time = fakeTime();
    const result = await waitForDatabase(api, {
      now: time.now,
      sleep: time.sleep,
      timeoutMs: 10_000,
    });
    expect(result).toBe('failed');
    expect(time.slept).toEqual([1000, 2000, 5000]);
  });

  // Case 7: get is called with path 'health'
  it('case 7: calls api with health path', async () => {
    const api = apiReturning(ok);
    await waitForDatabase(api);
    expect(api.get).toHaveBeenCalledWith('health');
  });

  // Case 8: Already aborted signal → 'failed' and get never called
  it('case 8: returns failed immediately with aborted signal', async () => {
    const controller = new AbortController();
    controller.abort();
    const api = apiReturning(ok);
    const result = await waitForDatabase(api, { signal: controller.signal });
    expect(result).toBe('failed');
    expect(api.get).not.toHaveBeenCalled();
  });

  // Case 9: onAttempt receives (1, null) for failed request and (2, ok) for next
  it('case 9: onAttempt callback receives attempt and health', async () => {
    const api = apiReturning(new Error('Network failed'), ok);
    const time = fakeTime();
    const attempts: Array<[number, HealthResponse | null]> = [];
    await waitForDatabase(api, {
      now: time.now,
      sleep: time.sleep,
      onAttempt: (attempt, health) => {
        attempts.push([attempt, health]);
      },
    });
    expect(attempts).toEqual([
      [1, null],
      [2, ok],
    ]);
  });

  // Case 10: Hidden tab pauses waiting
  it('case 10: pauses while tab is hidden', async () => {
    const api = apiReturning(ok);
    const time = fakeTime();

    Object.defineProperty(document, 'hidden', { configurable: true, value: true });
    const promise = waitForDatabase(api, { now: time.now, sleep: time.sleep });

    // Simulate tab being shown
    await Promise.resolve();
    await Promise.resolve();
    expect(api.get).not.toHaveBeenCalled();

    Object.defineProperty(document, 'hidden', { configurable: true, value: false });
    document.dispatchEvent(new Event('visibilitychange'));

    const result = await promise;
    expect(result).toBe('ready');
    expect(api.get).toHaveBeenCalled();
  });
});

// Case 11: DatabaseStatusStore
describe('DatabaseStatusStore', () => {
  it('case 11a: status starts waiting', () => {
    const api = apiReturning(ok);
    const store = new DatabaseStatusStore(api);
    expect(store.getStatus()).toBe('waiting');
  });

  it('case 11b: after start with ok api status is ready and subscriber called once', async () => {
    const api = apiReturning(ok);
    const time = fakeTime();
    const store = new DatabaseStatusStore(api, { now: time.now, sleep: time.sleep });
    const subscriber = vi.fn();
    store.subscribe(subscriber);

    await store.start();
    expect(store.getStatus()).toBe('ready');
    expect(subscriber).toHaveBeenCalledOnce();
  });

  it('case 11c: start twice makes only one wait', async () => {
    const api = apiReturning(ok);
    const time = fakeTime();
    const store = new DatabaseStatusStore(api, { now: time.now, sleep: time.sleep });

    await store.start();
    await store.start();
    expect(api.get).toHaveBeenCalledTimes(1);
  });

  it('case 11d: with down api and short timeout ends failed', async () => {
    const api = apiReturning(down, down, down, down);
    const time = fakeTime();
    const store = new DatabaseStatusStore(api, {
      now: time.now,
      sleep: time.sleep,
      timeoutMs: 1000,
    });

    await store.start();
    expect(store.getStatus()).toBe('failed');
  });

  it('case 11e: retry after failed with ok api ends ready', async () => {
    const api = apiReturning(down, down, ok);
    const time = fakeTime();
    const store = new DatabaseStatusStore(api, {
      now: time.now,
      sleep: time.sleep,
      timeoutMs: 1000,
    });

    await store.start();
    expect(store.getStatus()).toBe('failed');

    await store.retry();
    expect(store.getStatus()).toBe('ready');
  });
});
