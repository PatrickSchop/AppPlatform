# Step P3: Shared stylesheet in `@patrickschop/app-client`

**Depends on:** P2.
**Container plan:** A5.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

The design tokens (brand colours, light and dark themes, fonts) exist twice:
`starters/angular/src/styles.scss` and `apps/Management/WebApp/src/styles.scss`. The building blocks
(buttons, tables, badges) and the styles for the libraries' `ps-*` components exist only in the
starter. This step makes **one plain-CSS stylesheet** inside `@patrickschop/app-client`, which
Angular, React and plain HTML apps can all use. The starter then uses it instead of its copy.

Plain CSS, not SCSS: no nesting, no `$variables`, no `@mixin`. Only custom properties.

## Tasks

### 1. Create `clients/app-client/styles/platform.css`

Create the folder `clients/app-client/styles/` and write this file exactly. The values for
background, surface, text, muted, border and primary are copied from the starter. The tokens marked
`new` are added for the pages in the management plan.

```css
/*
 * @patrickschop/app-client platform stylesheet.
 *
 * Semantic tokens only: components use these, never raw colour values. The theme follows the OS
 * setting; set data-theme="light" or "dark" on <html> to force one. To rebrand, override the
 * --color-primary* tokens in your own :root block, loaded after this file.
 */

/* ---------- Tokens ---------- */

:root {
  color-scheme: light dark;

  /* Brand (same in both themes) */
  --color-primary: #ec9d1e;
  --color-on-primary: #000000; /* white on #ec9d1e is only 2.2:1; black is 9.4:1 */

  --font-main: 'Open Sans', system-ui, sans-serif;
  --font-heading: 'Fira Sans Condensed', 'Arial Narrow', sans-serif;
  --font-size-base: 16px;
  --font-weight-base: 300;

  /* new: shape and spacing */
  --radius: 0.375rem;
  --radius-small: 0.25rem;
  --space-1: 0.25rem;
  --space-2: 0.5rem;
  --space-3: 1rem;
  --space-4: 1.5rem;
  --shadow: 0 4px 12px rgba(0, 0, 0, 0.25);
}

/* Light */
:root,
:root[data-theme='light'] {
  color-scheme: light;

  --color-bg: #ffffff;
  --color-surface: #f6f6f6;
  --color-text: #000000;
  --color-text-muted: #5c5c5c;
  --color-border: #e0e0e0;

  --color-primary-hover: #d68a0f;
  --color-primary-text: #9a5b00;

  /* new */
  --color-danger: #b42318;
  --color-on-danger: #ffffff;
  --color-danger-hover: #912018;
  --color-success-bg: #e6f4ea;
  --color-success-text: #1e6b34;
  --color-warning-bg: #fff4e5;
  --color-warning-text: #8a4b00;
  --color-info-bg: #e8f0fe;
  --color-info-text: #1a4fa0;
  --color-focus: #9a5b00;
  --color-backdrop: rgba(0, 0, 0, 0.5);
}

/* Dark, from the OS setting */
@media (prefers-color-scheme: dark) {
  :root:not([data-theme='light']) {
    color-scheme: dark;

    --color-bg: #000000;
    --color-surface: #141414;
    --color-text: #ffffff;
    --color-text-muted: #a3a3a3;
    --color-border: #2e2e2e;

    --color-primary-hover: #f5b04a;
    --color-primary-text: #ec9d1e;

    --color-danger: #f97066;
    --color-on-danger: #000000;
    --color-danger-hover: #fda29b;
    --color-success-bg: #0f2e1a;
    --color-success-text: #7ee2a0;
    --color-warning-bg: #3a2600;
    --color-warning-text: #ffc266;
    --color-info-bg: #0d2345;
    --color-info-text: #9cc2ff;
    --color-focus: #ec9d1e;
    --color-backdrop: rgba(0, 0, 0, 0.7);
  }
}

/* Dark, forced */
:root[data-theme='dark'] {
  color-scheme: dark;

  --color-bg: #000000;
  --color-surface: #141414;
  --color-text: #ffffff;
  --color-text-muted: #a3a3a3;
  --color-border: #2e2e2e;

  --color-primary-hover: #f5b04a;
  --color-primary-text: #ec9d1e;

  --color-danger: #f97066;
  --color-on-danger: #000000;
  --color-danger-hover: #fda29b;
  --color-success-bg: #0f2e1a;
  --color-success-text: #7ee2a0;
  --color-warning-bg: #3a2600;
  --color-warning-text: #ffc266;
  --color-info-bg: #0d2345;
  --color-info-text: #9cc2ff;
  --color-focus: #ec9d1e;
  --color-backdrop: rgba(0, 0, 0, 0.7);
}

/* ---------- Base ---------- */

html {
  font-size: var(--font-size-base);
}

body {
  margin: 0;
  background-color: var(--color-bg);
  color: var(--color-text);
  font-family: var(--font-main);
  font-size: 1rem;
  font-weight: var(--font-weight-base);
}

button,
input,
select,
textarea {
  font: inherit;
}

h1, h2, h3, h4, h5, h6 {
  font-family: var(--font-heading);
  font-weight: 600;
}

a {
  color: var(--color-primary-text);
}

:focus-visible {
  outline: 2px solid var(--color-focus);
  outline-offset: 2px;
}

/* ---------- Building blocks ---------- */

.btn-primary,
.btn-secondary,
.btn-danger {
  border: 1px solid transparent;
  border-radius: var(--radius);
  padding: var(--space-2) var(--space-3);
  font-size: 0.875rem;
  cursor: pointer;
  transition: background-color 0.2s;
}

.btn-primary:disabled,
.btn-secondary:disabled,
.btn-danger:disabled {
  opacity: 0.6;
  cursor: not-allowed;
}

.btn-primary {
  background-color: var(--color-primary);
  color: var(--color-on-primary);
}

.btn-primary:hover:not(:disabled) {
  background-color: var(--color-primary-hover);
}

.btn-secondary {
  background-color: transparent;
  color: var(--color-text);
  border-color: var(--color-border);
}

.btn-secondary:hover:not(:disabled) {
  background-color: var(--color-surface);
}

.btn-danger {
  background-color: var(--color-danger);
  color: var(--color-on-danger);
}

.btn-danger:hover:not(:disabled) {
  background-color: var(--color-danger-hover);
}

table {
  width: 100%;
  border-collapse: collapse;
  background: var(--color-bg);
}

table th,
table td {
  padding: 0.75rem;
  text-align: left;
  border-bottom: 1px solid var(--color-border);
}

table thead {
  background-color: var(--color-surface);
}

table tr.clickable {
  cursor: pointer;
}

table tr.clickable:hover {
  background-color: var(--color-surface);
}

.badge {
  display: inline-block;
  padding: var(--space-1) var(--space-2);
  background-color: var(--color-surface);
  color: var(--color-text);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  font-size: 0.75rem;
}

.badge-success {
  background-color: var(--color-success-bg);
  color: var(--color-success-text);
  border-color: transparent;
}

.badge-warning {
  background-color: var(--color-warning-bg);
  color: var(--color-warning-text);
  border-color: transparent;
}

.badge-muted {
  color: var(--color-text-muted);
}

.card {
  background: var(--color-bg);
  border: 1px solid var(--color-border);
  border-radius: var(--radius);
  padding: var(--space-3);
}

.form-field {
  display: flex;
  flex-direction: column;
  gap: var(--space-1);
  margin-bottom: var(--space-3);
}

.form-field label {
  font-size: 0.875rem;
  font-weight: 600;
}

.form-field input,
.form-field select,
.form-field textarea {
  padding: var(--space-2);
  background: var(--color-bg);
  color: var(--color-text);
  border: 1px solid var(--color-border);
  border-radius: var(--radius);
}

.form-error {
  color: var(--color-danger);
  font-size: 0.875rem;
}

.text-muted {
  color: var(--color-text-muted);
}

.dialog-backdrop {
  position: fixed;
  inset: 0;
  background-color: var(--color-backdrop);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 100;
}

.dialog {
  background: var(--color-bg);
  color: var(--color-text);
  border: 1px solid var(--color-border);
  border-radius: var(--radius);
  box-shadow: var(--shadow);
  padding: var(--space-4);
  max-width: 32rem;
  width: calc(100% - 2 * var(--space-3));
}

.dialog-actions {
  display: flex;
  justify-content: flex-end;
  gap: var(--space-2);
  margin-top: var(--space-3);
}

/* ---------- Platform components (ps-*) ---------- */

/* Task progress */
.ps-task-progress {
  display: flex;
  flex-direction: column;
  gap: 0.75rem;
}

.ps-task-item {
  font-size: 0.875rem;
}

.ps-task-header {
  display: flex;
  justify-content: space-between;
  font-weight: 600;
}

.ps-task-status,
.ps-task-description,
.ps-task-percentage {
  color: var(--color-text-muted);
  font-size: 0.75rem;
}

.ps-task-progress-bar {
  height: 0.5rem;
  margin: var(--space-1) 0;
  background-color: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  overflow: hidden;
}

.ps-task-progress-fill {
  height: 100%;
  background-color: var(--color-primary);
  transition: width 0.3s;
}

/* Tenant picker, switcher, not registered */
.ps-tenant-picker,
.ps-not-registered {
  max-width: 32rem;
}

.ps-tenant-list {
  list-style: none;
  padding: 0;
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}

.ps-tenant-option {
  display: flex;
  justify-content: space-between;
  width: 100%;
  padding: 0.75rem var(--space-3);
  background: var(--color-bg);
  color: var(--color-text);
  border: 1px solid var(--color-border);
  border-radius: var(--radius);
  cursor: pointer;
}

.ps-tenant-option:hover {
  border-color: var(--color-primary);
}

.ps-tenant-roles {
  color: var(--color-text-muted);
  font-size: 0.875rem;
}

.ps-tenant-switcher {
  display: flex;
  align-items: center;
  gap: var(--space-2);
  font-size: 0.875rem;
  color: var(--color-text-muted);
}

.ps-tenant-switcher-select {
  background: var(--color-bg);
  color: var(--color-text);
  border: 1px solid var(--color-border);
  border-radius: var(--radius);
  padding: 0.375rem var(--space-2);
}

.ps-not-registered-signout {
  background-color: var(--color-primary);
  color: var(--color-on-primary);
  border: none;
  border-radius: var(--radius);
  padding: var(--space-2) var(--space-3);
  cursor: pointer;
}

/* Startup (waiting for the database) */
.ps-startup {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  min-height: 100vh;
  gap: var(--space-3);
  background-color: var(--color-bg);
  color: var(--color-text);
}

.ps-startup-spinner {
  width: 3rem;
  height: 3rem;
  border: 0.3rem solid var(--color-border);
  border-top-color: var(--color-primary);
  border-radius: 50%;
  animation: ps-startup-spin 0.9s linear infinite;
}

.ps-startup-message {
  margin: 0;
  color: var(--color-text-muted);
}

/* Hidden for the first 2 seconds: a warm database answers well before that, so there is no flash. */
.ps-startup-message-delayed {
  opacity: 0;
  animation: ps-startup-fade-in 0.5s ease-in-out 2s forwards;
}

.ps-startup-retry {
  background-color: var(--color-primary);
  color: var(--color-on-primary);
  border: none;
  border-radius: var(--radius);
  padding: var(--space-2) var(--space-3);
  cursor: pointer;
}

@keyframes ps-startup-spin {
  to { transform: rotate(360deg); }
}

@keyframes ps-startup-fade-in {
  to { opacity: 1; }
}

@media (prefers-reduced-motion: reduce) {
  .ps-startup-spinner { animation-duration: 3s; }
}

/* Toast (Angular <ps-toast>, step P4) */
.ps-toast-container {
  position: fixed;
  top: var(--space-3);
  right: var(--space-3);
  z-index: 1000;
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
}

.ps-toast {
  padding: 0.75rem 1.25rem;
  border-radius: var(--radius);
  border: 1px solid var(--color-border);
  min-width: 18rem;
  box-shadow: var(--shadow);
}

.ps-toast-info {
  background-color: var(--color-info-bg);
  color: var(--color-info-text);
}

.ps-toast-error {
  background-color: var(--color-danger);
  color: var(--color-on-danger);
}

.ps-toast-warning {
  background-color: var(--color-warning-bg);
  color: var(--color-warning-text);
}
```

