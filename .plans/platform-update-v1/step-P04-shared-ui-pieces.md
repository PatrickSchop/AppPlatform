# Step P4: Shared UI pieces (toast, error descriptions)

**Depends on:** P3.
**Container plan:** B2.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

`ToastService`, `ToastComponent` and `error-messages.ts` are copied, nearly identically, in
`starters/angular/src/app/shared/` and `apps/Management/WebApp/src/app/shared/`. This step moves them
into the libraries:

- **`describeApiError()` and `ApiError.code`** go into `@patrickschop/app-client`. They are
  framework-neutral, and React uses them too.
- **`ToastService` and `<ps-toast>`** go into `@patrickschop/app-client-angular`.

The starter switches to the library versions. Management keeps its copies until its own plan.

The error page, breadcrumb and confirm dialog are **not** moved: they are app-specific.

## Tasks

### 1. `ApiError.code` (core)

In `clients/app-client/src/api-client.ts`, add to `class ApiError` after the constructor:

```ts
  /** The `error` code of the response body ({ "error": "<code>" }), or null when there is none. */
  get code(): string | null {
    const value = (this.body as { error?: unknown } | null)?.error;
    return typeof value === 'string' ? value : null;
  }
```

### 2. `describeApiError` (core): `clients/app-client/src/describe-error.ts` (new)

```ts
export interface DescribeApiErrorOptions {
  /** User-facing text per error code, e.g. { last_admin: 'This would leave no administrator' }. */
  codeMessages?: Record<string, string>;
  /** How to name the API in generic messages. Default "The API". */
  apiName?: string;
}

/**
 * Turns anything a platform API call threw into one sentence for a user.
 * The platform's error contract is { "error": "<code>", "message"?: "<text>" }.
 *
 * Duck-typed on purpose (status + body), not `instanceof ApiError`: an app can end up with two copies
 * of this package, and instanceof fails across copies.
 */
export function describeApiError(error: unknown, options: DescribeApiErrorOptions = {}): string {
  const api = options.apiName ?? 'The API';

  if (isHttpError(error)) {
    const body = error.body as { error?: unknown; message?: unknown } | null | undefined;
    const code = typeof body?.error === 'string' ? body.error : null;
    if (code && options.codeMessages?.[code]) {
      return options.codeMessages[code];
    }
    if (typeof body?.message === 'string' && body.message.trim()) {
      return body.message;
    }
    return code
      ? `${api} returned HTTP ${error.status} (${code}).`
      : `${api} returned HTTP ${error.status}.`;
  }

  return `${api} could not be reached.`;
}

function isHttpError(error: unknown): error is { status: number; body: unknown } {
  return typeof error === 'object' && error !== null
    && typeof (error as { status?: unknown }).status === 'number'
    && 'body' in error;
}
```

Export it from `clients/app-client/src/index.ts`:

```ts
export { describeApiError, type DescribeApiErrorOptions } from './describe-error.js';
```

### 3. Core tests: `clients/app-client/src/describe-error.test.ts` (new)

One `it` per branch:

1. `new ApiError(409, { error: 'last_admin' })` with
   `codeMessages: { last_admin: 'No admin left' }` → `'No admin left'`.
2. `new ApiError(400, { error: 'x', message: 'Name is required' })` and no map →
   `'Name is required'`.
3. `new ApiError(500, { error: 'boom' })` → `'The API returned HTTP 500 (boom).'`.
4. `new ApiError(502, 'Bad gateway')` (text body) → `'The API returned HTTP 502.'`.
5. A plain object `{ status: 404, body: { error: 'not_found' } }` (a second copy of `ApiError`) →
   `'The API returned HTTP 404 (not_found).'`.
6. `new TypeError('Failed to fetch')` → `'The API could not be reached.'`.
7. `apiName: 'The management API'` appears in the generic messages.
8. `new ApiError(400, { error: 'x' }).code` is `'x'`; `new ApiError(400, 'text').code` is `null`.

### 4. Angular `ToastService`: `clients/app-client-angular/src/lib/toast/toast.service.ts` (new)

The same API as the starter's copy, so app code changes only its import:

```ts
import { Injectable, signal } from '@angular/core';

export type ToastType = 'info' | 'error' | 'warning';

export interface Toast {
  id: string;
  message: string;
  type: ToastType;
}

/** Short messages in the corner of the screen. Render them with <ps-toast /> once, in the root component. */
@Injectable({ providedIn: 'root' })
export class ToastService {
  private counter = 0;
  readonly toasts = signal<Toast[]>([]);

  /** Shows a message; it disappears after `durationMs` (default 5 s). */
  show(message: string, type: ToastType = 'info', durationMs = 5000): void {
    const id = `${Date.now()}-${++this.counter}`;
    this.toasts.update(list => [...list, { id, message, type }]);
    setTimeout(() => this.remove(id), durationMs);
  }

  remove(id: string): void {
    this.toasts.update(list => list.filter(t => t.id !== id));
  }
}
```

