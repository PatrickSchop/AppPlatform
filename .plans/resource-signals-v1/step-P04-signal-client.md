# Step P04: The signal client sends headers, waits anonymously and handles a refusal

**Depends on:** P03.
**Container plan:** D6, A1 (TypeScript part).
**Delivers:** R8 (client).
**Approval needed:** no.
**Planner:** not needed.
**Start patch:** none.

## Goal

The server can now serve resource topics (P02, P03), but the client cannot use them: it has no way to send the header by
which the app's resolver recognises a player, it only knows the signed-in endpoint, and a 403 makes it retry all topics
with back-off. After this step `SignalClient` can do all three, and a page can count its own events as activity. Angular
and React pass the new option on.

## Context

**How the client works.** One `SignalClient` holds one long-polling request for all its topics. It sends
`topic=name:version` for each and waits for an answer: 200 with new versions (it calls the listeners of those topics), 204
(ask again) or an error. It stops when the tab is hidden, or `idleAfterMs` after the user's last input; `hold()` keeps
it open. When the user returns, all listeners are called once.

**What the server answers for resource topics** (made by P03):

- `GET signals/wait` (signed in) and `GET signals/anonymous/wait` (nobody signed in, at most 5 topics), same query, same
  200 and 204.
- 403 `{ "error": "forbidden", "topics": ["game"] }`: the app's resolver refused these topics. The others of the request
  were not refused, but got no answer either.
- 403 `{ "error": "forbidden" }` without `topics`, or another code such as `tenant_forbidden`: the whole request was
  refused. Nothing changes for these.
- 400 `{ "error": "unknown_topic", "topics": [...] }`: as before.

**Why a refusal calls the listener.** A player who was removed from a game gets a 403 on the next wait. The page finds out
because its listener reads the game state and gets the app's own answer.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `clients/app-client/src/signal-client.ts` (all, 312) | the class to change | 1 |
| `clients/app-client/src/contracts.ts:32-41` (`PlatformSignals`) | what apps see of it | 1 |
| `clients/app-client/src/index.ts:1-6` | exports | 1 |
| `clients/app-client/src/signal-client.test.ts` (all, 310) | helpers `server`, `make`, `tick`, `setHidden`; examples | 2 |
| `clients/app-client-angular/src/lib/on-server-signal.ts` (all, 14) and `on-server-signal.spec.ts` (all, 35) | Angular wrapper | 3 |
| `clients/app-client-react/src/hooks.ts:55-69` (`useSignal`) and `signals.test.tsx` (all, 43) | React wrapper | 3 |
| `clients/app-client/README.md:100-117`, `clients/app-client-angular/README.md:50-62`, `clients/app-client-react/README.md:94-103` | sections to extend | 4 |

**Use:**

- `PlatformApi.get<T>(path: string, init?: RequestInit): Promise<T>` (`contracts.ts:5`). `ApiClient` takes `init.headers`
  and then sets `Authorization` (when there is a token), `Content-Type` and the tenant header over them
  (`api-client.ts:77-87`). So a subscription can never replace those; that is intended.
- `ApiError` (`api-client.ts:18-33`): `status`, `body` (parsed JSON) and `code` (the `error` field, or null).
- In `SignalClient`: `notify(topic)` calls the listeners of a topic and records it in `notified`; `restart()` ends the
  current request and asks again; `topics()` is what is asked for; `setHealth(supported, failures)`.

**Project rules that apply here:**

- `app-client` has no framework and no new dependencies. Relative imports end in `.js`.
- Public types and options get a `/** */` comment in plain English.
- The wrappers import only types from `@patrickschop/app-client`, which come from its built `dist`: build before testing.
- `signal-client.ts` and its test use CRLF, the other files LF. Keep what a file has.

## Files

| File | Change |
|---|---|
| `clients/app-client/src/signal-client.ts` | option `anonymous`, `subscribe` with headers, `keepAlive()`, refusal |
| `clients/app-client/src/contracts.ts`, `index.ts` | the same in `PlatformSignals`; export the option type |
| `clients/app-client/src/signal-client.test.ts` | tests |
| `clients/app-client-angular/src/lib/on-server-signal.ts`, `on-server-signal.spec.ts` | option passed on; test |
| `clients/app-client-react/src/hooks.ts`, `signals.test.tsx` | option passed on; tests |
| the three `README.md` files of these packages | the new options |