### 2. Check the contrast of the new colours

Write this script to the session scratchpad (not into the repo) as `contrast.mjs` and run it with
`node contrast.mjs`:

```js
const hex = h => h.replace('#', '').match(/../g).map(x => parseInt(x, 16) / 255);
const lin = c => (c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
const lum = h => { const [r, g, b] = hex(h).map(lin); return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
const ratio = (a, b) => { const [x, y] = [lum(a), lum(b)].sort((p, q) => q - p); return (x + 0.05) / (y + 0.05); };
const pairs = [
  // [label, foreground, background]
  ['light danger btn', '#ffffff', '#b42318'], ['light danger text', '#b42318', '#ffffff'],
  ['light success', '#1e6b34', '#e6f4ea'], ['light warning', '#8a4b00', '#fff4e5'], ['light info', '#1a4fa0', '#e8f0fe'],
  ['light muted', '#5c5c5c', '#ffffff'], ['light primary text', '#9a5b00', '#ffffff'],
  ['dark danger btn', '#000000', '#f97066'], ['dark danger text', '#f97066', '#000000'],
  ['dark success', '#7ee2a0', '#0f2e1a'], ['dark warning', '#ffc266', '#3a2600'], ['dark info', '#9cc2ff', '#0d2345'],
  ['dark muted', '#a3a3a3', '#000000'], ['dark primary text', '#ec9d1e', '#000000'],
];
let bad = 0;
for (const [l, f, b] of pairs) { const r = ratio(f, b); if (r < 4.5) bad++; console.log(`${r >= 4.5 ? 'ok  ' : 'FAIL'} ${r.toFixed(2)}  ${l}`); }
process.exit(bad ? 1 : 0);
```

