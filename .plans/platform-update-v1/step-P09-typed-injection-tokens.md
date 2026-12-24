# Step P9: Typed injection tokens; no casts in apps

**Depends on:** P8.
**Container plan:** B3, M-S4 (prepares the management plan).
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

Apps on the platform write casts to use its own tokens:

```ts
private api = inject(API_CLIENT) as unknown as ApiClient;        // starters/angular example.service.ts
// @ts-ignore
private auth = inject(AUTH_CLIENT);                               // apps/Management (twice)
provideHttpClient(withInterceptors([platformAuthInterceptor as any]))   // both apps
private poller: TaskPoller = inject('TASK_POLLER' as any);       // inside the Angular library
```

**Root cause.** `ApiClient` and `AuthClient` are **classes with `private` members**, and TypeScript
compares such classes nominally: two copies of the same class are different types.

- The adapter's own `package.json` already makes `@patrickschop/app-client` a `peerDependency`.
- But apps link the adapter through `file:../../clients/app-client-angular/dist`. TypeScript then
  resolves `@patrickschop/app-client` *from the adapter's real location*, which is
  `clients/node_modules`, a second copy next to the app's own.
- So the `ApiClient` in `InjectionToken<ApiClient>` is not the `ApiClient` the app imports.

The same thing happens with `@angular/common/http` for the interceptor. The Vitest configs already
work around it at runtime (`preserveSymlinks` + `dedupe`).

**Fix:**
1. Type the tokens with **interfaces**. Interfaces are structural, so two copies stay compatible.
2. Make TypeScript resolve linked packages from the app (`preserveSymlinks`).
3. Give the poller a real token.
4. Add `getAccountClaims()`, so apps stop decoding access tokens (management plan M-S4 needs it).
5. Remove every cast in the starter, the template copy and the library, and add a CI check that
   keeps them out.

## Tasks

### 1. Interfaces in core: `clients/app-client/src/contracts.ts` (new)

```ts
import type { AccountInfo } from './auth-client.js';

/** What apps use of the API client. Structural, so it matches across duplicate package copies. */
export interface PlatformApi {
  get<T>(path: string, init?: RequestInit): Promise<T>;
  post<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  put<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  patch<T>(path: string, body?: unknown, init?: RequestInit): Promise<T>;
  delete<T>(path: string, init?: RequestInit): Promise<T>;
}

/** Identity claims of the signed-in account, from the ID token MSAL validated. Display only. */
export interface AccountClaims {
  /** Object id of the user in their directory. */
  oid: string | null;
  /** Id of the directory that issued the identity (personal accounts: 9188040d-6c67-4c5b-b112-36a304b66dad). */
  tid: string | null;
}

/** What apps use of the auth client. */
export interface PlatformAuth {
  getAccount(): AccountInfo | null;
  getAccountClaims(): AccountClaims;
  getError(): string | null;
  isSignedIn(): boolean;
  getAccessToken(): Promise<string | null>;
  signIn(): Promise<void>;
  switchAccount(): Promise<void>;
  signOut(): Promise<void>;
}
```

Export from `clients/app-client/src/index.ts`:

```ts
export type { PlatformApi, PlatformAuth, AccountClaims } from './contracts.js';
```

### 2. Classes implement them

- `clients/app-client/src/api-client.ts`: `export class ApiClient implements PlatformApi {` (add
  `import type { PlatformApi } from './contracts.js';`). Nothing else changes; the signatures already
  match. If the compiler reports a mismatch, adjust the **interface** to the class, not the class.
- `clients/app-client/src/auth-client.ts`: `export class AuthClient implements PlatformAuth {` and add:

```ts
  /** oid and tid of the active account, from the ID token claims MSAL already validated. */
  getAccountClaims(): AccountClaims {
    const claims = this.msal.getActiveAccount()?.idTokenClaims as { oid?: string; tid?: string } | undefined;
    return { oid: claims?.oid ?? null, tid: claims?.tid ?? null };
  }
```

  (`import type { PlatformAuth, AccountClaims } from './contracts.js';`)

- `clients/app-client/src/database-wait.ts` (P1): `HealthApi` can stay. `PlatformApi` satisfies it.
- `createPlatformClient()`'s return type keeps the classes: apps that want the class still get it.

**Test** (`clients/app-client/src/auth-client.test.ts` if it exists, otherwise the existing core
test file that covers `AuthClient`): `getAccountClaims()` returns the `oid`/`tid` of an active
account whose `idTokenClaims` are `{ oid: 'o', tid: 't' }`, and `{ oid: null, tid: null }` without
an account. Use the existing way the tests fake MSAL. If `AuthClient` has no tests because of the
private constructor and the dynamic import, test through `Object.create(AuthClient.prototype)` with
a fake `msal` field, and add a comment saying why.

### 3. Typed tokens in the Angular adapter

`clients/app-client-angular/src/lib/injection-tokens.ts`:

```ts
import type { AppConfig, PlatformApi, PlatformAuth, TaskPoller, TenantSession } from '@patrickschop/app-client';

export const APP_CONFIG = new InjectionToken<AppConfig>('APP_CONFIG');
export const API_CLIENT = new InjectionToken<PlatformApi>('API_CLIENT');
export const AUTH_CLIENT = new InjectionToken<PlatformAuth | null>('AUTH_CLIENT');
/** The background task poller of the platform client. */
export const TASK_POLLER = new InjectionToken<TaskPoller>('TASK_POLLER');
```

(`TENANT_SESSION` and `TENANT_SWITCHED` stay as they are.)

- `provide-app-platform.ts`: replace `provide: 'TASK_POLLER'` with `provide: TASK_POLLER` (import it).
- `background-task.service.ts`: `private poller = inject(TASK_POLLER);` (remove the `as any` and the
  `TaskPoller` annotation, which is now inferred).
