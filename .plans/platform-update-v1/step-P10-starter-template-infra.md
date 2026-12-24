# Step P10: Starter, template and infra adopt P1–P9

**Depends on:** P9.
**Container plan:** A4, A6, S1.1, S1.4.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

P1–P9 added the pieces. This step puts them where new apps get them:

- the Angular starter waits for the database;
- the document title follows the app's configuration;
- the template's Angular build is actually tested;
- bicep turns the database probe on only for serverless databases (S1.1) and can alert before the
  free allowance runs out (S1.4);
- provisioning and template docs explain the free serverless database.

It also updates the React starter's step document (v1 Step 27, not built yet).

## Tasks

### 1. Starter: wait for the database (P1)

In `starters/angular`:

**`src/app/app.config.ts`:**

```ts
import { provideRouter, withDisabledInitialNavigation } from '@angular/router';
// ...
    // The first navigation waits for the database (see AppComponent): the route guards query it,
    // and a serverless database may be resuming from a pause.
    provideRouter(routes, withDisabledInitialNavigation()),
```

**`src/app/app.ts`:** add `DatabaseStatusService` and `StartupComponent` from
`'@patrickschop/app-client-angular'`. Add `StartupComponent` to `imports`, then:

```ts
  protected readonly db = inject(DatabaseStatusService);

  constructor() {
    void this.db.start();
  }
```

**`src/app/app.component.html`:** wrap everything except `<ps-toast />` in

```html
@if (db.status() === 'ready') {
  ...the existing shell, unchanged...
} @else {
  <ps-startup [message]="title + ' is starting up.'" />
}
```

`title` already exists on `AppComponent` (`inject(ConfigService).get<string>('title', 'App')`). Keep
`<ps-toast />` outside the `@if`, so that toasts can show during startup.

**`src/app/app.spec.ts`:** the existing tests create `AppComponent`. Provide `API_CLIENT` with a
`get` that resolves `{ status: 'ok', database: 'skipped' }`, and spy on
`Router.initialNavigation`. Add two tests:
- with `database: 'unavailable'` forever (`DATABASE_WAIT_OPTIONS` = `{ delaysMs: [1], timeoutMs: 20 }`):
  the component renders `.ps-startup`, and after the timeout `.ps-startup-retry`, and never the
  shell;
- with `ok`: the shell renders and `initialNavigation` was called once.

Look at `apps/Management/WebApp/src/app/app.spec.ts`. Its tests from commit 90f7a48 do the same and
can be adapted.

### 2. Document title from configuration (A6)

- `clients/app-client/src/config.ts`: add `title?: string;` to the `AppConfig` interface. Check
  whether it is there already.
- `clients/app-client-angular/src/lib/provide-app-platform.ts`, in `initializeClient`, after
  `client = await clientPromise;`:

  ```ts
  // The configured app title names the browser tab; index.html's <title> is only the fallback.
  if (client.config.title && typeof document !== 'undefined') {
    document.title = client.config.title;
  }
  ```

- `clients/app-client-react/src/provider.tsx`: the same, in `initialize` after `setClient(...)`.
- Add a test in each adapter: a config with `title: 'X'` sets `document.title` to `'X'`. Mock
  `createPlatformClient` or `loadConfig` the way the existing `provide-app-platform.spec.ts` and
  React provider tests do.
- `starters/angular/src/index.html`: `<title>App</title>`. `sync-to-template.sh` replaces
  `Angular Starter`; update that `sed` line in the script so it no longer touches `index.html` (the
  fallback `App` is fine everywhere), but keep it replacing `configuration.json`.

### 3. Template: build the Angular variant in the template test

`templates/test-template.sh` checks the generated `WebApp/` files but never builds them. The copy
also has no lockfile. Add, at the end of the `=== --frontend angular` block, before its `echo "ok"`:

```bash
# Build the generated web app against the client libraries of this checkout, packed as tarballs,
# the same way the NuGet packages come from a local feed.
if command -v npm >/dev/null 2>&1; then
  for pkg in app-client app-client-angular; do
    if [ "$pkg" = app-client-angular ]; then dir="$repo/clients/$pkg/dist"; else dir="$repo/clients/$pkg"; fi
    [ -d "$dir" ] || fail "build the client libraries first (missing $dir)"
    (cd "$dir" && npm pack --pack-destination "$work/npm" >/dev/null) || fail "npm pack $pkg failed"
  done
  core_tgz="$(ls "$work"/npm/patrickschop-app-client-[0-9]*.tgz | head -1)"
  ng_tgz="$(ls "$work"/npm/patrickschop-app-client-angular-*.tgz | head -1)"
  (cd "$app/WebApp" \
    && rm -f .npmrc \
    && npm pkg set "dependencies.@patrickschop/app-client=file:$core_tgz" "dependencies.@patrickschop/app-client-angular=file:$ng_tgz" \
    && npm install --no-audit --no-fund >"$work/npm-install.log" 2>&1 \
    && npm run build >"$work/npm-build.log" 2>&1) \
    || { tail -30 "$work/npm-install.log" "$work/npm-build.log" 2>/dev/null; fail "generated WebApp does not build"; }
  exists "$app/WebApp/dist/TTangular/browser/index.html"
else
  echo "npm not found: skipping the WebApp build"
fi
```