**Expected:** every line starts with `ok` and the script exits 0. If a pair fails, darken the
foreground (light theme) or lighten it (dark theme) in steps of about 10 % until it passes. Change
the value in **both** dark blocks of `platform.css`, and record the change in the progress file.

### 3. Publish the stylesheet with the package

In `clients/app-client/package.json`:

- change `"files": ["dist"]` to `"files": ["dist", "styles"]`;
- add to `"exports"`, next to `"."`:

```json
    "./styles/platform.css": "./styles/platform.css"
```

- change `"sideEffects": false` to `"sideEffects": ["*.css"]`, so that bundlers do not drop a CSS
  import.

### 4. Token test: `clients/app-client/src/platform-css.test.ts` (new)

```ts
import { describe, it, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const css = readFileSync(resolve(process.cwd(), 'styles/platform.css'), 'utf8');

/** The body of the first block whose selector line contains `selector`. */
function block(selector: string): string {
  const start = css.indexOf(selector);
  expect(start, `selector ${selector}`).toBeGreaterThanOrEqual(0);
  const open = css.indexOf('{', start);
  let depth = 0;
  for (let i = open; i < css.length; i++) {
    if (css[i] === '{') depth++;
    if (css[i] === '}' && --depth === 0) return css.slice(open + 1, i);
  }
  throw new Error('unbalanced');
}

const themed = [
  '--color-bg', '--color-surface', '--color-text', '--color-text-muted', '--color-border',
  '--color-primary-hover', '--color-primary-text', '--color-danger', '--color-on-danger',
  '--color-danger-hover', '--color-success-bg', '--color-success-text', '--color-warning-bg',
  '--color-warning-text', '--color-info-bg', '--color-info-text', '--color-focus', '--color-backdrop',
];

describe('platform.css', () => {
  it.each([
    [":root[data-theme='light']"],
    [":root:not([data-theme='light'])"],
    [":root[data-theme='dark'] {"],
  ])('defines every themed token in %s', selector => {
    const body = block(selector);
    for (const token of themed) expect(body, token).toContain(`${token}:`);
  });

  it('uses no colour literal outside the token blocks', () => {
    const afterTokens = css.slice(css.indexOf('/* ---------- Base ---------- */'));
    expect(afterTokens).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
  });
});
```

