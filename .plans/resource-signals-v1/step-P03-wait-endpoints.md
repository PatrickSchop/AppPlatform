# Step P03: Both wait endpoints serve resource topics

**Depends on:** P02.
**Container plan:** D3, D4, D5, A3, A4.
**Delivers:** R3 (resolver called), R4 (anonymous endpoint), R5 (signed-in waiting), R6 (no leak), R7 (no SQL).
**Approval needed:** no.
**Planner:** not needed.
**Start patch:** none.

## Goal

`GET /api/signals/wait` lets a signed-in client wait for app, tenant and user topics. After this step it also serves
resource topics, and a new endpoint, `GET /api/signals/anonymous/wait`, lets people who are not signed in wait for
resource topics that allow it. The app's resolver decides about every resource wait. Nothing else becomes anonymous.

## Context

**How a wait works.** The client sends `?topic=name:version` (repeated; the version is empty the first time). The server
turns each name into a `SignalKey` and calls `SignalHub.WaitAsync`, which answers when a version differs or after
`signals:waitSeconds`. The answer holds topic names and versions, never data.

**Why a second endpoint.** `[AllowAnonymous]` makes the middleware skip sign-in *and* tenancy for a whole function. If the
existing endpoint were anonymous, tenant and user topics would need their own checks.

**Function names.** The platform has a catch-all GET function `StaticContent`. A GET function whose name sorts after it
gets no requests, so the new one is called `GetAnonymousSignals`. Functions reach apps as source code that is compiled
into each app, so every app gets it.

**Read** (only these):

| File and lines | What for | Tasks |
|---|---|---|
| `src/PS.AppPlatform/Endpoints/SignalEndpoints.cs` (all, 98) | the endpoint to extend | 1 |
| `src/PS.AppPlatform/Endpoints/ISignalEndpoints.cs` (all, 16) | the interface | 1 |
| `src/PS.AppPlatform/Signals/ISignalResourceResolver.cs` (all; made by P02) | what is called | 1 |
| `src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs` (all, 16) | the function to add next to | 2 |
| `tests/Management.Tests/FunctionPolicyTests.cs:9-45` | list of anonymous functions | 3 |
| `templates/test-template.sh:105-118` | list of functions in a generated app | 3 |
| `docs/security.md:27-36`, `src/PS.AppPlatform.Functions/README.md:9-17` | two lists of endpoints | 4 |
| `tests/PS.AppPlatform.Tests/SignalEndpointTests.cs:13-210` | helpers `Host`, `Wait`, `Raise`, and examples | 5 |

**Use:**

- `Task<Guid?> ISignalResourceResolver.ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct)` (P02):
  null refuses. Registered as scoped, so get it from the endpoint's `IServiceProvider services`, and only when a
  resource topic was asked for: apps without one have no resolver.
- `SignalKey.Resolve(SignalTopic topic, TenancyMode mode, Guid? tenantId, Guid? userId, Guid? resourceId = null)`
  (`SignalKey.cs`, P02): null means nobody; also for `Guid.Empty`.
- `SignalTopic.AllowAnonymous`, `SignalScope.Resource`, `SignalTarget.Resource(Guid)` (P02).
- `SignalTopicRegistry.Find(string name)` (`SignalTopicRegistry.cs:29`): null when the name is not registered.
- `PlatformErrors.Body(code, message?)`, `PlatformErrors.Forbidden` (`forbidden`), `UnknownTopic` (`unknown_topic`),
  `InvalidTopics` (`invalid_topics`), `SignalsDisabled`, `SignalsUnavailable` (`Endpoints/PlatformErrors.cs`).

**Project rules that apply here:**

- This endpoint must not touch the database: waiting clients would keep a serverless database awake.
- Error bodies hold a stable code and fixed text, never exception text.
- Logs never hold a header value or query string: they can carry a player's token.
- `[AllowAnonymous]` needs a comment that says why.
- Warnings are errors. Keep the line endings and byte-order mark of each file.

## Files

