# Step M4: One error map, no casts, no token decoding

**Depends on:** M3b.
**Container plan:** M4, M-S3, M-S4.
**Approval needed:** no.

## Goal

The WebApp guesses the error code from four places in a response, and decodes the access token to show
two ids. After this step it uses the platform's `describeApiError` with one map of codes, reads the ids
from the validated account claims, and has no type escapes. CI checks that.

## Files

Relative to `apps/Management/WebApp/src/app` unless the path starts with `.github`.

| File | Change |
|---|---|
| `shared/error-messages.ts` | rewrite |
| `shared/error-messages.spec.ts` | new |
| 6 data pages, `guards/admin.guard.ts` | use `describeError` |
| `pages/accept-invite/accept-invite.component.ts` + `.spec.ts` | simpler error handling |
| `guards/admin.guard.spec.ts` | a real error shape |
| `services/admin.service.ts` | no cast |
| `pages/no-access/no-access.component.ts` + `.html` + `.spec.ts` | claims |
| `.github/workflows/ci.yaml` | lint path |

## Tasks

### 1. `shared/error-messages.ts`: replace the whole file

```ts
import { describeApiError } from '@patrickschop/app-client';

/** Text per error code. The codes are defined in apps/Management/Api/ManagementErrors.cs. */
export const managementMessages: Record<string, string> = {
  not_found: 'This item was not found. It may have been deleted.',
  invalid_app_id: 'The address of this page is not valid.',
  invalid_ids: 'The address of this page is not valid.',
  actor_not_registered: 'Your account is not registered in the management app.',
  cannot_disable_management: 'The management application cannot be disabled',
  role_not_deprecated: 'Only deprecated roles can be deleted',
  role_in_use: 'This role is still assigned to members',
  single_tenant_app: 'Single-tenant applications cannot have additional tenants',
  last_tenant: 'An application must keep at least one tenant',
  default_team: 'The Default team cannot be deleted or renamed',
  last_admin: 'This would leave no administrator',
  team_not_found: 'The selected team no longer exists',
  team_not_in_application: 'The selected team does not belong to this application',
  team_required: 'Select a team',
  invalid_roles: 'One of the selected roles is not available in this application',
  deprecated_role: 'A deprecated role cannot be assigned',
  cross_app_role: 'A role of another application cannot be assigned',
  invitation_expired: 'This invitation has expired. Ask an administrator for a new link.',
  invitation_used: 'This invitation has already been used',
  already_bound: 'This user account is already linked to an identity',
  identity_already_registered: 'Your identity is already registered in the system',
};

/** One sentence for the user about a failed API call. */
export function describeError(error: unknown): string {
  return describeApiError(error, { codeMessages: managementMessages, apiName: 'The management API' });
}
```

### 2. Callers

```bash
cd apps/Management/WebApp
grep -rlE "getErrorMessage|describeFailure" src --include=*.ts | xargs sed -i -E "s/\b(getErrorMessage|describeFailure)\b/describeError/g"
grep -rnE "getErrorMessage|describeFailure" src      # prints nothing
```

### 3. `accept-invite.component.ts`

Replace `handleError` with the text below: the codes are in the map now.

```ts
  private handleError(error: unknown): void {
    this.error.set(describeError(error));
  }
```

In `accept-invite.component.spec.ts`, the first test (`should map 410 status to expiration message`) now
gets the body the API sends since M1b: `{ status: 410, body: { error: 'invitation_expired' } }`. Its
expectation stays. The tests for `identity_already_registered` and `already_bound` stay as they are.

### 4. `guards/admin.guard.spec.ts`

In `sends a lookup failure to the error page, not to /no-access`, the failure gets the shape of a real
`ApiError`, which always has a `body`:

```ts
    const failure = Object.assign(new Error('API error 500'), { status: 500, body: null });
```

The expected URL stays the same.

### 5. `services/admin.service.ts`

`private api = inject(API_CLIENT) as unknown as ApiClient;` becomes `private api = inject(API_CLIENT);`,
and the `import type { ApiClient }` line goes.

### 6. No-access page

`no-access.component.ts`: replace the file with:

```ts
import { Component, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AUTH_CLIENT } from '@patrickschop/app-client-angular';

@Component({
  selector: 'app-no-access',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './no-access.component.html',
  styleUrl: './no-access.component.scss'
})
export class NoAccessComponent {
  private auth = inject(AUTH_CLIENT);
  // From the ID token that MSAL validated. The access token is meant for the API, not for this app.
  private claims = this.auth?.getAccountClaims();

  accountName = this.auth?.getAccount()?.name ?? null;
  authError = this.auth?.getError() ?? null;
  oid = this.claims?.oid ?? null;
  tid = this.claims?.tid ?? null;

  /** AADSTS500011: the account's organisation has not been given access to the app yet. */
  get notConsented(): boolean {
    return !!this.authError?.includes('AADSTS500011');
  }

  switchAccount() {
    void this.auth?.switchAccount();
  }

  signOut() {
    void this.auth?.signOut();
  }

  copyToClipboard(text: string) {
    void navigator.clipboard.writeText(text);
  }
}
```

`no-access.component.html`: both `Loading...` texts become `Not available`.

`no-access.component.spec.ts`: in the `auth` object, replace the `getAccessToken` line with

```ts
      getAccountClaims: () => ({ oid: 'claims-oid', tid: 'claims-tid' }),
      getAccessToken: vi.fn(),
```

and add:

```ts
  it('shows the ids from the account claims and never touches the access token', async () => {
    await create(null);

    const codes = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('code')).map(c => c.textContent);
    expect(codes).toEqual(['claims-oid', 'claims-tid']);
    expect(auth.getAccessToken).not.toHaveBeenCalled();
  });
```

### 7. `shared/error-messages.spec.ts` (new)

```ts
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { describeError, managementMessages } from './error-messages';

/** Codes that only deployers and apps get, never a user of this WebApp. */
const REGISTRY_API_CODES = ['caller_not_allowed', 'key_mismatch', 'invalid_manifest', 'tid_required'];

const source = readFileSync(resolve(process.cwd(), '../Api/ManagementErrors.cs'), 'utf8');
const codes = Array.from(source.matchAll(/public const string \w+ = "([a-z_]+)";/g), m => m[1]);

describe('describeError', () => {
  it('has a text for every code of the API, and no text for a code that does not exist', () => {
    expect(codes.length).toBeGreaterThan(15);
    const expected = codes.filter(code => !REGISTRY_API_CODES.includes(code));
    expect(Object.keys(managementMessages).sort()).toEqual(expected.sort());
  });

  it('uses the text of the code', () => {
    expect(describeError({ status: 409, body: { error: 'last_admin' } })).toBe('This would leave no administrator');
  });

  it('names the API and the status for an unknown code', () => {
    expect(describeError({ status: 500, body: { error: 'surprise' } }))
      .toBe('The management API returned HTTP 500 (surprise).');
  });

  it('says so when the API did not answer', () => {
    expect(describeError(new TypeError('Failed to fetch'))).toBe('The management API could not be reached.');
  });
});
```

If the first test names a code that a later version of `ManagementErrors.cs` has, add its text to the map.

### 8. `.github/workflows/ci.yaml`

In the step `No type escapes in the client libraries, starter and template`, change the name to
`No type escapes in the client libraries, starter, template and Management` and add the path:

```yaml
            starters/angular/src templates/content/tinyapp/WebApp/src apps/Management/WebApp/src \
```

## Verify

Run the "WebApp" block of the README, then from the repository root:

```bash
grep -rnE "@ts-ignore|@ts-expect-error|as unknown as|as any\b" apps/Management/WebApp/src --include=*.ts | grep -v "\.spec\.ts:"   # prints nothing
grep -rn "atob(" apps/Management/WebApp/src          # prints nothing
node .plans/management-update-v1/visual/shoot.mjs .plans/management-update-v1/runs/M4/shots   # 32 of 32
```

**Expected:** 62 tests pass (57 after M3b, plus 4 in `error-messages.spec.ts` and 1 for no-access); the
build has no warnings; both greps print nothing.

## Done when

- [ ] Every user-facing code of `ManagementErrors` has a text, and a test keeps the two in step.
- [ ] No code reads the access token's content.
- [ ] The CI lint covers `apps/Management/WebApp/src`.

## Commit

```
M4: Management error map, typed client tokens, account claims; CI lint covers Management
```
