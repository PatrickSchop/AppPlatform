# Step M3b: Data pages on tokens, and a test that keeps it so

**Depends on:** M3a.
**Container plan:** M3.
**Approval needed:** no.

## Goal

The six pages with tables and forms still define their own table, badge, button and form styles with
light colours. After this step they use the shared classes, and a test fails when a colour value comes back.

## Files

All relative to `apps/Management/WebApp/src`.

| File | Change |
|---|---|
| `app/pages/applications/applications.component.ts` | template classes, styles |
| `app/pages/applications/application-detail.component.ts` | same |
| `app/pages/tenants/tenant-detail.component.ts` | same |
| `app/pages/teams/team-detail.component.ts` | same |
| `app/pages/users/user-list.component.ts` | same |
| `app/pages/users/user-detail.component.ts` | same |
| `styles.spec.ts` | new |

Only templates and `styles` change. Do not touch the classes' code or the existing specs. The shared
classes come from `clients/app-client/styles/platform.css` and `src/styles.scss` (`.tabs`, `.btn-sm`).

## Tasks

### 0. In every file of this step

- `[class.badge-enabled]="X"` becomes `[class.badge-success]="X" [class.badge-muted]="!(X)"`.
- Delete every inline `style="margin-top: ..."` attribute; the new `styles` hold the spacing.
- Replace the whole `styles: [...]` with the block given below for that file.

### 1. `applications.component.ts`

```ts
  styles: [`
    .key {
      display: block;
      font-size: 0.75rem;
      color: var(--color-text-muted);
    }
  `]
```

Remove `class="applications-table"` from its `<div>`.

### 2. `application-detail.component.ts`

- `class="form-group"` becomes `class="form-field"`. Give the name input `id="app-name"` and the checkbox
  `id="app-disabled"`, and their labels `for="app-name"` and `for="app-disabled"`. The labels of Key and
  Tenancy have no control: change those two `<label>` elements to `<strong>`.
- `badge badge-deprecated` becomes `badge badge-warning`.

```ts
  styles: [`
    .form-field {
      max-width: 25rem;
      align-items: flex-start;
    }
    .form-field input[type="text"] {
      width: 100%;
      box-sizing: border-box;
    }
    table {
      margin-top: var(--space-3);
    }
  `]
```

### 3. `tenant-detail.component.ts`

- `badge badge-default` becomes `badge badge-muted`.
- `<span class="badge badge-enabled">Enabled</span>` becomes `<span class="badge badge-success">Enabled</span>`.
- The Rename button's `class="btn-sm"` becomes `class="btn-secondary btn-sm"`.

```ts
  styles: [`
    .teams-table {
      margin-top: var(--space-4);
    }
    td .badge-muted {
      margin-left: var(--space-2);
    }
    td button + button {
      margin-left: var(--space-2);
    }
  `]
```

### 4. `team-detail.component.ts`

- `class="add-member"` becomes `class="card"`.
- `class="form-group"` becomes `class="form-field"`; the select gets `id="member-user"` and its label
  `for="member-user"`.
- `class="hint"` becomes `class="hint text-muted"` (a test looks for `.hint`).

```ts
  styles: [`
    h3 {
      margin-top: 0;
    }
    .form-field {
      max-width: 32rem;
    }
    .hint {
      margin: var(--space-2) 0 0;
      font-size: 0.875rem;
    }
    .roles-checkboxes {
      display: flex;
      flex-direction: column;
      gap: var(--space-2);
      margin-bottom: var(--space-3);
    }
    .roles-checkboxes label {
      display: flex;
      align-items: center;
      gap: var(--space-2);
    }
    .members-table {
      margin-top: var(--space-4);
    }
  `]
```

### 5. `user-list.component.ts`

- `class="create-user-form"` becomes `class="create-user-form card"`.
- `class="form-help"` becomes `class="form-help text-muted"` (twice).
- The three filter buttons: replace `[class.active]="C"` with
  `[class]="C ? 'btn-primary btn-sm' : 'btn-secondary btn-sm'"`, where `C` is the existing condition.