- `mkdir -p "$work/npm"` before the loop.
- `npm pack` needs the `files` list to include `styles` (P3 did that).
- Check the dist folder name. The template's `angular.json` project name may not be `TTangular`.
  Look at `app-build.yaml`'s `frontend_dist_path: dist/WebApp/browser` in the template's
  `deploy.yaml` and use the same path (`$app/WebApp/dist/WebApp/browser/index.html`) if that is what
  the build produces.
- CI's `template` job must build the client libraries before running the script. In
  `.github/workflows/ci.yaml`, find the job with the step "Test the tinyapp template". If it has no
  Node setup, add `actions/setup-node` (same version as the frontend job) and the line
  `npm ci --prefix clients && npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular`
  before the script.

### 4. Bicep: probe only serverless databases (S1.1)

In `infra/app.bicep`:

1. Add near the other `var`s:

   ```bicep
   // Only a serverless database pauses; only then does /api/health need to report whether it answers.
   // The probe is anonymous (see docs/security.md), so it stays off for provisioned databases.
   var databaseIsServerless = sqlFreeOffer || startsWith(sqlSkuName, 'GP_S_')
   ```

2. Replace the `health__checkDatabase` app setting object with:

   ```bicep
           {
             name: 'health__checkDatabase'
             value: databaseIsServerless ? 'true' : 'false'
           }
   ```

### 5. Bicep: optional alert on the free allowance (S1.4)

1. `infra/modules/database.bicep`: add `output databaseId string = database.id`.
2. `infra/app.bicep`: add the parameter

   ```bicep
   @description('Email for an alert when the free offer allowance (vCore seconds) is nearly used up. Empty disables the alert. Only used with sqlFreeOffer.')
   param freeOfferAlertEmail string = ''
   ```

   and, after the `database` module:

   ```bicep
   resource freeOfferActionGroup 'Microsoft.Insights/actionGroups@2023-01-01' = if (sqlFreeOffer && !empty(freeOfferAlertEmail)) {
     name: 'ag-${appName}-sqlfree'
     location: 'global'
     properties: {
       groupShortName: 'sqlfree'
       enabled: true
       emailReceivers: [
         { name: 'owner', emailAddress: freeOfferAlertEmail, useCommonAlertSchema: true }
       ]
     }
   }

   resource freeOfferAlert 'Microsoft.Insights/metricAlerts@2018-03-01' = if (sqlFreeOffer && !empty(freeOfferAlertEmail)) {
     name: 'alert-${appName}-sqlfree-low'
     location: 'global'
     properties: {
       description: 'Less than 20% of the monthly free vCore seconds remain; when they run out the database pauses until next month.'
       severity: 2
       enabled: true
       scopes: [ database.outputs.databaseId ]
       evaluationFrequency: 'PT1H'
       windowSize: 'PT1H'
       criteria: {
         'odata.type': 'Microsoft.Azure.Monitor.SingleResourceMultipleMetricCriteria'
         allOf: [
           {
             name: 'freeRemaining'
             metricName: 'free_amount_remaining'
             operator: 'LessThan'
             threshold: 20000
             timeAggregation: 'Minimum'
             criterionType: 'StaticThresholdCriterion'
           }
         ]
       }
       actions: [ { actionGroupId: freeOfferActionGroup.id } ]
     }
   }
   ```

   **The metric name must be checked before committing.** If you have Azure access and a free-offer
   database, run
   `az monitor metrics list-definitions --resource <database resource id> --query "[].name.value"`
   and confirm that `free_amount_remaining` is listed. If it is not, use the listed name for
   remaining free vCore seconds. If you have no access, keep `free_amount_remaining`, and write in the
   progress file that the name is **unverified** and must be checked at the first deployment that sets
   `freeOfferAlertEmail`. The threshold 20 000 is 20 % of the 100 000 monthly vCore seconds.

3. `az bicep build --file infra/app.bicep --stdout > /dev/null` must succeed (CI runs it too).

### 6. Parameters and docs

