# Step P05: Sample page, documentation and security review

**Depends on:** P04.
**Container plan:** D3 to D6, A3, A4, Verification 2.
**Delivers:** - (it shows and documents R2 to R8).
**Approval needed:** no.
**Planner:** not needed: the sub-steps are recorded below.
**Start patch:** none.

## Goal

Everything for resource signals is built, but nobody has seen it run and no document explains it. After this step
`MultiTenantSample` has a public page, without sign-in, that follows the status of one project; a check script proves on a
local host that it follows a change within a second and that everyone else is refused; `docs/` explains how to use it; and
the security review of the branch is recorded with its findings fixed.

## Context

**What the sample shows.** A tenant owns projects. An editor makes a *share link* for one project and sets its status.
Anyone with the link sees name and status, live, without signing in. The project is the *resource*; the token in the link
is what the resolver checks.

**Terms.** A *signal* says that a topic changed; it carries no data. A topic with scope `Resource` belongs to one resource
id. The app's *resolver* says which resource a request may wait for, or null to refuse. `GET /api/signals/anonymous/wait`
serves only resource topics with `AllowAnonymous = true`; `GET /api/signals/wait` needs sign-in and serves all.

**Why a hash.** The database keeps only the SHA-256 of a share token, so someone who reads the table cannot open the links.
A token has 32 random bytes, so a plain hash is enough.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `samples/MultiTenantSample/Api/FeedbackEndpoints.cs`, `FeedbackFunctions.cs` (all, 46 and 25) | pattern of an anonymous endpoint that finds its tenant itself | 1 |
| `samples/MultiTenantSample/Api/ProjectsEndpoints.cs`, `ProjectsFunctions.cs` (all, 50 and 28) | pattern of a tenant endpoint with role and signal | 1 |
| `samples/MultiTenantSample/Data/TenantAlias.cs`, `Project.cs`, `AppDbContext.cs`, `Database/Scripts/120_CreateTenantAliases.sql` | pattern of entity, context and script | 1 |
| `samples/MultiTenantSample/Topics.cs`, `MultiTenantServiceBuilder.cs`, `appsettings.development.json` | registration and settings | 1 |
| `src/PS.AppPlatform/Signals/ISignalResourceResolver.cs` (made by P02) | the interface and its rules | 1 |
| `samples/SampleApp/wwwroot/index.html:1-24`, `:44-56`, `:100-124` | style, and the wait loop to follow | 2 |
| `clients/app-client/src/signal-client.ts` (the options and `subscribe`; P04) | the client that the check uses | 3 |
| `.plans/client-signals-v1/checks/cdp.mjs:14-40`, `:130-146` (`until`, `openPage` and what it returns) | headless Chrome helper to import | 3 |
| `docs/signals.md` (all, 108), `docs/security.md:25-60`, `:150-185` | documents to extend | 4 |
| `docs/creating-an-app.md`, only the table row that contains `signals.md` | row to add after | 4 |

**Use:**

- `IUnscopedDbContextFactory<AppDbContext>.CreateDbContextAsync(ct)`: no tenant filter; needed before a tenant is known.
  `IScopedDbContextFactory<AppDbContext>.CreateForTenant(Guid tenantId)`: filtered to that tenant.
  `IDbContextFactory<AppDbContext>.CreateDbContextAsync(ct)`: filtered to the tenant of the request, so a project of another
  tenant is not found (`src/PS.AppPlatform/Data/TenantDbContextFactories.cs`).
- `ITenantContext.TenantId` (`src/PS.AppPlatform/Tenancy/ITenantContext.cs`): null on the anonymous endpoint.
- `Entity` (id made by the database) is for application-wide data, `TenantEntity` for data of a tenant.
- `ISignalPublisher.RaiseAsync(topic, SignalTarget.Resource(id), ct)` (P02): logs a failure, never throws.
- `services.AddSignalResourceResolver<T>()` (P02): scoped, once per app.
- `openPage({ base, path, token, tenant })` returns `{ evaluate(expression), requests, errors, close() }`; without `token`
  it sends no `Authorization`. `until(what, limitMs, check)` throws after the limit.

**Project rules that apply here:**