The selector `:root[data-theme='light']` first appears in the light block's selector list
(`:root,\n:root[data-theme='light'] {`), which is the intended block. The forced-dark selector has
`{` appended, so it does not match the `:not(...)` one.

### 5. Drift test in each adapter: every `ps-*` class has a style

**Angular:** create `clients/app-client-angular/src/lib/platform-css.spec.ts`:

```ts
import { describe, it, expect } from 'vitest';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join, resolve } from 'node:path';

const css = readFileSync(resolve(process.cwd(), '../app-client/styles/platform.css'), 'utf8');

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap(name => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return sources(path);
    return path.endsWith('.ts') && !path.endsWith('.spec.ts') ? [path] : [];
  });
}

describe('ps-* class hooks', () => {
  it('every ps-* class in a component template is styled in platform.css', () => {
    const used = new Set<string>();
    for (const file of sources(resolve(process.cwd(), 'src/lib'))) {
      for (const m of readFileSync(file, 'utf8').matchAll(/class="([^"]+)"/g)) {
        for (const cls of m[1].split(/\s+/)) if (cls.startsWith('ps-')) used.add(cls);
      }
    }
    expect(used.size).toBeGreaterThan(0);
    const missing = [...used].filter(cls => !css.includes(`.${cls}`));
    expect(missing).toEqual([]);
  });
});
```