| File | Change |
|---|---|
| `src/PS.AppPlatform/Endpoints/ISignalEndpoints.cs`, `SignalEndpoints.cs` | resource topics; `WaitAnonymousAsync` |
| `src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs` | function `GetAnonymousSignals` |
| `tests/Management.Tests/FunctionPolicyTests.cs`, `templates/test-template.sh` | the new function in both lists |
| `docs/security.md`, `src/PS.AppPlatform.Functions/README.md` | one line each |
| `tests/PS.AppPlatform.Tests/SignalEndpointTests.cs` | tests |

## Tasks

### 1. `ISignalEndpoints.cs` and `SignalEndpoints.cs`

```csharp
Task<IActionResult> WaitAsync(HttpRequest request, CancellationToken ct = default);           // exists
Task<IActionResult> WaitAnonymousAsync(HttpRequest request, CancellationToken ct = default);  // new
```

Both use the same code; only the limit and the accepted topics differ. The order is part of the result:

1. `Cache-Control: no-store` on every answer; signals off → 404 `signals_disabled`, as now.
2. Read the topics as now. 0 topics, a malformed one, or more than the limit → 400 `invalid_topics`. The limit is 20 when
   signed in and 5 on the anonymous endpoint; the message says `Give 1 to 20 topics as topic=name:version.` or
   `Give 1 to 5 topics as topic=name:version.`
3. Not accepted → 400 `{ "error": "unknown_topic", "topics": [names] }` with all such names.
   - Signed in: a name that is not registered (as now). A resource topic is accepted, whatever its `AllowAnonymous` is.
   - Anonymous: every name that is not a registered topic with scope `Resource` and `AllowAnonymous = true`. A registered
     tenant topic and a name that does not exist get the same answer, so it does not show which topics exist.
4. App, tenant and user topics get their key as now. One without a tenant or user → 403 `{ "error": "forbidden" }`
   without `topics`, as now, before the resolver is called.
5. Call the resolver for each resource topic, one after another (they share one scope, and a `DbContext` in it does not
   allow parallel use). Call it for all of them, also after a refusal, so that the answer names every refused topic.
6. A topic is refused when `SignalKey.Resolve` gives null for the resolver's answer. One or more refused → 403
   `{ "error": "forbidden", "topics": [refused names] }`, before anything is read from the signal store. No other
   difference: not whether the resource exists, no message.
7. Wait and answer as now (200, 204, 503).

A resolver that throws: when `ct` is cancelled → 204, as for a client that left; otherwise → log the error and answer 500,
as the existing last `catch` does. The hub is not reached.

The anonymous endpoint does not read `ITenantContext`; it accepts only resource topics, which need no tenant. Update the
summaries: `ISignalEndpoints` lists the route, the limit, and the 403 with `topics` for each method; the summary of
`SignalEndpoints` says that the resource comes from the app's resolver only, never from the topic name.

### 2. `SignalFunctions.cs`

```csharp
[Function("GetAnonymousSignals")]
[AllowAnonymous]   // with a comment: serves only resource topics that opt in, and the app's resolver admits each request
public Task<IActionResult> WaitAnonymous(
    [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/signals/anonymous/wait")] HttpRequest req)
```

It calls `WaitAnonymousAsync` with `req.HttpContext.RequestAborted`, like `Wait`. `[AllowAnonymous]` is on this method
only, never on the class: that would open `GetSignals` too.

### 3. The two lists of functions

- `FunctionPolicyTests.AnonymousCallers_MayCallOnlyThese`: add `GetAnonymousSignals` as the first name (the list is in
  ordinal order). This is the security decision D5 of the container plan, not a repair of a test.
- `templates/test-template.sh`: after `has "$metadata" GetSignals`, the same check for `GetAnonymousSignals`.

### 4. The two lists in the documentation

- `docs/security.md`, "Anonymous endpoints that currently exist": `GetAnonymousSignals` tells that a resource changed, never
  what; serves only resource topics that opt in, and asks the app's resolver on every request.
- `src/PS.AppPlatform.Functions/README.md`, under `GetSignals`: `GetAnonymousSignals` with its route.

The full description of resource topics is written in P05.

### 5. Tests in `SignalEndpointTests.cs`