## Tasks

### 1. `contracts.ts`, `index.ts` and `signal-client.ts`

```typescript
// contracts.ts; exported from index.ts as a type
export interface SignalSubscribeOptions {
  /** Headers for the wait request, for example a player's token. Read again for every request. */
  headers?: () => Record<string, string>;
}

// on PlatformSignals, and implemented by SignalClient
subscribe(topic: string, listener: () => void, options?: SignalSubscribeOptions): () => void;
/** Counts as user activity: the idle time starts again. For example when a game changed. */
keepAlive(): void;

// on SignalClientOptions
/** Wait without signing in. Only for resource topics that allow it; at most 5 topics. Default false. */
anonymous?: boolean;
```

**Endpoint.** With `anonymous: true` the path is `signals/anonymous/wait`, otherwise `signals/wait` as now. The query is the
same.

**Headers.**
- For every request, collect the headers of the subscriptions to the topics in that request, in the order of
  `topics()` and, within a topic, of subscribing. Names are not case-sensitive (use a `Headers` object); for the same
  name the last one counts.
- The function is called again for every request, never stored. Other headers do not restart a running request.
- When the function throws, or gives a value that `Headers` refuses: `console.error` with the topic name and the error, leave
  out the headers of that subscription, and go on. The other subscriptions are not affected.
- A topic that is not asked for (refused, or without subscriptions) adds no headers.

**`keepAlive()`.** Does what an input event does (`onActivity`). It does nothing when signals are off or after
`dispose()`. A hidden tab stays not present; `hold()` is for that. It must be safe to call inside a listener.

**Refusal.** In `handleError`: a 403 with code `forbidden` whose `topics` is an array that names at least one topic with
listeners here:
1. `setHealth(true, 0)`: the server works.
2. Those topics are no longer asked for. Keep them apart from the existing `refused` set, which is for unknown topics and
   stays for the life of the page.
3. Then call the listeners of each of those topics once with `notify`. Listeners of other topics are not called.
4. Return `AFTER_EMPTY_MS`, so that a listener that subscribes again at once does not make a tight loop. The other topics
   go on after that second with the versions they had, so no change is lost.

First 2 for all topics, then 3: a listener can call `subscribe` or `reset`, which must win.

A refused topic is asked for again after a new `subscribe` to that topic, or after `reset()` (all topics). Both already
restart the request. Unsubscribing the last listener forgets the refusal too. Nothing else tries again: not activity, not the
return of the user (which still calls all listeners, as now).

Every other 403, 401 or 409 behaves as now: back-off, and no listener is called.

The class comment and the comment of `subscribe` mention the refusal: "When the server refuses the topic, the listener is
called once and waiting for that topic stops, until it is subscribed again or reset() is called."

### 2. Tests in `signal-client.test.ts`

The helper `server()` also records `path` (the URL without its query) and `headers` (a `Headers` object from
`init.headers`) of each request. Existing tests stay unchanged and pass.

1. No `anonymous` → path `/api/signals/wait`. `anonymous: true` → `/api/signals/anonymous/wait`, with the query `topic=game:`.
2. `subscribe('game', …, { headers: () => ({ 'X-Player-Token': 'a' }) })` and `subscribe('notes', …)` → one request with both
   topics and `X-Player-Token: a`.
3. The function returns `a`, and after the first answer (`changed({ game: 'v1' })`, then 250 ms) `b` → the second request has `b`.
4. Two subscriptions with `{ 'X-One': '1' }` and `{ 'x-one': '2', 'X-Two': '2' }` → `X-One: 2`, `X-Two: 2`.
5. One `headers` function throws, another gives `X-Two: 2` → the request is sent with `X-Two`; `console.error` was called once
   (mock it).
6. The last subscription with headers is removed while `notes` stays → the next request has no `X-Player-Token`.
7. `idleAfterMs` 60 minutes: after 50 minutes `keepAlive()`, 50 minutes later → `present` is true; 10 minutes later → false,
   and the request is aborted.
8. The listener calls `keepAlive()` while the client is held and idle (not present); a change arrives → no endless
   recursion, `present` is true, and the listener was called at most twice for that change.
9. `keepAlive()` in a hidden tab → `present` stays false and no request is sent. With `enabled: false`, and after
   `dispose()` → no `return` event, no request.