- Functions live in the namespace `MultiTenantSample.Generated`, endpoints in `MultiTenantSample.Api`. A function has
  `[Authorize]`, or `[AllowAnonymous]` with a comment that says why.
- A GET function whose name sorts after `StaticContent` gets no requests.
- App scripts are numbered from 100 and can run again without harm.
- Never log or return a token, a hash or a header value, except the one answer that creates the token.
- Never print or commit an object id, tenant id, client id or email address of the real environment. `local.settings.json`
  is git-ignored and holds such ids: do not change it and do not show its content. The tenant ids `1111…` and `2222…` of the
  sample are made up and may be used.
- Documents are in plain, short English. Keep the line endings and byte-order mark of each file.

## Files

| File | Change |
|---|---|
| `samples/MultiTenantSample/Database/Scripts/140_CreateProjectShares.sql` | new |
| `samples/MultiTenantSample/Data/ProjectShare.cs` | new; `Project.cs` gets `Status`, `AppDbContext.cs` the set |
| `samples/MultiTenantSample/Signals/ProjectAccess.cs`, `ProjectWaitResolver.cs` | new |
| `samples/MultiTenantSample/Api/ProjectStatusEndpoints.cs`, `ProjectStatusFunctions.cs` | new |
| `samples/MultiTenantSample/Topics.cs`, `MultiTenantServiceBuilder.cs`, `appsettings.development.json` | topic, registration, static files |
| `samples/MultiTenantSample/wwwroot/index.html` | new: the public page |
| `.plans/resource-signals-v1/checks/resource-signals.mjs`, `run-local.sh` | new: the check |
| `docs/signals.md`, `docs/security.md`, `docs/creating-an-app.md` | documentation |
| `.plans/resource-signals-v1/P05-review.md` | new: the review record |
| files with a confirmed review finding | the fix and its test |

## Tasks

### 1. The sample's back-end

**Data.** Script 140 adds `Projects.Status NVARCHAR(200) NOT NULL DEFAULT N''` when the column is missing, and the table
`ProjectShares`: `Id` as in script 120, `TokenHash CHAR(64) NOT NULL` with a unique index, `TenantId` and `ProjectId`
`UNIQUEIDENTIFIER NOT NULL`. `ProjectShare` is an `Entity`, not a `TenantEntity`, with the same reason in its comment as
`TenantAlias`: an anonymous caller is looked up before a tenant is known. No navigation properties.

**Topic.** `Topics.ProjectStatus = new("project-status", SignalScope.Resource) { AllowAnonymous = true }`.

**`ProjectAccess`** (singleton) decides and remembers:

```csharp
/// <summary>The project and tenant that a share token opens, or null.</summary>
Task<ProjectShare?> FindShareAsync(string? token, CancellationToken ct);
/// <summary>Whether the tenant owns the project.</summary>
Task<bool> OwnsAsync(Guid tenantId, Guid projectId, CancellationToken ct);
```

- It keeps every answer, also "no", for 30 seconds in a `MemoryCache` of its own with `SizeLimit` 10,000 and size 1 per
  entry, so that made-up tokens cannot fill the memory. The key of a token is its hash, never the token.
- An empty token, or one longer than 100 characters, is null without a query.
- It is a singleton, so it creates a scope (`IServiceScopeFactory`) to get a database factory. `FindShareAsync` uses the
  unscoped factory, `OwnsAsync` uses `CreateForTenant(tenantId)`.

**`ProjectWaitResolver : ISignalResourceResolver`**, in this order:
1. Another topic than `Topics.ProjectStatus` → null.
2. Header `X-Share-Token` present → the `ProjectId` of the share, or null.
3. `ITenantContext.TenantId` is set and header `X-Project-Id` is a GUID → that id when `OwnsAsync` is true, else null.
4. Otherwise null.

**Endpoints** (functions of the same file name; `id` is a `Guid` route parameter, `{id:guid}`):