Topics: `Game = new("game", SignalScope.Resource) { AllowAnonymous = true }`,
`Admin = new("game-admin", SignalScope.Resource)`. A test resolver reads the header `X-Test-Token`: `a` → game A,
`b` → game B, `empty` → `Guid.Empty`, `boom` → throws, anything else or no header → null; it counts its calls. For
`Admin` it returns null unless the token is `a`. `Host` registers it when a resource topic is given. `Wait` gets
optional parameters for the token and for calling the anonymous endpoint. Existing tests stay unchanged.

Anonymous endpoint (no tenant context set):

1. `?topic=game:` with token `a` → 200, version `0`; then `?topic=game:0` → 204.
2. Waiting for `game:0` with token `a`; raise `Game` for game A → 200 with only `game`. The same with token `b` → 204.
3. Token `wrong`, no token, and `empty` → 403, `error` is `forbidden`, `topics` is `["game"]`, and the three bodies are equal
   as JSON text.
4. With a `MemorySignalTransport { Down = true }` and token `wrong` → 403 and not 503 (nothing is read from the store).
5. `?topic=notes:0`, `mine:0`, `all:0`, `tasks:0`, `game-admin:0` and `nosuch:0`, each alone, with token `a` → 400
   `unknown_topic` naming the topic; the resolver is not called.
6. `?topic=game:0&topic=notes:0` with token `a` → 400 naming only `notes`.
7. The same one as 5 for `notes`, but with a tenant and user set in `TenantContext` → still 400.
8. Six names → 400 `invalid_topics` with `1 to 5` in the message. Five valid names that are not registered → `unknown_topic`.
9. Signals off → 404 `signals_disabled`.
10. Token `boom` → 500 without a body, and `WaiterCount` of the hub is 0.
11. No SQL and no membership lookup: a host in which `ITenantDirectory` and `DbContext` are registered with factories that
    throw → case 1 still answers 200.

Signed-in endpoint (tenant A, user A):

12. `?topic=game:0&topic=notes:0` with token `a`; raise `Game` for game A → 200 with only `game`.
13. `?topic=game-admin:` with token `a` → 200, although the topic does not allow anonymous.
14. `?topic=game:0&topic=game-admin:0&topic=notes:0` with token `wrong` → 403, `topics` holds `game` and `game-admin`, and
    the resolver was called twice.
15. `?topic=notes:0&topic=game:0` with token `a` and no tenant context → 403 without a `topics` property; the resolver is
    not called.
16. An app without resource topics and without a resolver: the existing tests prove this; do not register a resolver for
    them.

## Risks

- This step builds on the types of P02 listed under "Use". If one has another name or shape there, stop and report.
- The names of the hosts' helpers can differ slightly after the 0.4.1 fixes. Adapt the call, not the case.
- `bash templates/test-template.sh` takes minutes and needs the client libraries built. If it fails on something that this
  step does not touch (NuGet or npm access), report the output; the CI job `template` runs it too.

## Verify

```bash
dotnet build AppPlatform.slnx -c Release
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build --filter "FullyQualifiedName~SignalEndpointTests|FullyQualifiedName~SignalTests"
dotnet test tests/Management.Tests -c Release --no-build
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular
bash templates/test-template.sh
```

The two full test runs may run at the same time. The signal tests need Azurite's table service (see the step README).

**Expected:**
- build with 0 warnings and 0 errors;
- all cases above pass, 0 tests skipped;
- the number of Management tests does not change, and `AnonymousCallers_MayCallOnlyThese` passes with four names;
- the template test exits 0.

## Done when

- [ ] `GET /api/signals/anonymous/wait` exists as function `GetAnonymousSignals`, and `[AllowAnonymous]` is on that method only.
- [ ] On it, an app, tenant or user topic and a resource topic without `AllowAnonymous` answer exactly like a name that
      does not exist.
- [ ] A refused resource answers 403 with the topic names, the same for an unknown and a forbidden resource, before the
      store is read.
- [ ] Both endpoints call the resolver for every resource topic of every wait.
- [ ] No answer and no log line holds a resource id, header value or exception text of the resolver, apart from the logged
      exception itself.
- [ ] `docs/security.md` lists the new anonymous endpoint.
- [ ] All tests pass.

## Commit

```
P03: signed-in and anonymous clients can wait for one resource
```
