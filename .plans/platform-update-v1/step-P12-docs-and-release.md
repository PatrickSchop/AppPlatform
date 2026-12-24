# Step P12: Plan documents and release 0.3.0

**Depends on:** P11.
**Container plan:** A7, P12.
**Working directory:** `C:\Dev\AppPlatform`.

## Goal

The v1 plan describes a platform from before the Management app. Bring it up to date, then release
everything this plan built as **0.3.0**. The management plan starts after this step.

**The release is outward-facing:** it publishes packages to GitHub Packages and creates a public
tag and release. **Ask the operator for confirmation before task 4.** Do not create the release
without an explicit "yes".

## Tasks

### 1. `.plans/tiny-app-platform-v1.md`

1. **§4.1a, the security model.** After the paragraph that lists `StaticContent`, `GetHealth` and
   `GetWebAppConfiguration` as `[AllowAnonymous]`, add:

   > Since platform-update-v1, `GetHealth` can also report whether the database answers
   > (`health:checkDatabase`, set by bicep only for serverless databases). That check is
   > anonymous by necessity: the SPA waits on it before sign-in. It is cached and single-flight per
   > instance, and the residual risk (keeping a serverless database awake) is documented in
   > `docs/security.md`.

2. **§9, out of scope.** Replace the multi-tenancy bullet's "Now planned as a follow-on" with:
   "Done in [multi-tenancy-v1.md](multi-tenancy-v1.md) (2026-10), validated by the Management app."
3. **New §10 "Post-validation changes"** at the end:

   ```markdown
   ## 10. Post-validation changes

   The Management app (multi-tenancy-v1) was the first real app on the platform. What it taught was
   folded back by [platform-update-v1.md](platform-update-v1.md) (release 0.3.0):

   | Area | Where it lives now |
   |---|---|
   | Command line (`--migrate`, `--register`, `--bootstrap-admin`) | `PlatformCommandLine`; exit code 3 = database temporarily unavailable, retried by `app-deploy.yaml` |
   | Multi-tenancy | `PS.AppPlatform.Tenancy`, `AddTenantDirectory<T>()`, docs/multi-tenancy.md |
   | Waiting for a paused database | `/api/health` `database` field (cached probe); `waitForDatabase`, `<ps-startup>`, `<StartupGate>` |
   | Free serverless database | `infra/app.bicep` `sqlFreeOffer`, `freeOfferAlertEmail`; docs/provisioning.md |
   | Design system | `@patrickschop/app-client/styles/platform.css` |
   | Shared UI | `ToastService`/`<ps-toast>`, `describeApiError` |
   | Error contract | `{ error, message? }`, `PlatformErrors`; docs/creating-an-app.md |
   | Fail-closed configuration | `AddValidatedOptions<T>()` |
   | Typed client tokens | `PlatformApi`, `PlatformAuth`, `getAccountClaims()` |
   | In-repo apps | `build/InRepoApp.targets` |
   ```

4. **The npm scope.** Replace `@PS/` with `@patrickschop/` in `tiny-app-platform-v1.md` and in every
   file under `.plans/tiny-app-platform-v1/`:

   ```bash
   grep -rl "@PS/" .plans/tiny-app-platform-v1.md .plans/tiny-app-platform-v1/ | xargs sed -i 's#@PS/#@patrickschop/#g'
   grep -rn "@PS/" .plans/tiny-app-platform-v1.md .plans/tiny-app-platform-v1/   # prints nothing
   ```

   Leave `multi-tenancy-v1` documents and run logs alone; they are history.

### 2. `.plans/tiny-app-platform-v1-progress.md`

Replace the closing "## Next" section with:

```markdown
## State after platform-update-v1 (<date>)

- Steps 01–26: done. Step 26 (Angular starter) was updated by platform-update-v1 (database wait,
  shared stylesheet and toast, no casts).
- Step 27 (React starter): not started. Its step document now requires the platform-update-v1 pieces.
- Step 28 / Gate C: not run; it needs the React starter. The Angular half is exercised by the
  template test (generated WebApp builds) and by the Management app in production.

## Next

Step 27 — React starter.
```

### 3. Docs check

- `docs/versioning.md`: add a "0.3.0" note under the release process. Say that it changes the
  response body of the task endpoints and the database endpoint (`error` is now a code, P5), and
  that it is allowed in a 0.x minor per this policy.
