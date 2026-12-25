# Step M3a: Dialogs, breadcrumb and simple pages on tokens

**Depends on:** M2.
**Container plan:** M3.
**Approval needed:** no.

## Goal

These parts hard-code light colours, so they are unreadable in dark mode. After this step they use the
shared classes and tokens, and the two dialogs work with the keyboard.

## Files

All relative to `apps/Management/WebApp/src`.

| File | Change |
|---|---|
| `styles.scss` | five shared classes |
| `app/shared/breadcrumb.component.ts` | styles |
| `app/shared/confirm-dialog.component.ts` | template, styles, keyboard |
| `app/shared/confirm-dialog.component.spec.ts` | new |
| `app/pages/users/invite-dialog.component.ts` + `.spec.ts` | template, styles, keyboard, selectors |
| `app/pages/no-access/no-access.component.html` + `.scss` | classes, styles |
| `app/pages/error/error.component.html` + `.scss` | classes, styles |
| `app/pages/accept-invite/accept-invite.component.ts` | template classes, styles |

Behaviour of the pages does not change, apart from the dialogs' keyboard handling.

## Tasks

### 1. `styles.scss`: add below the comment

```scss
/* Shared by several pages of this app. */

.btn-sm {
  padding: var(--space-1) var(--space-2);
  font-size: 0.75rem;
}

.tabs {
  display: flex;
  gap: var(--space-2);
  margin: var(--space-4) 0;
  border-bottom: 1px solid var(--color-border);
}

.tabs button {
  padding: var(--space-2) var(--space-3);
  background: none;
  border: none;
  border-bottom: 2px solid transparent;
  color: var(--color-text-muted);
  cursor: pointer;
}

.tabs button.active {
  color: var(--color-primary-text);
  border-bottom-color: var(--color-primary);
}

.notice {
  margin: var(--space-3) 0;
  padding: var(--space-3);
  background-color: var(--color-surface);
  border-left: 4px solid var(--color-danger);
  border-radius: var(--radius-small);
}

.notice p {
  margin: var(--space-2) 0;
}

.notice-warning {
  background-color: var(--color-warning-bg);
  border-left-color: var(--color-primary);
  color: var(--color-warning-text);
}

.notice-detail {
  font-family: monospace;
  font-size: 0.875rem;
  overflow-wrap: anywhere;
}

.centered-page {
  display: flex;
  justify-content: center;
  padding: var(--space-4) 0;
}

.centered-page > .card {
  width: 100%;
  max-width: 32rem;
  padding: var(--space-4);
}
```

### 2. `breadcrumb.component.ts`: replace the `styles`

```ts
  styles: [`
    .breadcrumb {
      display: flex;
      align-items: center;
      gap: var(--space-2);
      margin-bottom: var(--space-3);
      font-size: 0.875rem;
    }
    a {
      text-decoration: none;
    }
    a:hover {
      text-decoration: underline;
    }
    .separator {
      color: var(--color-text-muted);
    }
    .current {
      font-weight: 600;
    }
  `]
```

### 3. `confirm-dialog.component.ts`

Replace the decorator and imports (the inputs, outputs and the two methods stay):

```ts
import { AfterViewInit, Component, ElementRef, input, output, viewChild } from '@angular/core';

@Component({
  selector: 'app-confirm-dialog',
  standalone: true,
  host: { '(document:keydown.escape)': 'onCancel()' },
  template: `
    <div class="dialog-backdrop" (click)="onCancel()">
      <div #panel class="dialog" role="dialog" aria-modal="true" [attr.aria-label]="title()" tabindex="-1"
           (click)="$event.stopPropagation()">
        <h2>{{ title() }}</h2>
        <p class="text-muted">{{ message() }}</p>
        <div class="dialog-actions">
          <button type="button" (click)="onCancel()" class="btn-secondary">{{ cancelLabel() }}</button>
          <button type="button" (click)="onConfirm()" class="btn-danger">{{ confirmLabel() }}</button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .dialog {
      max-width: 25rem;
    }
    .dialog:focus {
      outline: none;
    }
    h2 {
      margin-top: 0;
    }
  `]
})
export class ConfirmDialogComponent implements AfterViewInit {
```

and add to the class:

```ts
  private panel = viewChild.required<ElementRef<HTMLElement>>('panel');

  /** Keyboard users continue inside the dialog, not behind it. */
  ngAfterViewInit(): void {
    this.panel().nativeElement.focus();
  }
```

### 4. `confirm-dialog.component.spec.ts` (new)

```ts
import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmDialogComponent } from './confirm-dialog.component';

function open() {
  const fixture = TestBed.createComponent(ConfirmDialogComponent);
  document.body.appendChild(fixture.nativeElement); // focus works only on attached elements
  const cancelled = vi.fn();
  const confirmed = vi.fn();
  fixture.componentInstance.cancelled.subscribe(cancelled);
  fixture.componentInstance.confirmed.subscribe(confirmed);
  fixture.detectChanges();
  return { element: fixture.nativeElement as HTMLElement, cancelled, confirmed };
}

describe('ConfirmDialogComponent', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('moves the focus into the dialog', () => {
    const { element } = open();
    expect(document.activeElement).toBe(element.querySelector('[role="dialog"]'));
  });

  it('cancels on Escape', () => {
    const { cancelled, confirmed } = open();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(cancelled).toHaveBeenCalledOnce();
    expect(confirmed).not.toHaveBeenCalled();
  });

  it('confirms with the destructive button', () => {
    const { element, confirmed } = open();
    element.querySelector<HTMLButtonElement>('.btn-danger')!.click();
    expect(confirmed).toHaveBeenCalledOnce();
  });
});
```