10. Topics `game` and `notes`, version of `notes` known (`v1`); answer 403 `{ error: 'forbidden', topics: ['game'] }` → the
    listener of `game` is called once more and that of `notes` not; after 1 s the request asks only `notes:v1`; `available` is true.
11. Only `game`, the same 403 → no further request during 10 minutes, also after a `keydown`.
12. After 11: a new `subscribe('game', …)` → a request with `game:`. Separately, `reset()` → the same.
13. The listener, each time it is called, ends its own subscription to `game` and subscribes itself again; the server always answers this 403 → at most one
    request per second (after 10 s at most 11 requests).
14. 403 `{ error: 'forbidden' }` without `topics`, and 403 naming only a topic that nobody subscribed to → listener not
    called, tries again after back-off (`Math.random` mocked to 1: after 1,000 ms).

### 3. Angular and React

```typescript
export function onServerSignal(topic: string, listener: () => void, options?: SignalSubscribeOptions): void;  // Angular
export function useSignal(topic: string, onChange: () => void, options?: SignalSubscribeOptions): void;       // React
```

- `onServerSignal` passes `options` on unchanged. Test: `headers` given to it is the one that the fake client receives.
- `useSignal` uses the latest `options.headers` of the last render, in the way it already does for `onChange`: a new object on
  every render does not subscribe again. Without `options` no headers are sent. Tests: (a) rerender with a `headers`
  function that returns `b` instead of `a` → `subscribe` was called once, and the function it received now returns `b`;
  (b) without options the received `headers`, if any, returns `{}`.
- Both comments say that the option is for resource topics.

### 4. READMEs

- `app-client/README.md`, section "Signals": a short part "Resource topics and pages without sign-in" with the example below
  and these facts: the headers of all subscriptions go on one request, so use different names for different things; when
  the server refuses the topic (403) the listener runs once and waiting stops until a new `subscribe` or `reset()`; do not
  call those directly in the listener, but after reading the state; `anonymous: true` takes at most 5 topics.
- The Angular and React READMEs: one sentence and one line of code with the option each.

```typescript
const config = await loadConfig();
const api = new ApiClient({ baseUrl: config.api?.root ?? '' });
const signals = new SignalClient({
  api, enabled: config.signals?.enabled === true, anonymous: true, idleAfterMs: 60 * 60_000,
});
signals.subscribe('poll-control', () => { signals.keepAlive(); void load(); },
  { headers: () => ({ 'X-Player-Token': token }) });
```

## Risks

- This step relies on the answers of P03 listed under "Context". If `SignalEndpoints.cs` answers differently, stop and report.
- `keepAlive()` is a new required member of `PlatformSignals`. A test fake in an app that is typed as `PlatformSignals`
  needs it after the upgrade. Accepted (0.5.0 may add API); P05 names it in the documentation.
- Lines can have moved since commit 22e5b6a. Find the named member; if its content differs from what this step describes,
  stop and report.

## Verify

```bash
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular --workspace @patrickschop/app-client-react
npm test --prefix clients --workspace @patrickschop/app-client
npm test --prefix clients --workspace @patrickschop/app-client-angular
npm test --prefix clients --workspace @patrickschop/app-client-react
npm run lint --prefix clients --workspace @patrickschop/app-client
git diff --stat
```

Run `npm ci --prefix clients` first when `clients/node_modules` is missing.

**Expected:**
- the build and lint exit 0;
- all new cases pass, none is skipped, and no existing test disappears (compare with the counts after P03 in the progress
  file);
- `git diff --stat` lists only the files under "Files".

## Done when

- [ ] A subscription can send headers, and they are read again for every request.
- [ ] `anonymous: true` uses `signals/anonymous/wait`; without it the path did not change.
- [ ] A 403 that names topics stops only those topics, calls their listeners once, and does not count as a failure.
- [ ] A new `subscribe` or `reset()` asks for a refused topic again; nothing else does.
- [ ] `keepAlive()` restarts the idle time and is part of `PlatformSignals`.
- [ ] `SignalSubscribeOptions` is exported from `@patrickschop/app-client`, and `onServerSignal` and `useSignal` take it.
- [ ] All tests pass.

## Commit

```
P04: the signal client sends headers, waits without sign-in, and stops waiting for a refused topic
```