| Function | Route | Access | Behaviour |
|---|---|---|---|
| `ShareProject` | `POST api/projects/{id}/share` | role `editor` | project not in the tenant → 404. Makes 32 random bytes (`RandomNumberGenerator`) as base64url, stores the hash, answers 200 `{ "token": "..." }` |
| `SetProjectStatus` | `PUT api/projects/{id}/status` | role `editor` | body `{ "status": "..." }`, trimmed, 1 to 200 characters, else 400. Not in the tenant → 404. Saves, then raises `ProjectStatus` for `SignalTarget.Resource(id)` and `Projects` for the tenant; 200 without a body |
| `GetPublicProjectStatus` | `GET api/public/project-status` | `[AllowAnonymous]` | header `X-Share-Token`; 200 `{ "name", "status" }` with `Cache-Control: no-store`; every other case 404 |

`GetPublicProjectStatus` finds the share with `ProjectAccess`, then reads the project with `CreateForTenant(share.TenantId)`.

**Settings.** In `appsettings.development.json`, the section `staticContent` exactly as in
`samples/SampleApp/appsettings.development.json`, so that the local host serves `wwwroot`.

### 2. The page `wwwroot/index.html`

It must be `index.html`: the platform lets browsers cache every other file for a year.

- The token comes from the fragment: `/#token=<token>`. A fragment is not sent to the server and so is in no log.
- It shows the project name in `<h1 id="name">`, the status in `<p id="status">`, and messages in `<p id="message">`. All
  text goes in with `textContent`, never `innerHTML`.
- No token, or 404 from `GET /api/public/project-status` → message `This link is not valid.`, empty name and status.
- With `signals.enabled` in `/configuration.json` it waits, as `followNotes` in SampleApp does, on
  `/api/signals/anonymous/wait?topic=project-status:<version>` with the header `X-Share-Token`. After every change it reads the
  status. After a 403 it reads the status once and stops waiting. Another failure: try again after 10 seconds.
- It waits only while the tab is visible, and until 60 minutes after the last input **or change** (what
  `SignalClient.keepAlive()` is for).
- A comment says that apps with a build step use `SignalClient` with `anonymous: true` instead.

### 3. The check: `.plans/resource-signals-v1/checks/`

`run-local.sh` (Git Bash, from the repository root) checks a host that already runs. It reads the API audience
(`authentication__azureEntraId__additionalAudiences__0`) from `samples/MultiTenantSample/local.settings.json`, gets a token
with `az account get-access-token --resource <audience> --query accessToken -o tsv`, puts it in the environment variable
`APP_TOKEN` of only the node process, and runs `resource-signals.mjs http://localhost:7071`. It prints neither value. No token →
`az gave no token` and exit 2.

`resource-signals.mjs <base>` prints one line `PASS` or `FAIL` with name and measured value per check, ends with `PASSED` or
`FAILED`, and exits 0 or 1. It runs the independent checks at the same time and takes less than a minute (the host runs with
`signals__waitSeconds=5`). C is tenant `11111111-1111-1111-1111-111111111111`, where the user is editor, and F is
`22222222-2222-2222-2222-222222222222`, where the user is viewer. The tenant header is `X-Tenant-Id`.

Preparation: in C, make projects A and B (`POST /api/projects`), and share both.

1. **The real client.** Import `SignalClient` and `ApiClient` from `clients/app-client/dist/signal-client.js` and `api-client.js`;
   the `baseUrl` of `ApiClient` is `<base>/api`. First give Node a `window` (an `EventTarget`) and a `document` (an `EventTarget` with `hidden: false`). Two clients with
   `anonymous: true` wait with the tokens of A and B. After both had their first call, set the status of A 10 times, each time
   waiting for A's listener. Every change reaches A within 1,000 ms after the answer of the `PUT`; B's listener is not called
   again.
2. **A refusal.** A third client with a wrong token: its listener is called once, and it sends one request in 3 seconds.
3. **The page.** `openPage` with path `/#token=<token of B>` shows the name of B; after a status change it shows the new status
   within 1,500 ms; the page has no errors. With a wrong token it shows `This link is not valid.`
4. **The same refusal for everyone.** These answer 403 with exactly the same body
   `{"error":"forbidden","topics":["project-status"]}`: anonymous with a wrong token; anonymous without a token; anonymous with
   `X-Project-Id` of A; signed in to C with a random project id; signed in to **F** with the project id of A.
