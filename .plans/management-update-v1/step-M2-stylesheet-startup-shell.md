# Step M2: Platform stylesheet, startup gate, library toast, typed shell

**Depends on:** M1b.
**Container plan:** M2, M3 (first bullet), M4 (toast, shell).
**Approval needed:** no.

## Goal

The WebApp has its own copies of the design tokens, the wait for the database and the toast. After this
step they come from the platform packages. The wait for the database now ends with a "Try again" button
instead of an endless spinner, and the header title comes from the configuration.

## Files

| File | Change |
|---|---|
| `apps/Management/WebApp/angular.json` | load the platform stylesheet |
| `apps/Management/WebApp/tsconfig.json` | `preserveSymlinks` |
| `apps/Management/WebApp/src/styles.scss` | only a comment is left |
| `apps/Management/WebApp/src/index.html` | fallback title |
| `apps/Management/WebApp/src/app/app.ts`, `app.component.html`, `app.component.scss`, `app.config.ts`, `app.spec.ts` | shell |
| `apps/Management/WebApp/src/app/shared/database-availability.service.ts`, `toast.component.ts`, `toast.service.ts` | delete |
| 7 components and 3 specs that import `toast.service` | import line only |

All paths below are relative to `apps/Management/WebApp`.

## Tasks

### 1. `angular.json`

In `projects.WebApp.architect.build.options.styles`, put the platform stylesheet first:

```json
            "styles": [
              "node_modules/@patrickschop/app-client/styles/platform.css",
              "src/styles.scss"
            ]
```

### 2. `tsconfig.json`

Add to `compilerOptions`, as in `starters/angular/tsconfig.json`:

```json
    "preserveSymlinks": true
```

Without it the linked packages resolve to a second copy of Angular's types, which is why the code needed
casts.

### 3. `src/styles.scss`

Replace the whole file with:

```scss
/*
 * App styles. The design tokens, base styles, building blocks (.btn-*, table, .badge, .card,
 * .form-field, .dialog) and the platform components' styles come from
 * @patrickschop/app-client/styles/platform.css (see angular.json "styles"). The platform's default
 * brand colours are the ones this app uses, so there is no override here.
 *
 * Use the tokens (var(--color-*), var(--space-*), var(--radius)), never a colour value.
 */
```

### 4. `src/index.html`

`<title>WebApp</title>` becomes `<title>Management</title>`.

### 5. `src/app/app.ts`

Replace the whole file with:

```ts
import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import {
  AUTH_CLIENT, ConfigService, DatabaseStatusService, StartupComponent, TenantSwitcherComponent, ToastComponent,
} from '@patrickschop/app-client-angular';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ToastComponent, TenantSwitcherComponent, StartupComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss'
})
export class AppComponent {
  private auth = inject(AUTH_CLIENT, { optional: true });

  title = inject(ConfigService).get<string>('title', 'Management');
  accountName = signal(this.auth?.getAccount()?.name ?? null);
  protected readonly db = inject(DatabaseStatusService);

  constructor() {
    // The first navigation runs once the database answers: the route guards query it.
    void this.db.start();
  }

  signOut() {
    void this.auth?.signOut();
  }
}
```

### 6. `src/app/app.component.html`

- Line 1: `<app-toast></app-toast>` becomes `<ps-toast />`.
- Replace `@if (!databaseAvailable()) {`, the `startup` block and `} @else {` (lines 3 to 8) with
  `@if (db.status() === 'ready') {`.
- `<h1>Management Portal</h1>` becomes `<h1>{{ title }}</h1>`.
- `{{ accountName }}` becomes `{{ accountName() }}`.
- The last line `}` becomes:

  ```html
  } @else {
    <ps-startup message="The Management service is starting up." />
  }
  ```

Do not wrap the shell in a component: Angular creates projected content even while it is hidden, and the
shell would then query the database before it answers.

### 7. `src/app/app.component.scss`

Delete everything from `.startup {` to the end of the file (`.startup`, `.startup-spinner`,
`.startup-message` with its comment, and both `@keyframes`). In `.top-bar` delete the line
`box-shadow: 0 1px 2px rgba(0, 0, 0, 0.05);`.

### 8. `src/app/app.config.ts`

- `withInterceptors([platformAuthInterceptor as any])` becomes `withInterceptors([platformAuthInterceptor])`.
- The comment above `provideRouter` becomes:
  `// The first navigation waits for the database (DatabaseStatusService): the route guards query it, and a serverless database may be resuming from a pause.`

Keep `withDisabledInitialNavigation()`.

### 9. Toast