- `infra/main.bicepparam`: add commented lines that document the options:

  ```bicep
  // Database. Default: Basic (provisioned, never pauses). For a zero-idle-cost database use the free
  // serverless offer (only at creation; it auto-pauses after an hour idle and takes up to a minute to
  // resume, during which the web app shows its startup screen). See docs/provisioning.md.
  // param sqlSkuName = 'Basic'
  // param sqlFreeOffer = true
  // param freeOfferAlertEmail = 'you@example.com'
  ```

- `docs/provisioning.md`: add a section "Free serverless database", stated plainly:
  - **What:** the Azure SQL free offer, 100 000 vCore seconds and 32 GB a month; `sqlFreeOffer=true`.
    It can only be chosen when the database is **created**, and a paid database cannot be switched
    to it.
  - **Pausing:** it pauses after 60 minutes without connections. The first connection afterwards
    fails while it resumes, which takes up to a minute. The deploy retries `--migrate` exit code 3,
    and the web app shows its startup screen (`<ps-startup>`) until `/api/health` reports
    `database: ok`.
  - **When the allowance runs out** it pauses until the next month (`freeLimitExhaustionBehavior:
    AutoPause`). Set `freeOfferAlertEmail` to be warned at 20 % remaining.
  - **Risk:** anyone can keep it awake through the anonymous health endpoint or any endpoint (any
    Microsoft account can sign in). The health probe is cached to limit this (one connection per
    30 s at most), but an app that must not be stoppable this way should use a provisioned SKU.
    Link to `docs/security.md`.
  - `health__checkDatabase` is set by bicep only for serverless databases.
- `templates/content/tinyapp/docs/deployment.md` and `templates/content/tinyapp/README.md`: a short
  paragraph with the same choice (Basic default, free serverless optional), and a link to the
  platform's `docs/provisioning.md` on GitHub. Use the same link style the file already uses for
  other platform docs.
- `docs/security.md`: a section "Anonymous health endpoint and serverless databases" with S1 from the
  container plan, condensed: what the probe does, cache and single flight, off for provisioned
  databases, the residual keep-awake risk, and the recommendation.

### 7. React starter step document

Edit `.plans/tiny-app-platform-v1/step-27-react-starter.md`. Add a section "Use the platform pieces
from platform-update-v1" that requires:

- `<StartupGate>` around the routes (P1);
- `@patrickschop/app-client/styles/platform.css` imported once in `main.tsx` (P3);
- `describeApiError` for error text (P4);
- `useApi()` and `useAuth()` returning `PlatformApi`/`PlatformAuth` with no casts (P9);
- the document title comes from configuration (this step).

Replace `@PS/` with `@patrickschop/` in that document.

### 8. Sync the template

Run `bash starters/sync-to-template.sh` after tasks 1–2.

## Verify

```bash
cd /c/Dev/AppPlatform
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular
(cd clients/app-client && npx vitest run)
(cd clients/app-client-angular && npm test)
(cd clients/app-client-react && npm test && npm run build)
(cd starters/angular && npm ci && npm test && npm run build)
(cd apps/Management/WebApp && npm ci && npm test && npm run build)
az bicep build --file infra/app.bicep --stdout > /dev/null && echo BICEP-OK
dotnet build AppPlatform.slnx -c Release && dotnet test AppPlatform.slnx -c Release --no-build
bash templates/test-template.sh     # now also builds the generated WebApp
```

**Expected:**
- all exit 0, and `BICEP-OK` is printed;
- the template test ends with `All tenancy variants and the Angular front-end are as expected.`, and
  its log does not say `skipping the WebApp build`.

**Manual run (record the result in the progress file):**
1. Start SampleApp (`func start` in `samples/SampleApp`, Azurite running) with
   `health__checkDatabase=true` set in `local.settings.json` **temporarily**, and LocalDB **stopped**
   (`sqllocaldb stop MSSQLLocalDB`).
2. `npm start` in `starters/angular` and open it. You should see the spinner, then the message after
   2 seconds.
3. `sqllocaldb start MSSQLLocalDB`. Within about 5 seconds the app shell appears.
4. Stop LocalDB again, reload, and wait 3 minutes: the failed state with "Try again".
5. Revert the temporary `local.settings.json` change (`git diff samples/` must be empty).

If `func`, Azurite or LocalDB is not available, write "manual run skipped: <reason>".

## Done when

- [ ] The starter waits for the database, with tests; the template copy is synced.
- [ ] `document.title` follows `config.title` in both adapters, with tests.
- [ ] The template test builds the generated WebApp, locally and in CI.
- [ ] Bicep sets `health__checkDatabase` only for serverless databases and has the optional alert;
      the metric name is verified or recorded as unverified.
- [ ] Provisioning, security and template docs describe the free serverless database and its risk.
- [ ] The step-27 document requires the new pieces.

## Commit

```
P10: starter waits for the database; title from config; template builds its WebApp; serverless-only health probe and free-offer alert
```
