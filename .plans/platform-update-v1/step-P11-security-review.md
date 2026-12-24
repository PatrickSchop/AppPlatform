# Step P11: FINAL platform security review

**Depends on:** P10.
**Container plan:** S6.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

`multi-tenancy-v1` deferred its code review to a "FINAL" pass that never ran
(`.plans/multi-tenancy-v1-progress.md`, notes under MT-09 and MT-10). This step runs the platform
half of that review, plus a review of everything this plan changed, and fixes what it finds. The
management half is step M7 of `management-update-v1.md`.

**Review only, no new features.** A finding is either fixed in this step with a regression test, or
recorded in the progress file with a reason it is not fixed.

## Scope

### Files

| # | File | What to look for |
|---|---|---|
| 1 | `src/PS.AppPlatform/Tenancy/ManagementApiTenantDirectory.cs` | token scope and audience (`{audience}/.default`), token cache refresh before expiry and thread safety (`_tokenLock`), the URL built from `identity.ObjectId`/`IssuerTenantId` (escaped?), handling of non-success responses (fail closed: never "no memberships" on 5xx), timeout |
| 2 | `src/PS.AppPlatform/Tenancy/CachingTenantDirectory.cs` | cache key includes both `oid` and `tid`; negative results cached shorter; stale-if-error cannot serve another user's entry; DI scope disposed only after the lookup (the Gate E fix); unbounded growth of `_cache` (memory DoS by many identities) |
| 3 | `src/PS.AppPlatform/Tenancy/RegisterCommand.cs` | which credential it uses, what it sends, that it fails the deploy on non-2xx, no secrets printed |
| 4 | `src/PS.AppPlatform/Tenancy/TenantResolver.cs` | the `X-Tenant-Id` header is validated against memberships every time; a malformed GUID is rejected, not thrown; roles are **replaced** (token role claims removed), not merged; `[TenantOptional]` endpoints get no tenant from an unvalidated header |
| 5 | `src/PS.AppPlatform/Auth/FunctionAuthorizationMiddleware.cs` | default deny: a function with no attribute requires authentication; `[AllowAnonymous]` and `anonymousFunctions` lookup cannot be bypassed by function-name tricks; CORS runs first and does not reflect arbitrary origins with credentials; tenant resolution happens before authorization |
| 6 | `src/PS.AppPlatform/Auth/CorsMiddleware.cs` | allowed origins come from configuration; `Access-Control-Allow-Credentials` only with explicit origins |
| 7 | `src/PS.AppPlatform/Data/TenantSaveChangesInterceptor.cs`, `TenantQueryFilterConvention.cs`, `TenantScope.cs` | `Added` entities stamped with the current tenant even if the caller set another `TenantId`; `Modified`/`Deleted` of another tenant's row throws; fail closed with no tenant |
| 8 | `src/PS.AppPlatform/Endpoints/HealthEndpoints.cs`, `DatabaseHealthProbe.cs` | S1 as implemented in P2/P5: cache and single flight, no exception text |
| 9 | `src/PS.AppPlatform/Hosting/MigrateCommand.cs`, `Data/ConnectionProbe.cs` | S5 as implemented in P2: `Reason` only on the console, never in HTTP |
| 10 | `src/PS.AppPlatform/Endpoints/DatabaseEndpoints.cs` | migration over HTTP is off by default and needs auth; P5 removed leaks |
| 11 | `src/PS.AppPlatform/StaticContent/*` | path traversal in the SPA fallback (`..`, encoded `%2e%2e`, backslashes); content type from extension only |
| 12 | `clients/app-client-angular/src/lib/auth-interceptor.ts` | the token is never sent cross-origin or to `/configuration.json`; prefix checks cannot be fooled (`/api` versus `/apix`, `//evil.test/api`) |
| 13 | `clients/app-client/src/tenant-session.ts`, `components/tenancy/safe-return-url.ts` | the stored tenant is per app and per account; the return URL cannot leave the app |
| 14 | `clients/app-client/src/database-wait.ts` | no unbounded polling (S2) |

### Out of scope

`apps/Management/**` (the management plan's M7 covers it), StockAnalysis, and infra beyond what
P10 changed.

## Tasks

### 1. Run the review

1. Ask the operator to run `/code-review high` with this target and focus text, or run it yourself
   if you can invoke skills:

   > Target: the files in the table in `.plans/platform-update-v1/step-P11-security-review.md`.
   > Focus: security and correctness. Use the "What to look for" column as the checklist.

   If no review command is available, review the files yourself, one row at a time, against the
   "What to look for" column.
2. Write the raw findings to `.plans/platform-update-v1/P11-review.md`. For each finding:
   - id (R1, R2, …);
   - file:line;
   - what is wrong;
   - a concrete failure scenario (input, then wrong result);
   - severity (high / medium / low);
   - verdict: **confirmed** (you reproduced it or the code clearly does it) or **rejected** (with
     the reason).

### 2. Confirm before fixing

For each finding, write a failing test first:
- a unit test where the code allows it;
- otherwise a test through the middleware pipeline, as `AuthorizationTests.cs` and
  `TenantResolutionTests.cs` do. Follow the v1 §5 lesson: assert behaviour (status codes, rows
  visible), not construction.

A finding whose test cannot fail is **rejected**. Mark it so in `P11-review.md`.

### 3. Fix

Fix each confirmed finding in the smallest way that makes its test pass, without changing public
APIs unless the finding requires it.

**Expected candidates.** These are not confirmed findings, only places to look hard:
- **`CachingTenantDirectory` growth.** Entries are never evicted, so a stream of distinct
  authenticated identities grows memory. Under the `common` audience anyone with a Microsoft account
  can produce new identities. If confirmed, bound the cache (for example, evict expired entries on
  write, or cap the size) and test that the size stays bounded after N distinct identities.
- **`ManagementApiTenantDirectory` URL building.** If `ObjectId`/`IssuerTenantId` are inserted
  without `Uri.EscapeDataString` and are not validated as GUIDs, a crafted token claim could alter
  the registry URL path. Tokens are signed by Entra, so exploitability is low, but validating them as
  GUIDs is cheap.
- **Interceptor prefix check.** `reqUrl.startsWith(apiRoot)` with `apiRoot = '/api'` also matches
  `/apix/...`. Compare against `apiRoot + '/'` or an exact match.

### 4. Record the open item that cannot be closed here

Add to the progress file:

> Open (not closable without a real deployment): the issuer check for **managed-identity** tokens
> calling the management registry has never run against Azure (Gate E observation). It is first
> exercised by an app deploy with `register: true`. Verify then that the registry accepts the
> app's managed identity and rejects another identity's token.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release && dotnet test AppPlatform.slnx -c Release --no-build
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular
(cd clients/app-client && npx vitest run)
(cd clients/app-client-angular && npm test)
(cd clients/app-client-react && npm test)
(cd starters/angular && npm test && npm run build)
(cd apps/Management/WebApp && npm test && npm run build)
```

**Expected:**
- all green;
- `P11-review.md` lists every finding with a verdict;
- every confirmed finding has a test that fails without its fix. To show this, temporarily revert
  each fix and run its test. Record "fails without fix: yes" per finding.

## Done when

- [ ] Every file in the scope table was reviewed against its checklist.
- [ ] `P11-review.md` records all findings with verdicts.
- [ ] Every confirmed finding is fixed with a regression test, or recorded as not fixed with a reason.
- [ ] The managed-identity open item is in the progress file.

## Commit

```
P11: FINAL platform security review; confirmed findings fixed with regression tests
```

Add one line per fixed finding to the commit body (`R3: CachingTenantDirectory bounded`).