Delete `src/app/shared/toast.component.ts`, `src/app/shared/toast.service.ts` and
`src/app/shared/database-availability.service.ts`. Then:

```bash
cd apps/Management/WebApp
grep -rlE "shared/toast.service'" src | xargs sed -i -E "s#'\.\./\.\./shared/toast\.service'#'@patrickschop/app-client-angular'#"
grep -rn "toast.service\|toast.component\|database-availability" src    # prints nothing
```

The library's `ToastService` has the same `show(message, type)` method.

### 10. `src/app/app.spec.ts`

Replace the whole file with:

```ts
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, it, expect, vi } from 'vitest';
import {
  API_CLIENT, APP_CONFIG, AUTH_CLIENT, DATABASE_WAIT_OPTIONS, DatabaseStatusService,
} from '@patrickschop/app-client-angular';
import { AppComponent } from './app';

function setup(get: (path: string) => Promise<unknown>, config: Record<string, unknown> = { title: 'Test title' }) {
  const signOut = vi.fn();
  TestBed.configureTestingModule({
    imports: [AppComponent],
    providers: [
      provideRouter([]),
      { provide: APP_CONFIG, useValue: config },
      { provide: AUTH_CLIENT, useValue: { getAccount: () => ({ name: 'P' }), signOut } },
      { provide: API_CLIENT, useValue: { get } },
      { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 20 } },
    ],
  });
  const initialNavigation = vi.spyOn(TestBed.inject(Router), 'initialNavigation').mockImplementation(() => {});
  const fixture = TestBed.createComponent(AppComponent);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const settled = async () => {
    await TestBed.inject(DatabaseStatusService).start();
    fixture.detectChanges();
  };
  return { element, fixture, initialNavigation, settled, signOut };
}

const health = (database: string) => async () => ({ status: 'ok', database });

describe('AppComponent', () => {
  it('shows the shell and navigates once when the database answers', async () => {
    const { element, initialNavigation, settled } = setup(health('ok'));
    await settled();

    const links = Array.from(element.querySelectorAll('.nav-link')).map(a => a.getAttribute('href'));
    expect(links).toEqual(['/applications', '/users']);
    expect(element.querySelector('.ps-startup')).toBeNull();
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('shows the startup screen, not the shell, while the database is resuming', () => {
    const { element, initialNavigation } = setup(health('unavailable'));

    expect(element.querySelector('.ps-startup')!.textContent).toContain('The Management service is starting up.');
    expect(element.querySelector('.nav-link')).toBeNull();
    expect(initialNavigation).not.toHaveBeenCalled();
  });

  it('offers to try again when the database stays away, and then opens the shell', async () => {
    let database = 'unavailable';
    const { element, fixture, initialNavigation, settled } = setup(async () => ({ status: 'ok', database }));
    await settled();
    const retry = element.querySelector<HTMLButtonElement>('.ps-startup-retry')!;
    expect(retry.textContent).toContain('Try again');

    database = 'ok';
    retry.click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(element.querySelector('.nav-link')).not.toBeNull();
    });
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('takes the header title from the configuration', async () => {
    const configured = setup(health('ok'));
    await configured.settled();
    expect(configured.element.querySelector('h1')!.textContent).toBe('Test title');

    TestBed.resetTestingModule();
    const fallback = setup(health('ok'), {});
    await fallback.settled();
    expect(fallback.element.querySelector('h1')!.textContent).toBe('Management');
  });

  it('shows the account and signs out', async () => {
    const { element, settled, signOut } = setup(health('ok'));
    await settled();

    expect(element.querySelector('.account-name')!.textContent).toBe('P');
    element.querySelector<HTMLButtonElement>('.sign-out-btn')!.click();
    expect(signOut).toHaveBeenCalled();
  });
});
```

## Verify

Run the "WebApp" block of the README, then:

```bash
cd apps/Management/WebApp
grep -rn "ts-ignore" src/app/app.ts; grep -n "as any" src/app/app.config.ts    # print nothing
grep -c "ps-startup-spinner" dist/WebApp/browser/styles-*.css                    # prints 1 or more
cd - && node .plans/management-update-v1/visual/shoot.mjs .plans/management-update-v1/runs/M2/shots   # 32 of 32
```

**Expected:** 50 tests pass (47 today, minus 2 old and plus 5 new in `app.spec.ts`); the build has no
warnings; 32 screenshots.

## Done when

- [ ] The three local files are deleted and nothing imports them.
- [ ] The shell appears only when the database answers, and `initialNavigation` runs once.
- [ ] The header shows the configured title.

## Commit

```
M2: Management WebApp uses the platform stylesheet, startup gate and toast
```