### 5. `invite-dialog.component.ts`

Template: replace it with the text below. `styles`: replace with the block after it. Add `AfterViewInit`,
`ElementRef` and `viewChild` to the `@angular/core` import, `host: { '(document:keydown.escape)': 'close.emit()' }`
to the decorator, `implements AfterViewInit` to the class, and the same `panel` and `ngAfterViewInit`
members as in task 3.

```html
    <div class="dialog-backdrop" (click)="close.emit()">
      <div #panel class="dialog" role="dialog" aria-modal="true" aria-label="Invitation Link" tabindex="-1"
           (click)="$event.stopPropagation()">
        <h3>Invitation Link</h3>

        <div class="notice notice-warning">
          This link will not be shown again. Anyone who opens it first can claim this user.
        </div>

        <div class="form-field">
          <label for="invite-url">Invitation URL</label>
          <div class="url-input-wrapper">
            <input id="invite-url" [(ngModel)]="urlDisplay" type="text" readonly />
            <button type="button" (click)="copyToClipboard()" class="btn-primary btn-copy">Copy</button>
          </div>
        </div>

        <p><strong>Expires:</strong> {{ expiresUtc }}</p>
        <p class="text-muted">Creating a new link revokes the old one.</p>

        <div class="dialog-actions">
          <button type="button" (click)="close.emit()" class="btn-secondary">Close</button>
        </div>
      </div>
    </div>
```

```ts
  styles: [`
    .dialog:focus {
      outline: none;
    }
    h3 {
      margin-top: 0;
    }
    .url-input-wrapper {
      display: flex;
      gap: var(--space-2);
    }
    .url-input-wrapper input {
      flex: 1;
      min-width: 0;
      font-family: monospace;
      font-size: 0.75rem;
    }
  `]
```

`invite-dialog.component.spec.ts`: `.dialog-overlay` becomes `.dialog-backdrop`, and `.dialog-content`
becomes `.dialog`. Add two tests inside the `describe`:

```ts
  it('closes on Escape', () => {
    vi.spyOn(component.close, 'emit');
    fixture.detectChanges();

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));

    expect(component.close.emit).toHaveBeenCalledOnce();
  });

  it('moves the focus into the dialog', () => {
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();

    expect(document.activeElement).toBe(fixture.nativeElement.querySelector('[role="dialog"]'));
  });
```

### 6. `no-access.component.html` and `.scss`

In the html:

| Old class | New class |
|---|---|
| `no-access-container` | `centered-page` |
| `no-access-content` | `card` |
| `account-info` | `text-muted` |
| `message` with `*ngIf="authError"` | `notice` |
| `message` with `*ngIf="!authError"` | `notice notice-warning` |
| `auth-error` | `notice-detail` |
| `placeholder` (twice) | `text-muted` |
| `sign-out-btn` (first button) | `btn-primary` |
| `sign-out-btn secondary` | `btn-secondary` |

Put the two buttons in `<div class="actions">...</div>`. Replace the scss file with:

```scss
h1 {
  margin-top: 0;
}

.info-item {
  margin-bottom: var(--space-3);

  label {
    display: block;
    margin-bottom: var(--space-1);
    color: var(--color-text-muted);
    font-size: 0.875rem;
  }

  code {
    display: block;
    padding: var(--space-2);
    background-color: var(--color-surface);
    border: 1px solid var(--color-border);
    border-radius: var(--radius-small);
    font-size: 0.75rem;
    word-break: break-all;
    cursor: pointer;
  }

  code:hover {
    border-color: var(--color-primary);
  }
}

.actions {
  display: flex;
  flex-direction: column;
  gap: var(--space-2);
  margin-top: var(--space-4);
}
```

### 7. `error.component.html` and `.scss`

`error-container` → `centered-page`, `error-content` → `card`, `message` → `notice`,
`detail` → `notice-detail`, `retry-btn` → `btn-primary`. Replace the scss file with:

```scss
h1 {
  margin-top: 0;
}
```

### 8. `accept-invite.component.ts`

In the template:

- `class="loading"`, `class="error-container"`, `class="success-container"` and
  `class="preview-container"` each become `class="centered-page"`, with the content of each block inside
  `<div class="card">...</div>`.
- `<p class="error-message">` becomes `<p class="notice">`.
- Remove `class="preview-info"` from its `<div>`.
- In the preview block, put the two buttons in `<div class="actions">...</div>`.

Replace the `styles`:

```ts
  styles: [`
    h2 {
      margin-top: 0;
    }
    .actions {
      display: flex;
      gap: var(--space-2);
      margin-top: var(--space-4);
    }
  `]
```

## Verify

Run the "WebApp" block of the README, then from the repository root:

```bash
cd apps/Management/WebApp/src/app
grep -nEi "#[0-9a-f]{3,8}\b|\b(white|black)\b[^-]|rgba?\(|[0-9]px" shared/*.ts pages/no-access/*.scss pages/error/*.scss \
  pages/accept-invite/accept-invite.component.ts pages/users/invite-dialog.component.ts | grep -vE "(1|2|4)px solid"   # prints nothing
cd - && node .plans/management-update-v1/visual/shoot.mjs .plans/management-update-v1/runs/M3a/shots
```

**Expected:** 55 tests pass (50 after M2, plus 3 for the confirm dialog and 2 for the invite dialog); the
build has no warnings; the grep prints nothing; 32 screenshots.

## Done when

- [ ] Both dialogs take the focus, and Escape closes them (tested).
- [ ] No colour value is left in the files of this step.

## Commit

```
M3a: Management dialogs and simple pages use the platform design system
```
