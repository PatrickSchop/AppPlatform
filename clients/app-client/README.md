# @patrickschop/app-client

Zero-dependency TypeScript SDK for the PS App Platform. Provides configuration loading, authenticated API client, and background task polling.

## Installation

```bash
npm install @patrickschop/app-client @azure/msal-browser
```

Note: `@azure/msal-browser` is an optional peer dependency. Include it if you need authentication, or omit it for public APIs.

## Usage

### Basic setup

```typescript
import { createPlatformClient } from '@patrickschop/app-client';

const { config, auth, api, tasks } = await createPlatformClient();

// Check if authenticated
if (auth?.isSignedIn()) {
  console.log('Signed in as', auth.getAccount()?.name);
}

// Read identity claims (display only — never decode the access token in the browser)
const claims = auth?.getAccountClaims();
console.log('Object id:', claims?.oid, 'Tenant id:', claims?.tid);

// Make an API call
const data = await api.get('/api/data');

// Monitor background tasks
tasks.subscribe((tasks) => {
  console.log('Tasks:', tasks);
});
```

### Account claims

`auth?.getAccountClaims()` returns the object id (`oid`) and tenant id (`tid`) of the signed-in
account, read from the ID token claims that MSAL already validated. The shape is
`{ oid: string | null; tid: string | null }`; both are `null` when there is no active account.

