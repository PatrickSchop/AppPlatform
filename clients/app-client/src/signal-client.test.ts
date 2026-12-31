import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiClient } from './api-client.js';
import { SignalClient } from './signal-client.js';

const MINUTE = 60_000;
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });

/** A long-polling server: every request stays open until the test answers it or the client aborts it. */
function server() {
  const requests: Array<{
    path: string;
    topics: string[];
    headers: Headers;
    aborted: boolean;
    answer: (r: Response) => void;
    fail: () => void;
  }> = [];
  const fetch = vi.fn((url: string, init: RequestInit) => new Promise<Response>((resolve, reject) => {
    const parsed = new URL(url, 'http://x');
    const topics = parsed.searchParams.getAll('topic');
    const request = {
      path: parsed.pathname,
      topics,
      headers: new Headers(init.headers),
      aborted: false,
      answer: resolve,
      fail: () => reject(new TypeError('network')),
    };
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

  it.each([
    ['503', 503, { error: 'signals_unavailable' }],
    ['404, signals are off', 404, { error: 'signals_disabled' }],
  ])('calls a listener once when waiting fails: %s', async (_, status, body) => {
    vi.spyOn(Math, 'random').mockReturnValue(1);
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick();
    s.last().answer(json(body, status));
    await tick();
    expect(listener).toHaveBeenCalledTimes(1);

    await tick(1_000);
    s.last().answer(json(body, status));
    await tick();
    expect(listener).toHaveBeenCalledTimes(1);
  });

  it('calls a listener again after reset when waiting still fails', async () => {
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick();
    s.last().fail();
    await tick();
    client.reset();
    await tick();
    s.last().fail();
    await tick();
    expect(listener).toHaveBeenCalledTimes(2);
  });

  it.each([401, 403, 409])('does not call a listener when the wait is refused with %i', async status => {
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick();
    s.last().answer(json({ error: 'refused' }, status));
    await tick();
    expect(listener).not.toHaveBeenCalled();
  });

  it('goes on after a 404 that does not say that signals are off', async () => {
    vi.spyOn(Math, 'random').mockReturnValue(1);
    const s = make();
    client.subscribe('notes', () => {});
    await tick();
    s.last().answer(json({ error: 'not_found' }, 404));
    await tick(999);
    expect(s.requests).toHaveLength(1);
    expect(client.available).toBe(true);
    await tick(1);
    expect(s.requests).toHaveLength(2);
  });

  it('waits on the signed-in endpoint, and on the anonymous one when asked', async () => {
    const s = make();
    client.subscribe('game', () => {});
    await tick();
    expect(s.last().path).toBe('/api/signals/wait');
    expect(s.last().topics).toEqual(['game:']);
    client.dispose();

    const anonymous = make({ anonymous: true });
    client.subscribe('game', () => {});
    await tick();
    expect(anonymous.last().path).toBe('/api/signals/anonymous/wait');
    expect(anonymous.last().topics).toEqual(['game:']);
  });

  it('sends the headers of every subscription on one request', async () => {
    const s = make();
    client.subscribe('game', () => {}, { headers: () => ({ 'X-Player-Token': 'a' }) });
    client.subscribe('notes', () => {});
    await tick();
    expect(s.requests).toHaveLength(1);
    expect(s.last().topics).toEqual(['game:', 'notes:']);
    expect(s.last().headers.get('X-Player-Token')).toBe('a');
  });

  it('reads the headers again for every request', async () => {
    let token = 'a';
    const s = make();
    client.subscribe('game', () => {}, { headers: () => ({ 'X-Player-Token': token }) });
    await tick();
    expect(s.last().headers.get('X-Player-Token')).toBe('a');

    token = 'b';
    s.last().answer(changed({ game: 'v1' }));
    await tick(250);
    expect(s.last().headers.get('X-Player-Token')).toBe('b');
  });

  it('lets the last header of a name win, also when the names differ in case', async () => {
    const s = make();
    client.subscribe('game', () => {}, { headers: () => ({ 'X-One': '1' }) });
    client.subscribe('notes', () => {}, { headers: () => ({ 'x-one': '2', 'X-Two': '2' }) });
    await tick();
    expect(s.last().headers.get('X-One')).toBe('2');
    expect(s.last().headers.get('X-Two')).toBe('2');
  });

  it('leaves out the headers of a subscription that fails, and keeps the others', async () => {
    const error = vi.spyOn(console, 'error').mockImplementation(() => {});
    const s = make();
    client.subscribe('game', () => {}, {
      headers: () => {
        throw new Error('no token');
      },
    });
    client.subscribe('notes', () => {}, { headers: () => ({ 'X-Two': '2' }) });
    await tick();
    expect(s.last().headers.get('X-Two')).toBe('2');
    expect(s.last().headers.get('X-One')).toBeNull();
    expect(error).toHaveBeenCalledTimes(1);
    expect(String(error.mock.calls[0][0])).toContain('game');
  });

  it('forgets the headers when the subscription goes', async () => {
    const s = make();
    const off = client.subscribe('game', () => {}, { headers: () => ({ 'X-Player-Token': 'a' }) });
    client.subscribe('notes', () => {});
    await tick();
    expect(s.last().headers.get('X-Player-Token')).toBe('a');

    off();
    await tick();
    expect(s.last().topics).toEqual(['notes:']);
    expect(s.last().headers.get('X-Player-Token')).toBeNull();
  });

  it('counts keepAlive as activity, so the idle time starts again', async () => {
    const s = make({ idleAfterMs: 60 * MINUTE });
    client.subscribe('notes', () => {});
    await tick();
    await tick(50 * MINUTE);
    expect(client.present).toBe(true);

    client.keepAlive();
    await tick(50 * MINUTE);
    expect(client.present).toBe(true);

    await tick(10 * MINUTE);
    expect(client.present).toBe(false);
    expect(s.last().aborted).toBe(true);
  });

  it('lets a listener keep the client alive without an endless loop', async () => {
    const s = make();
    const listener = vi.fn(() => {
      client.keepAlive();
    });
    client.hold();
    client.subscribe('notes', listener);
    await tick();
    await tick(6 * MINUTE);
    expect(client.present).toBe(false);

    s.last().answer(changed({ notes: 'v1' }));
    await tick();
    expect(client.present).toBe(true);
    expect(listener.mock.calls.length).toBeGreaterThan(0);
    expect(listener.mock.calls.length).toBeLessThanOrEqual(2);
  });

  it('does not wake up a hidden tab with keepAlive', async () => {
    const s = make();
    const returned = vi.fn();
    client.addEventListener('return', returned);
    setHidden(true);
    client.keepAlive();
    await tick();
    expect(client.present).toBe(false);
    expect(s.requests).toHaveLength(0);
    expect(returned).not.toHaveBeenCalled();
  });

  it('does nothing when keepAlive is called while signals are off', async () => {
    const s = make({ enabled: false });
    const returned = vi.fn();
    client.addEventListener('return', returned);
    client.keepAlive();
    setHidden(true);
    setHidden(false);
    await tick();
    expect(returned).not.toHaveBeenCalled();
    expect(s.requests).toHaveLength(0);
  });

  it('does nothing when keepAlive is called after dispose', async () => {
    const s = make();
    client.subscribe('notes', () => {});
    await tick();
    const returned = vi.fn();
    client.addEventListener('return', returned);
    client.dispose();
    client.keepAlive();
    setHidden(true);
    setHidden(false);
    await tick();
    expect(returned).not.toHaveBeenCalled();
    expect(s.requests).toHaveLength(1);
  });

  it('stops waiting for a topic that the server refuses, and calls its listener once', async () => {
    const s = make();
    const game = vi.fn();
    const notes = vi.fn();
    client.subscribe('game', game);
    client.subscribe('notes', notes);
    await tick();
    s.last().answer(changed({ notes: 'v1' }));
    await tick(250);
    game.mockClear();
    notes.mockClear();

    s.last().answer(json({ error: 'forbidden', topics: ['game'] }, 403));
    await tick();
    expect(game).toHaveBeenCalledTimes(1);
    expect(notes).not.toHaveBeenCalled();
    expect(client.available).toBe(true);

    await tick(1_000);
    expect(s.last().topics).toEqual(['notes:v1']);
  });

  it('does not ask again for a refused topic, not even after activity', async () => {
    const s = make();
    const game = vi.fn();
    client.subscribe('game', game);
    await tick();
    s.last().answer(json({ error: 'forbidden', topics: ['game'] }, 403));
    await tick(1_000);
    const before = s.requests.length;

    window.dispatchEvent(new Event('keydown'));
    await tick(10 * MINUTE);
    expect(s.requests).toHaveLength(before);
    expect(game).toHaveBeenCalledTimes(1);
  });

  it('asks for a refused topic again after a new subscription', async () => {
    const s = make();
    client.subscribe('game', () => {});
    await tick();
    s.last().answer(json({ error: 'forbidden', topics: ['game'] }, 403));
    await tick(1_000);
    expect(s.requests).toHaveLength(1);

    client.subscribe('game', () => {});
    await tick();
    expect(s.last().topics).toEqual(['game:']);
  });

  it('asks for a refused topic again after a reset', async () => {
    const s = make();
    client.subscribe('game', () => {});
    await tick();
    s.last().answer(json({ error: 'forbidden', topics: ['game'] }, 403));
    await tick(1_000);
    expect(s.requests).toHaveLength(1);

    client.reset();
    await tick();
    expect(s.last().topics).toEqual(['game:']);
  });

  it('does not make a tight loop when a listener subscribes again at once', async () => {
    const s = make();
    let off = (): void => {};
    const listener = vi.fn(() => {
      off();
      off = client.subscribe('game', listener);
    });
    off = client.subscribe('game', listener);
    await tick();

    for (let i = 0; i < 10; i++) {
      s.last().answer(json({ error: 'forbidden', topics: ['game'] }, 403));
      await tick(1_000);
      await tick();
    }
    expect(s.requests.length).toBeLessThanOrEqual(11);
  });

  it.each([
    ['without topics', { error: 'forbidden' }],
    ['about a topic that nobody subscribed to', { error: 'forbidden', topics: ['other'] }],
  ])('does not call a listener when the refusal is %s', async (_, body) => {
    vi.spyOn(Math, 'random').mockReturnValue(1);
    const s = make();
    const listener = vi.fn();
    client.subscribe('notes', listener);
    await tick();
    s.last().answer(json(body, 403));
    await tick();
    expect(listener).not.toHaveBeenCalled();

    await tick(999);
    expect(s.requests).toHaveLength(1);
    await tick(1);
    expect(s.requests).toHaveLength(2);
  });
});