- Confirm that `docs/security.md` has the sections added in P5 (error responses) and P10
  (anonymous health endpoint). Add whatever is missing.
- `README.md` (repo root): if it lists the client packages or docs, add `platform.css` and link
  `docs/security.md`. One line each; do not restructure it.

### 4. Release 0.3.0 (ask first)

**Before anything else in this task, ask the operator:**

> Ready to release 0.3.0: this pushes the version bump, creates tag `v0.3.0` and a GitHub release,
> which triggers `publish.yaml` and publishes 3 NuGet and 3 npm packages to GitHub Packages. Go ahead?

Only continue on an explicit yes.

1. Bump the versions:
   - `Directory.Build.props`: `<VersionPrefix>0.3.0</VersionPrefix>`;
   - `clients/app-client/package.json`, `clients/app-client-angular/package.json` and
     `clients/app-client-react/package.json`: `"version": "0.3.0"`;
   - in the two adapters, the peer dependency `"@patrickschop/app-client": "^0.3.0"`;
   - `templates/content/tinyapp/.template.config/template.json`: `PlatformVersion` `defaultValue`
     `"0.3.0"`;
   - run `npm install --prefix clients` to refresh `clients/package-lock.json`;
   - run `bash starters/sync-to-template.sh` (the template's `package.json` gets `^0.3.0`).
2. Full check: everything in "Verify" below.
3. Commit, using the message at the end of this step, and push. Wait for CI to pass
   (`gh run watch` or `gh run list --branch main --limit 3`).
4. Create the release. It triggers `publish.yaml` through `on: release: published`. **Do not also run
   it by `workflow_dispatch`**, or it publishes twice and the second run fails on existing versions.

   ```bash
   gh release create v0.3.0 --target main --title "0.3.0" --notes-file <notes>
   ```

   Write the notes file in the scratchpad (not in the repo) from this outline:
   - **New:** waiting for a paused database (client + `/api/health`); shared stylesheet; toast;
     `describeApiError`; `AddValidatedOptions`; `AddTenantDirectory`; typed tokens and
     `getAccountClaims`; free-offer alert.
   - **Changed (breaking for response bodies):** error responses are `{ error: "<code>", message? }`;
     task and database endpoints no longer put sentences in `error`; no exception text in responses.
   - **Fixed:** `--migrate` returns 3 only for transient connection failures; targets file name.
   - **Upgrade:** set `preserveSymlinks` when linking the clients with `file:`; load `platform.css`.
5. Watch the publish run: `gh run list --workflow publish.yaml --limit 1`, then
   `gh run watch <id>`. It must succeed.
6. Check that the packages exist. The operator's `gh` token may lack `read:packages`; if so, ask the
   operator to look at the repository's Packages page and confirm all six packages show 0.3.0. Record
   who checked and how.

## Verify

```bash
cd /c/Dev/AppPlatform
dotnet build AppPlatform.slnx -c Release && dotnet test AppPlatform.slnx -c Release --no-build
npm ci --prefix clients
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular
(cd clients/app-client && npx vitest run)
(cd clients/app-client-angular && npm test)
(cd clients/app-client-react && npm test && npm run build)
(cd starters/angular && npm ci && npm test && npm run build)
(cd apps/Management/WebApp && npm ci && npm test && npm run build)
bash templates/test-template.sh
grep -n "0.3.0" Directory.Build.props templates/content/tinyapp/.template.config/template.json clients/*/package.json
```

**Expected:** everything green; the grep shows 0.3.0 in all five files (and the two peer ranges).

## Done when

- [ ] `tiny-app-platform-v1.md` has §10, the updated §4.1a and §9, and no `@PS/` left (step docs included).
- [ ] The v1 progress file states the Step 27 and Gate C status.
- [ ] `docs/versioning.md` notes the 0.3.0 change.
- [ ] After operator approval: 0.3.0 tagged, released and published (publish run green; six packages confirmed).
- [ ] `platform-update-v1-progress.md`: all steps done, next action "management-update-v1, step M1".

## Commit

```
P12: v1 plan brought up to date; release 0.3.0
```

(If the operator declines the release, commit the documentation changes alone as
`P12: v1 plan brought up to date`, and record the release as pending in the progress file.)