5. **Nothing else is anonymous.** On the anonymous endpoint `projects:`, `tasks:` and `nosuch:` each answer 400 `unknown_topic`.
   `GET /api/signals/wait?topic=project-status:` without a token answers 401.
6. **Signed in.** In C, with `X-Project-Id` of A, `?topic=project-status:&topic=projects:` answers 200 with both topics.

Import the helpers from `../../client-signals-v1/checks/cdp.mjs`; do not copy or change that file.

### 4. Documentation

**`docs/signals.md`:**
- Table of situations: a resource topic without a resolver → the host does not start; the error names the topic and
  `AddSignalResourceResolver`.
- Scope table: `Resource` → everyone whom the app's resolver admits to one resource, also without sign-in when the topic
  allows it.
- A new section "One resource, also without sign-in" after "Use", with a short example of each part (topic, resolver,
  registration, raising, client) taken from the sample. It says:
  - the id is a GUID that is unique across tenants; **the platform does not check that it belongs to the caller's tenant: the
    resolver must**;
  - the resolver runs on every wait for every resource topic, so cache its answer, also a refusal, with a limit on the
    number of entries; do not log the token;
  - the two endpoints, what each accepts, their limits (20 and 5 topics), and that a refusal is a 403 that names the topics
    and does not tell whether the resource exists;
  - send an own header, not `Authorization`; a front-end on another origin must add it to
    `httpAccessControl:allowHeaders`, which replaces the default `Content-Type, Authorization`, so repeat those;
  - `keepAlive()` in the listener and a longer `idleAfterMs` for a page that people only look at; `hold()` for a screen that
    must also wait while hidden, with its cost;
  - after a refusal the listener runs once and waiting stops, until a new `subscribe` or `reset()`;
  - `keepAlive()` is a new member of `PlatformSignals`, so a typed test fake needs it;
  - access that is withdrawn ends at the latest after the resolver's cache time plus `waitSeconds`.
- "Cost": anonymous clients cost the same as others; the tick reads one row per waited key after a change; a row per
  resource and topic stays in the table (a few hundred bytes).

**`docs/security.md`:** in "Signals", a paragraph on resource topics (who decides, the same 403, no database, no names of other
topics), and to the residual risk: anonymous callers can cause resolver calls, and a valid token can open many waits; there is
no rate limit. To the checklist: `- [ ] A signal resource resolver checks the tenant of the resource, and caches refusals`.
P03 already added `GetAnonymousSignals` to the list of anonymous endpoints: do not add it again.

**`docs/creating-an-app.md`:** one table row after the one on signals: let people without an account follow one item live →
a resource topic, with a link to the new section.

### 5. Security review

Review `git diff $(git merge-base main HEAD) -- src clients samples apps docs` without editing, and read the new files that
`git status --short samples` lists: the work of this step is not committed yet, so `main...HEAD` would miss it. Write `P05-review.md`: a table with question,
verdict (`OK`, `ACCEPTED RISK` or `FINDING`) and evidence as `file:line`.

1. Can a request choose the resource id in any other way than through the resolver? Follow every value from query and headers.
2. Is a null from the resolver, `Guid.Empty`, an exception and a cancelled request always "nobody"?
3. Is `[AllowAnonymous]` only on `GetAnonymousSignals`? Can an app, tenant or user topic, or a resource topic without
   `AllowAnonymous`, be waited for or recognised on it?
4. Do unknown and forbidden resources differ in status, body or headers? Is a difference in time worth recording?
5. Does a refusal come before anything is read from the signal store? Does the anonymous endpoint touch the database or the
   tenant directory?
6. Can the partition `res-<id>` be equal to the key of an app, tenant or user topic?
7. Does the signed-in endpoint still check membership before the resolver runs?
8. Do logs or answers hold a token, header value, resource id or the text of a resolver's exception?
9. Can a caller make memory, the hub or the table grow without limit, also through the sample's cache?
10. Can the headers of a subscription replace `Authorization` or the tenant header in the client? Do they go to the app's own
    API only?
11. Can the client be brought into a request loop by refusals?
12. Do `Teams` show a team that the user is not in, or one of another tenant?
13. In the sample: is the token stored only as a hash, absent from URLs that reach the server, and is all output on the page
    text and not HTML?