**Display only.** These claims are safe to show in the UI (e.g. "Signed in as user `o` of tenant
`t`"). Never decode access tokens in the browser — they are meant for the API; exposing them would
leak the resource scopes and roles granted to the client. The API receives the access token as a
bearer header, validates it, and returns only the data the client is entitled to see.

### Configuration contract

The backend serves `/configuration.json` with this shape:

```json
{
  "api": { "root": "https://api.example.com" },
  "auth": {
    "tenantId": "common",
    "clientId": "your-spa-client-id",
    "scopes": ["api://api-id/access"]
  },
  "webApp": { /* custom keys for your app */ }
}
```

- Everything under `webApp` is served unauthenticated and custom to your application.
- `clientId` is the **SPA** registration, not the API id.
- Both `tenantId` and `clientId` are public; nothing secret should be under `webApp`.

### API endpoints

The platform expects these endpoints (all but the first require authentication):

| Method | Path | Purpose |
|--------|------|---------|
| `GET` | `/configuration.json` | Configuration (public) |
| `GET` | `/api/tasks` | List background tasks |
| `POST` | `/api/tasks` | Create a background task |
| `POST` | `/api/tasks/check` | Run queued tasks; the client does not wait for the answer |
| `GET` | `/api/tasks/{id}` | Get task details |

### Imports

All exports are framework-agnostic:

```typescript
import {
  loadConfig,          // (url?: string) => Promise<AppConfig>
  resetConfigCache,    // () => void
  ApiClient,           // HTTP client with auth
  ApiError,            // Error subclass with status and body
  TaskPoller,          // Background tasks: follows signals, polls when they are off or fail
  SignalClient,        // Hears within about a second that something changed on the server
  AuthClient,          // MSAL wrapper
  createPlatformClient, // Convenience function to wire everything
} from '@patrickschop/app-client';
```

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

### Resource topics and pages without sign-in

A resource topic belongs to one resource, for example a game or a poll. The back-end decides who may wait
for it, and the client tells the back-end who it is with headers that go on the wait request. A page that
has no sign-in uses `anonymous: true`, which waits on the anonymous endpoint.

```typescript
const config = await loadConfig();
const api = new ApiClient({ baseUrl: config.api?.root ?? '' });
const signals = new SignalClient({
  api, enabled: config.signals?.enabled === true, anonymous: true, idleAfterMs: 60 * 60_000,
});
signals.subscribe('poll-control', () => { signals.keepAlive(); void load(); },
  { headers: () => ({ 'X-Player-Token': token }) });
```

- The headers of all subscriptions go on one request. Use a different header name for every kind of
  information, or one subscription overwrites the other.
- The `headers` function is read again for every request, so a token that changes is used without
  subscribing again.
- When the server refuses a topic (403), the listener of that topic runs once and waiting for that topic
  stops, until a new `subscribe` or a `reset()`. Read the state in the listener; do not call `subscribe` or
  `reset` in it.
- `anonymous: true` takes at most 5 topics.
- `signals.keepAlive()` counts as user activity, so a page that changes on its own keeps waiting.

The type of the options is `SignalSubscribeOptions`, exported from `@patrickschop/app-client`.

## Waiting for the database

A serverless database pauses when idle and needs up to a minute to resume. Before route guards query the database, the app should wait for it to be ready. Use `waitForDatabase()` or `DatabaseStatusStore` to poll `/api/health` with backoff and time limits.

### Health contract

`GET /api/health` returns:

```json
{ "status": "ok", "version": "0.2.1.0", "environment": "production", "database": "ok" }
```

The `database` field is `"ok"`, `"unavailable"`, or `"skipped"`. `"skipped"` means the server does not check the database (the setting `health:checkDatabase` is off). The field is absent in older servers, which means there is nothing to wait for. While the Function App is cold-starting, the request may fail entirely with a network error or 5xx response.

### waitForDatabase

Poll until the database is ready:

```typescript
import { waitForDatabase, DatabaseStatusStore } from '@patrickschop/app-client';

const result = await waitForDatabase(api);
if (result === 'ready') {
  // Safe to query the database
} else {
  // Timeout or aborted
}
```

For UI frameworks, use `DatabaseStatusStore` to subscribe to status changes:

```typescript
const store = new DatabaseStatusStore(api, { timeoutMs: 180_000 });
store.subscribe(() => {
  console.log(store.getStatus()); // 'waiting' | 'ready' | 'failed'
});
await store.start();
```

### Options

Both functions accept `WaitForDatabaseOptions`:

- `timeoutMs` — Give up after this long, not counting time the tab was hidden. Default: `180_000` (3 minutes).
- `delaysMs` — Delays between retry attempts; the last one repeats. Default: `[1000, 2000, 5000]`.
- `signal` — Stops waiting; the result is then `'failed'`.
- `onAttempt` — Called after every attempt with the response or `null` if the request failed.

### Tab visibility

Polling pauses while the tab is hidden (`document.hidden`). Time spent hidden does not count against the timeout, so a cold database can resume in the background without pressure.

### Note on createPlatformClient()

`createPlatformClient()` does not wait for the database. Waiting is your app's decision — most apps wait in the root component before showing content (see framework guides below).

## Showing errors

API errors follow the platform contract: `{ "error": "<code>", "message"?: "<text>" }`.

Use `describeApiError()` to turn any error into a user-facing sentence:

```typescript
import { describeApiError, type DescribeApiErrorOptions } from '@patrickschop/app-client';

const errorMessages: Record<string, string> = {
  last_admin: 'This would leave no administrator',
  account_locked: 'Your account is locked',
};

try {
  await api.post('/api/users', { name: 'Alice' });
} catch (error) {
  const message = describeApiError(error, { codeMessages: errorMessages });
  console.log(message); // "This would leave no administrator" or "The API returned HTTP 409."
}
```

The function handles errors from `ApiClient.post()` / `.get()` / etc., plain objects with `{ status, body }` shape (from other libraries), and network failures. Access the error code directly with `error.code` on `ApiError` instances.

## Runtime dependencies

**Zero.** All dependencies are dev-only (`typescript`, `vitest`, `@azure/msal-browser` for testing).

The `@azure/msal-browser` module is imported dynamically only when `AuthClient.create()` is called, keeping it out of bundles when auth is not needed.

## Features

- **Zero external dependencies** at runtime
- **Task list**: with signals, read when a task changes and every 5 minutes. When signals are off or unavailable, polled: 1s while tasks run, 30s when idle, and 1s for 10 seconds after creation
- **Error backoff**: doubles interval on consecutive failures (up to 5 minutes)
- **Visibility aware**: stops polling when tab is hidden, refreshes immediately when shown
- **Non-overlapping requests**: skips poll ticks while one is in flight
- **Optional authentication**: MSAL integration with dynamic import
- **EventTarget observable**: built on DOM's native event system, subscribe with plain functions
