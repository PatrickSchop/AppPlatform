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

  it('asks again after 5 seconds while a task is queued', async () => {
    tasks = [task('New')];
    signals.listener!();
    await tick();
    expect(checks()).toBe(1);

    await tick(5_000);
    expect(get).toHaveBeenCalledTimes(2);
    expect(checks()).toBe(2);

    tasks = [task('Completed')];
    await tick(5_000);
    expect(get).toHaveBeenCalledTimes(3);
    await tick(MINUTE);
    expect(get).toHaveBeenCalledTimes(3);
    expect(checks()).toBe(2);
  });

  it('does not ask again for a queued task while the user is away or after stop', async () => {
    tasks = [task('New')];
    signals.listener!();
    await tick();
    signals.present = false;
    await tick(MINUTE);
    expect(get).toHaveBeenCalledTimes(1);

    signals.present = true;
    signals.listener!();
    await tick();
    poller.stop();
    await tick(MINUTE);
    expect(get).toHaveBeenCalledTimes(2);
  });
});
