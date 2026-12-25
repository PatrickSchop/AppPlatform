# P11: FINAL platform security review

Record of step P11 (see [step-P11-security-review.md](step-P11-security-review.md)). Raw reports are in `runs/FINAL/` (git-ignored).

## Method

- Two read-only reviewers covered the 14 scope rows: `12-review-a` (rows 1 to 7) and `13-review-b` (rows 8 to 14).
- The planner (`14-plan`) verified every finding against the code and wrote a failing test for each confirmed one.
- Fixes: `15-exec-P11a-a1` (R1, R2) and `16-exec-P11b-a1` (R3). Status review `17-verify`: ACHIEVED.
- Tests after the fixes: platform 250 passed, Management 49 passed, core 82, Angular 56, React 24, starter 9, Management WebApp 47; 0 warnings.

## Findings and verdicts

| ID | Source | File:line | Verdict | Severity | Reason and fix |
|---|---|---|---|---|---|
| R1 | review-a | `src/PS.AppPlatform/Tenancy/CachingTenantDirectory.cs:22,158` | CONFIRMED | medium | `_cache` is a `ConcurrentDictionary` with no size cap, no TTL sweep, no eviction of successful entries. `GetOrAdd` (line 158) adds entries; they are only removed on fetch failure (lines 148, 168) or explicit `Evict` (line 173). Under `common` audience, distinct identities grow memory without bound. |
| R2 | review-a | `src/PS.AppPlatform/Tenancy/ManagementApiTenantDirectory.cs:42` | CONFIRMED | low | `identity.ObjectId` and `identity.IssuerTenantId` are raw strings from JWT claims (`ClaimsPrincipalIdentityExtensions.cs:14-15`), stored as `string` in `IdentityKey` (`ITenantDirectory.cs:3`). Inserted into URL via string interpolation without `Uri.EscapeDataString` or GUID validation. A non-GUID `oid` like `../admin` would alter the URL path. Exploitability is low (Entra tokens carry GUIDs), but validation is cheap. |
| R3 | review-b | `clients/app-client-angular/src/lib/auth-interceptor.ts:21` | CONFIRMED | medium | `reqUrl.startsWith(apiRoot)` with `apiRoot = '/api'` matches `/apix/...`. The Bearer token would be attached to any same-origin URL sharing the prefix. Fix: check `startsWith(apiRoot + '/')` or exact match. |

## Rows reviewed with no finding

All other rows were reviewed (see the reviewer reports in `runs/FINAL/`); the planner confirmed no further findings.

## Open item (cannot be closed without a real deployment)

The issuer check for managed-identity tokens calling the management registry has never run against Azure (Gate E observation). It is first exercised by an app deploy with `register: true`. Verify then that the registry accepts the app's managed identity and rejects another identity's token.