**React:** the same test as `clients/app-client-react/src/platform-css.test.ts`. Scan `src`
(skip `*.test.tsx`/`*.test.ts`), match `className="..."` instead of `class="..."`, and read
`../app-client/styles/platform.css`.

If either test reports missing classes, those are real gaps:
- add a rule for each missing class to `platform.css`, under the matching component heading,
  using tokens only;
- if a class is used purely as a test hook and needs no style, add an empty rule with a comment
  (`.ps-tenant-name { /* hook only */ }`).

The toast classes are styled already, although `<ps-toast>` only arrives in P4.

### 6. The starter uses the stylesheet

1. `starters/angular/angular.json`: in **both** places where `"styles": [ "src/styles.scss" ]`
   appears (`build` and, if present, `test`), change it to:

   ```json
   "styles": [
     "node_modules/@patrickschop/app-client/styles/platform.css",
     "src/styles.scss"
   ]
   ```

2. `starters/angular/src/styles.scss`: delete everything that is now in `platform.css`, which is
   the token blocks, the base rules, the building blocks and the `ps-*` rules. What remains is a
   short header comment:

   ```scss
   /*
    * App styles. The design tokens, base styles, building blocks (.btn-*, table, .badge, .card,
    * .form-field, .dialog) and the platform components' styles come from
    * @patrickschop/app-client/styles/platform.css (see angular.json "styles").
    *
    * To rebrand, override the brand tokens here, for example:
    * :root { --color-primary: #0b7285; --color-on-primary: #ffffff; --color-primary-hover: #095c6b; --color-primary-text: #0b7285; }
    */
   ```

   Before deleting, compare the starter's file with `platform.css`. Any rule in the starter that is
   **not** in `platform.css` stays in `styles.scss`.

3. Component styles in the starter (`src/app/**/*.scss` and `styles: [...]` in `.ts` files) are not
   changed in this step.

4. Run `bash starters/sync-to-template.sh` so the template copy follows.

## Verify

```bash
cd /c/Dev/AppPlatform
node "$SCRATCHPAD/contrast.mjs"                      # all ok
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client
(cd clients/app-client && npx vitest run)             # includes platform-css.test.ts
(cd clients/app-client && npm pack --dry-run 2>&1 | grep platform.css)   # prints styles/platform.css
npm run build --prefix clients --workspace @patrickschop/app-client-angular
(cd clients/app-client-angular && npm test)           # includes platform-css.spec.ts
(cd clients/app-client-react && npm test && npm run build)
(cd starters/angular && npm ci && npm test && npm run build)
grep -c "ps-startup-spinner" starters/angular/dist/*/browser/styles-*.css   # 1 or more
(cd apps/Management/WebApp && npm ci && npm test && npm run build)       # unchanged, green
git status --short templates/content/tinyapp/WebApp   # shows the synced changes
```

(`$SCRATCHPAD` is the session scratchpad folder where you wrote `contrast.mjs`.)

**Manual check.** Run `npm start` in `starters/angular`, with SampleApp running as described in the
starter's README, or with no backend: the page still renders. Toggle
`document.documentElement.dataset.theme = 'dark'` in the browser console. The page turns black with
white text, and buttons keep their colours. Note the result in the progress file.

## Done when

- [ ] `platform.css` ships in the `@patrickschop/app-client` package (`npm pack --dry-run` lists it).
- [ ] The token and drift tests pass; contrast is at least 4.5:1 for every new pair.
- [ ] The starter loads the stylesheet through `angular.json`, and its `styles.scss` keeps only what
      is app-specific.
- [ ] The template copy is synced.

## Commit

```
P3: shared platform.css (tokens, building blocks, ps-* styles) in @patrickschop/app-client; starter uses it
```