```ts
  styles: [`
    .toolbar {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-3);
      margin: var(--space-3) 0;
    }
    .app-selector, .filters {
      display: flex;
      align-items: center;
      gap: var(--space-2);
    }
    select, .search-input, .form-row input:not([type="checkbox"]) {
      padding: var(--space-2);
      background: var(--color-bg);
      color: var(--color-text);
      border: 1px solid var(--color-border);
      border-radius: var(--radius);
    }
    .search-input {
      flex: 1;
      min-width: 12rem;
    }
    .create-user-form {
      margin: var(--space-3) 0;
    }
    .create-user-form h3 {
      margin-top: 0;
    }
    .form-row {
      display: flex;
      align-items: center;
      gap: var(--space-2);
      margin-top: var(--space-3);
    }
    .form-row input:not([type="checkbox"]) {
      flex: 1;
    }
    .form-help {
      margin: var(--space-1) 0;
      font-size: 0.875rem;
    }
    .role-option {
      display: inline-flex;
      align-items: center;
      gap: var(--space-1);
    }
  `]
```

### 6. `user-detail.component.ts`

- `class="form-group"` becomes `class="form-field"`. Give the inputs `id="user-name"` and `id="user-email"`
  and their labels the matching `for`.
- Both Save buttons call `saveProfile()`, which saves both fields. Remove the first one and move the
  second below the two fields, outside `.form-field`.
- `class="form-help"` becomes `class="form-help text-muted"` (twice).

```ts
  styles: [`
    .form-field {
      max-width: 25rem;
    }
    table {
      margin-top: var(--space-3);
    }
  `]
```

### 7. `styles.spec.ts` (new)

```ts
import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

/** A colour value: hex, rgb()/hsl(), or the names white and black ("white-space" is not a colour). */
const COLOUR = /#[0-9a-f]{3,8}\b|\b(?:rgb|hsl)a?\(|\b(?:white|black)\b(?!-)/i;

const root = resolve(process.cwd(), 'src');

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return sources(path);
    return /\.(ts|html|scss)$/.test(name) && !/\.spec\.ts$/.test(name) ? [path] : [];
  });
}

describe('design tokens', () => {
  it('recognises colour values', () => {
    for (const text of ['color: #333', 'background: white', 'rgba(0, 0, 0, 0.5)', 'HSL(1 2% 3%)']) {
      expect(text).toMatch(COLOUR);
    }
    for (const text of ['white-space: nowrap', 'var(--color-text)', '#panel']) {
      expect(text).not.toMatch(COLOUR);
    }
  });

  it('are the only colours in the app: components use var(--color-*)', () => {
    const files = sources(root);
    expect(files.length).toBeGreaterThan(20);

    const hits = files.flatMap(file =>
      readFileSync(file, 'utf8').split('\n').flatMap((line, i) =>
        COLOUR.test(line) ? [`${relative(root, file)}:${i + 1}: ${line.trim()}`] : []));
    expect(hits).toEqual([]);
  });
});
```

If it reports a line, replace the value with a token. Do not add an exception.

## Verify

Run the "WebApp" block of the README, then from the repository root:

```bash
grep -rnE "badge-enabled|badge-deprecated|badge-default|form-group|btn-cancel|btn-confirm|modal-|dialog-overlay|style=\"" \
  apps/Management/WebApp/src --include=*.ts --include=*.html | grep -v "\.spec\.ts"                          # prints nothing
node .plans/management-update-v1/visual/shoot.mjs .plans/management-update-v1/runs/M3b/shots    # 32 of 32
```

Prove once that the test catches a regression: add `color: #333;` to a component style, run
`npx vitest run src/styles.spec.ts` (it must fail and name the line), and remove it again.

**Expected:** 57 tests pass (55 after M3a, plus 2); the build has no warnings; the grep prints nothing.

**Screenshots:** the controller looks at every file in `runs/M3b/shots` before the step is published. In
both themes: no light panel in dark mode, no text that is hard to read, buttons and badges in brand
colours. Findings go back to the executor. The progress file records the result (the images themselves are
git-ignored).

## Done when

- [ ] `styles.spec.ts` passes and was seen to fail on a colour value.
- [ ] All 32 screenshots were looked at and are right in both themes.

## Commit

```
M3b: Management data pages use the platform design system; a test rejects colour values
```
