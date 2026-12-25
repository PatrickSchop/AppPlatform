# Step M5: Required settings and plan documents

**Depends on:** M4.
**Container plan:** M5, M6, M-S2.
**Approval needed:** no. No database, infrastructure or app setting changes (M-S2).

## Goal

The settings that M1a made mandatory are visible in `appsettings.json` and explained in the operator
runbook, and the older plan documents point to the current state.

## Files

| File | Change |
|---|---|
| `apps/Management/appsettings.json` | all `registry` keys |
| `docs/multi-tenancy.md` | operator runbook |
| `.plans/multi-tenancy-v1.md` | note in D7 |
| `.plans/multi-tenancy-v1-progress.md` | the open review entry |

## Tasks

### 1. `apps/Management/appsettings.json`

```json
  "registry": {
    "trustedTenantId": "",
    "trustedDeployers": [],
    "publicBaseUrl": "",
    "invitationLifetimeMinutes": 10080
  }
```

### 2. `docs/multi-tenancy.md`, "Operator runbook"

After the paragraph that ends with `not the ones `az` reports.`, add:

```markdown
The management app needs these app settings, and does not start without them outside Development. The
start error names the setting that is missing or wrong.

| App setting | Value |
|---|---|
| `registry__trustedTenantId` | id of the Entra tenant whose principals may register apps and look up memberships |
| `registry__trustedDeployers__0`, `__1`, ... | object id of each principal that deploys apps; at least one |
| `registry__publicBaseUrl` | public `https` address of the management app; invitation links start with it |
| `registry__invitationLifetimeMinutes` | optional; how long an invitation link works, 60 to 43200, default 10080 (7 days) |

`--migrate` and `--bootstrap-admin` do not check them: they run on the deploy runner, which does not have
the app settings.

The management database runs on the free serverless offer. It pauses when idle, so the first request
after a pause can take up to a minute. If the monthly free allowance runs out it stays paused until the
next month, and apps can then no longer look up memberships once their cached answers expire. Whoever
redeploys `infra/app.bicep` for it by hand passes `sqlFreeOffer=true`; the default is the `Basic` SKU.
```

### 3. `.plans/multi-tenancy-v1.md`, D7

After the "Front-end" bullet's list of pages (before `- **Deployed** through`), add:

```markdown
  - *Update (2026-12):* the UI was built from scratch because the platform had no design system then. Since
    [management-update-v1.md](management-update-v1.md) it uses the platform's stylesheet and shared
    components.
```

### 4. `.plans/multi-tenancy-v1-progress.md`

At the end of the paragraph under `## Next` that ends with `is still` / `pending.`, add:

```markdown

**Update (2026-12):** that final review was replaced by two reviews: step P11 of
[platform-update-v1.md](platform-update-v1.md) for the platform (done, record in
`platform-update-v1/P11-review.md`) and step M7 of [management-update-v1.md](management-update-v1.md) for
the management app. MT-16 (Gate F) stays obsolete.
```

Do not change other text in that file.

## Verify

```bash
node -e "JSON.parse(require('fs').readFileSync('apps/Management/appsettings.json','utf8'));console.log('json ok')"
grep -c "registry__" docs/multi-tenancy.md        # 7 or more
```

Run the ".NET" block of the README: all tests pass, 0 warnings.

## Done when

- [ ] The four settings are in `appsettings.json` and in the runbook.
- [ ] Both older plan documents point to this plan.

## Commit

```
M5: document the management app's required settings; older plans point to the update
```