The counter fixes a bug in the copies: two toasts within the same millisecond got the same id.

### 5. Angular `<ps-toast>`: `clients/app-client-angular/src/lib/toast/toast.component.ts` (new)

```ts
import { Component, inject } from '@angular/core';
import { ToastService } from './toast.service';

@Component({
  selector: 'ps-toast',
  standalone: true,
  template: `
    <div class="ps-toast-container" aria-live="polite">
      @for (toast of toasts.toasts(); track toast.id) {
        <div class="ps-toast ps-toast-{{ toast.type }}" [attr.role]="toast.type === 'error' ? 'alert' : 'status'"
             (click)="toasts.remove(toast.id)">
          {{ toast.message }}
        </div>
      }
    </div>
  `,
})
export class ToastComponent {
  protected readonly toasts = inject(ToastService);
}
```

**Drift test.** The P3 drift test only reads static `class="..."` values. `ps-toast-{{ toast.type }}`
contains `{{`, so split on whitespace gives a token `ps-toast-{{`. Make that test skip tokens that
contain `{`, and check that `.ps-toast-info`, `.ps-toast-error` and `.ps-toast-warning` exist in
`platform.css` with an explicit `expect` in the same test file.

Export both from `clients/app-client-angular/src/public-api.ts`:

```ts
export * from './lib/toast/toast.service';
export * from './lib/toast/toast.component';
```

### 6. Angular tests: `clients/app-client-angular/src/lib/toast/toast.spec.ts` (new)

Use `vi.useFakeTimers()`:

1. `show('a')` then `show('b', 'error')` → `toasts()` has 2 entries with different ids, types
   `info` and `error`.
2. After `vi.advanceTimersByTime(5000)` → empty.
3. `show('x', 'info', 1000)` → gone after 1000 ms.
4. Component: after `show('hello', 'error')` and `detectChanges()`, a `.ps-toast.ps-toast-error`
   with text `hello` and `role="alert"`. Clicking it removes it.

### 7. The starter uses the library

In `starters/angular`:

1. `src/app/app.ts`: replace `import { ToastComponent } from './shared/toast.component';` by adding
   `ToastComponent` to the existing import from `'@patrickschop/app-client-angular'`.
2. `src/app/app.component.html`: replace `<app-toast></app-toast>` with `<ps-toast />`.
3. `src/app/pages/example/example.component.ts`:
   - `import { ToastService } from '../../shared/toast.service';` → import `ToastService` from
     `'@patrickschop/app-client-angular'`;
   - `import { getErrorMessage } from '../../shared/error-messages';` →
     `import { describeApiError } from '@patrickschop/app-client';` and
     `import { errorMessages } from '../../shared/error-messages';`;
   - `getErrorMessage(error)` → `describeApiError(error, { codeMessages: errorMessages })`.
4. Replace the whole content of `src/app/shared/error-messages.ts` with:

   ```ts
   /**
    * User-facing text for the error codes your API returns ({ "error": "<code>" }).
    * Use with describeApiError(error, { codeMessages: errorMessages }) from @patrickschop/app-client.
    */
   export const errorMessages: Record<string, string> = {
     // example_code: 'What the user should read',
   };
   ```

5. `describeFailure` is used nowhere in the starter (check with
   `grep -rn describeFailure starters/angular/src`). If it is used somewhere, replace it with
   `describeApiError(error)`.
6. Delete `src/app/shared/toast.component.ts` and `src/app/shared/toast.service.ts`.
7. Update the starter specs that import the deleted files. `grep -rn "shared/toast" starters/angular/src`
   must print nothing.
8. Run `bash starters/sync-to-template.sh`.

### 8. READMEs

- `clients/app-client/README.md`: a section "Showing errors" with `describeApiError`, the error
  contract `{ error, message? }` and an example code map.
- `clients/app-client-angular/README.md`: a section "Toasts": place `<ps-toast />` in the root
  template once, then `inject(ToastService).show(...)`.

## Verify

```bash
cd /c/Dev/AppPlatform
npm run build --prefix clients --workspace @patrickschop/app-client
(cd clients/app-client && npx vitest run)
npm run build --prefix clients --workspace @patrickschop/app-client-angular
(cd clients/app-client-angular && npm test)
(cd clients/app-client-react && npm test && npm run build)
(cd starters/angular && npm ci && npm test && npm run build)
grep -rn "shared/toast" starters/angular/src templates/content/tinyapp/WebApp/src   # prints nothing
(cd apps/Management/WebApp && npm ci && npm test && npm run build)                # unchanged, green
```

**Expected:** all exit 0, and the grep prints nothing.

## Done when

- [ ] `describeApiError` and `ApiError.code` are in the core library, every branch tested.
- [ ] `ToastService` and `<ps-toast>` are in the Angular library, tested.
- [ ] The starter has no toast copy; `error-messages.ts` holds only its code map.
- [ ] The template copy is synced.

## Commit

```
P4: describeApiError and ApiError.code in app-client; ToastService and ps-toast in app-client-angular
```