Fix every confirmed finding with a test that fails without the fix (for the sample: a case in the check script). Record
accepted risks. A fix that would change a decision of the container plan: stop and report `NEEDS_USER`.

### 6. See it work

```bash
dotnet build samples/MultiTenantSample
npm run build --prefix clients --workspace @patrickschop/app-client
(cd samples/MultiTenantSample/bin/Debug/net10.0 && DEV_ENVIRONMENT=development dotnet exec MultiTenantSample.dll --migrate)
netstat -an | grep -c "127.0.0.1:7071 .*LISTENING\|0.0.0.0:7071 .*LISTENING"    # 0: the port is free
(cd samples/MultiTenantSample && signals__waitSeconds=5 func start --port 7071 > /tmp/mts.log 2>&1) &
curl -s --retry 30 --retry-delay 2 --retry-all-errors http://localhost:7071/api/health   # "status":"ok"
bash .plans/resource-signals-v1/checks/run-local.sh                                     # last line: PASSED
grep -c -i "x-share-token\|token=" /tmp/mts.log                                         # 0 (grep then exits 1)
```

The host needs all three Azurite services (ports 10000 to 10002) and the database `MultiTenantSample` on LocalDB. The
standard commands start only the table service: when 10000 is not listening, start `azurite --location <a new temporary
folder>` instead. Stop the host, and an Azurite that you started, when done; stop nothing else.

## Sub-steps

1. Tasks 1 and 2: the sample builds and has its page.
2. Tasks 3 and 6: the check script exists and passes on a local host; defects that it shows in the sample are fixed.
3. Task 4: the documents.
4. Task 5: the review record, the fixes, and task 6 once more when code changed.

## Risks

- **This step uses what P02, P03 and P04 made** (resolver, endpoints, client). If one works differently than described under
  "Context" and "Use", stop and report; a defect that the check shows in `src` or `clients` is a finding for task 5.
- **The signed-in checks need the `az` user as user of the sample.** `local.settings.json` on this machine names one, as editor
  in C and viewer in F (Gate D of the multi-tenancy plan used it). If `az` gives no token, or `POST /api/projects` answers 401 or
  403, no check can run, because an editor makes the share. Report `BLOCKED` with the status code. Do not switch
  authentication off, and do not leave out checks.
- **The database may not exist.** When `--migrate` says that it cannot open `MultiTenantSample`, create an empty one with
  `sqlcmd -S "(localdb)\." -E -Q "CREATE DATABASE MultiTenantSample"` and migrate again. Never drop or empty one.
- **`/` may answer 404** when the folder in `staticContent:files:rootPath` is resolved differently here than for SampleApp. Then set
  the path that works for this project, and report it.
- **A single slow change.** The first change after the start can take longer than 1,000 ms because the host is cold: the
  script makes one change that does not count before it measures. If a measured change is slow, run the script once more; twice
  slow is a finding.

## Verify

```bash
dotnet build AppPlatform.slnx -c Release
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build
dotnet test tests/Management.Tests -c Release --no-build
npm test --prefix clients --workspace @patrickschop/app-client
bash .plans/resource-signals-v1/checks/run-local.sh
git status --short starters templates
```

After the build, the three test runs do not depend on each other: run them at the same time. `run-local.sh` measures time,
so run it alone, with the host of task 6 running.

**Expected:**
- build with 0 warnings and 0 errors; all tests pass, 0 skipped, none fewer than after P04;
- `run-local.sh` ends with `PASSED`;
- the last command prints nothing.

## Done when

- [ ] `run-local.sh` ends with `PASSED`: all six checks, including the refusal of a signed-in user of another tenant.
- [ ] The host log holds no share token.
- [ ] `docs/signals.md` has the section "One resource, also without sign-in", and says that the resolver must check the tenant.
- [ ] `docs/security.md` names the residual risk of anonymous waits.
- [ ] `P05-review.md` answers all 13 questions with evidence; every confirmed finding is fixed and has a test.
- [ ] No real id, token or email address in the diff.
- [ ] All tests pass.

## Commit

```
P05: a public sample page follows one project live; resource signals documented and reviewed
```