- `database-status.service.ts` (P1): remove the temporary cast,
  `new DatabaseStatusStore(inject(API_CLIENT), …)`.
- Fix any other compile error the change causes in the library. `grep -rn "as any\|as unknown as\|@ts-ignore" clients/app-client-angular/src/lib --include=*.ts`
  should then print only `testing.ts` and `*.spec.ts` lines.
- `TaskPoller` is a class with private members too. Inside the library that is fine (one copy).
  Apps use `BackgroundTaskService`, not the poller token. Leave it.

### 4. React adapter

- `clients/app-client-react/src/hooks.ts`: `useApi(): PlatformApi` and `useAuth(): PlatformAuth | null`
  (import the types from `@patrickschop/app-client`).
- `context.ts` keeps the full client type; only the hook return types change.

### 5. `platformAuthInterceptor` type

`auth-interceptor.ts` already declares `platformAuthInterceptor: HttpInterceptorFn`. The cast in apps
comes from two copies of `@angular/common/http`. That is fixed in the app's `tsconfig`, next task.
Do not change the interceptor.

### 6. Resolve linked packages from the app: `preserveSymlinks`

In `starters/angular/tsconfig.json`, add to `"compilerOptions"`:

```json
    "preserveSymlinks": true,
```

In `starters/angular/angular.json`, under `projects.<name>.architect.build.options`, add
`"preserveSymlinks": true`. The Angular builder needs it separately from `tsconfig`.

Then remove the casts in the starter:

- `src/app/app.config.ts`: `withInterceptors([platformAuthInterceptor])`.
- `src/app/services/example.service.ts`: `private api = inject(API_CLIENT);`. Remove the
  `import type { ApiClient }` if it is now unused.
- `grep -rnE "@ts-ignore|as unknown as|as any\b" starters/angular/src --include=*.ts | grep -vE "\.spec\.ts:"`
  prints nothing. If `src/app/shared/error-messages.ts` still has `as any`, P4 replaced it, so check
  P4 was done fully.

Run `npm run build` and `npm test` in the starter. If the build **still** reports two
`HttpInterceptorFn` types after `preserveSymlinks`, the remaining copy comes from
`clients/node_modules/@angular/*` being found first. Fix it with `paths` in `tsconfig.json`:

```json
    "paths": {
      "@angular/*": ["./node_modules/@angular/*"],
      "rxjs": ["./node_modules/rxjs"],
      "@patrickschop/app-client": ["./node_modules/@patrickschop/app-client"]
    }
```

Record which of the two was needed in the progress file.

Run `bash starters/sync-to-template.sh`. The template copy uses registry versions, not `file:`
links, so it has no duplicate copies. `preserveSymlinks` is harmless there.

**Management** has the same casts. Leave them for the management plan. Its build must still pass:
the casts are redundant now, not wrong.

### 7. CI check: no type escapes

In `.github/workflows/ci.yaml`, in the job that installs and builds the Angular starter (it runs
`working-directory: starters/angular`), add a step **before** "Install the Angular starter":

```yaml
      - name: No type escapes in the client libraries, starter and template
        run: |
          hits=$(grep -rnE "@ts-ignore|@ts-expect-error|as unknown as|as any\b" \
            clients/app-client/src clients/app-client-angular/src/lib clients/app-client-react/src \
            starters/angular/src templates/content/tinyapp/WebApp/src \
            --include=*.ts --include=*.tsx \
            | grep -vE "\.(spec|test)\.tsx?:|/testing\.ts:" || true)
          if [ -n "$hits" ]; then echo "$hits"; echo "Type escapes found (see above)."; exit 1; fi
```

Run the same command locally from the repo root. It must print nothing. If production code in the
clients still has an escape that P9 could not remove (for example `msal: any` in `AuthClient`: that
is a field type annotation, not an `as any` cast, so the pattern does not match it), report it
rather than widening the exclusions.

### 8. Docs

- `clients/app-client-angular/README.md`:
  - tokens are typed `PlatformApi`/`PlatformAuth`, so no cast is needed;
  - apps that link the libraries with `file:` set `preserveSymlinks` in `tsconfig.json` and
    `angular.json`;
  - `TASK_POLLER`.
- `clients/app-client/README.md`: `getAccountClaims()`, display only. Never decode access tokens in
  the browser: they are meant for the API.

## Verify

```bash
cd /c/Dev/AppPlatform
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client
(cd clients/app-client && npx vitest run && npx tsc --noEmit)
npm run build --prefix clients --workspace @patrickschop/app-client-angular
(cd clients/app-client-angular && npm test && npx tsc --noEmit -p tsconfig.json)
(cd clients/app-client-react && npm test && npm run build && npx tsc --noEmit)
(cd starters/angular && npm ci && npm test && npm run build)
(cd apps/Management/WebApp && npm ci && npm test && npm run build)   # unchanged, still green
# the CI check from task 7, run locally: prints nothing
```

**Expected:** all exit 0; the type-escape check prints nothing.

## Done when

- [ ] `PlatformApi`, `PlatformAuth`, `AccountClaims` exported; `ApiClient`/`AuthClient` implement them; `getAccountClaims()` tested.
- [ ] `API_CLIENT`, `AUTH_CLIENT` typed with the interfaces; `TASK_POLLER` token replaces the string token.
- [ ] Starter and template copy have no casts; the starter builds with `preserveSymlinks`.
- [ ] CI fails on new type escapes.

## Commit

```
P9: structural PlatformApi/PlatformAuth tokens, TASK_POLLER, getAccountClaims; remove casts; CI check
```
