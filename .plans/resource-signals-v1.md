# Resource signals and team names: what Presentation Polls needs from the platform

**Status:** ready to execute. Steps: [resource-signals-v1/README.md](resource-signals-v1/README.md). Progress:
[resource-signals-v1-progress.md](resource-signals-v1-progress.md).

## Context

The first application that uses teams and signals, Presentation Polls, asks for two changes (its plan
`presentation-polls-v1`, decisions D3 and D9; request in its repository, `.plans/presentation-polls-v1/platform-request.md`):

1. **Team names.** `TenantMembership` and `ITenantContext` give only team ids, so an app cannot let a user choose a
   team by name.
2. **Signals for one resource, also for anonymous users.** A live game has many anonymous players and one signed-in
   presenter waiting for changes to one game. Today a topic is shared by the whole app, a tenant or a user
   (`SignalScope`), and `GET /api/signals/wait` requires sign-in (`SignalFunctions.cs`).

This plan delivers both as release **0.5.0**. Both are additions: an app that uses neither behaves as before.

It starts after `client-signals-v1` is verified and the 0.4.1 fixes are on `main`. It builds on the signal code of
0.4.0 (commit 22e5b6a); if verification changes that code, this plan is checked again. Each step is one commit; after
each step the build and tests pass.

Work happens on a branch `resource-signals-v1` from `main`: a push to `main` deploys the management app, so only P06
does that.

**Not in scope:** what the app builds itself (tokens, game state, caching, its load test), rate limiting, removing old
signal rows, more than one resource per topic name in one client, and team names in the front-end platform
(`/api/me/tenants` is unchanged; the app returns names from its own endpoint).

## Design sources

None. The request above is the source; its requirements are numbered here as R1 (team names) and R2 to R9 (the bullets
of its part 2, in order: resource scope, resolver, anonymous endpoint, signed-in waiting, no leak, no SQL, client, and
release after or with 0.4.1).

## Decisions

### D1. Release 0.5.0, not a patch

`docs/versioning.md` allows no new public API in a patch, and this adds types, an option and an endpoint shim.

### D2. Team names are added next to the team ids

**Problem.** `TenantMembership` is a public positional record that apps and tests construct, and `ITenantContext` may
have test fakes.

**Decision.** `TeamInfo(Guid Id, string Name)`. `TenantMembership` gets an init property `Teams`, empty by default;
`ITenantContext.Teams` has a default implementation that returns an empty list. `TeamIds` stays and remains what access
checks use. So nothing that compiles today breaks.

**Consequence.** An app on 0.5.0 against a management app on an older version gets ids and no names. The management app
is therefore deployed first (P06), and the docs say that `Teams` can be empty. A renamed team shows its old name for up
to `tenancy:cacheDuration` (5 minutes).

### D3. A resource signal is keyed by the resource id only

**Problem.** An anonymous waiter has no tenant, and code that raises for a game need not have one either.

**Decision.** Scope `Resource`, target `SignalTarget.Resource(id)`, table partition `res-<id>`. The id must be a GUID
that is unique across tenants. **The platform does not check that the resource belongs to the caller's tenant; only the
app's resolver can.** The authorised endpoint still runs the usual membership check, so the resolver can rely on
`ITenantContext`.

### D4. One resolver per app decides every resource wait

The interface is as proposed in the request. It is registered as scoped with `AddSignalResourceResolver<T>()`, so it
can use a `DbContext`, and reads what it needs (token header, game id) from the request. It is called on every wait for
every resource topic; caching, also of refusals, is the app's job. A registered resource topic without a resolver stops
the host, as other half setups do (client-signals-v1, D8).

### D5. One new anonymous endpoint; the existing one also serves resource topics

**Decision.**
- `GET /api/signals/wait` (signed in) accepts resource topics next to the others.
- `GET /api/signals/anonymous/wait` is new, `[AllowAnonymous]`, and accepts only resource topics declared with
  `AllowAnonymous = true`. Every other name, registered or not, answers 400 `unknown_topic`, so it does not reveal which
  topics exist.
- A null from the resolver answers 403 `forbidden` with the refused topic names, before anything is read from storage.
  The answer is the same for an unknown resource and a forbidden one.

**Why not** make the existing endpoint anonymous: the middleware skips sign-in and tenancy for a whole function, so
every scope would have to re-check them by hand.

**Consequence.** Every app gets the anonymous function on upgrade, because shims are compiled into apps. Without an
anonymous topic it only ever refuses. An app that tests its list of anonymous functions must add it.

### D6. The client gets headers per subscription, and `keepAlive()`

**Problem.** The token or game id belongs to what is subscribed, not to the client, and in the signed-in app the
platform creates the `SignalClient`. And the app wants to stop after 60 minutes without *game* activity, while the
client's idle time (`idleAfterMs`, already an option) counts only user input.

**Decision.**
- `subscribe(topic, listener, { headers: () => ({...}) })`; the headers of all subscriptions go on the shared request.
  `onServerSignal` and `useSignal` pass the option on.
- Client option `anonymous: true` uses the anonymous endpoint.
- `keepAlive()` counts as user activity. A phone sets `idleAfterMs` to 60 minutes and calls it in the listener. A screen
  that must wait while hidden uses the existing `hold()`.
- A 403 that names topics stops waiting for them and calls their listeners once, so the page reads its state and finds
  out (for example: removed from the game). A new subscription or `reset()` tries again. Today a 403 retries all topics
  with back-off, which would also block the other topics of the same request.

## Design

### A1. Contracts

```csharp
public sealed record TeamInfo(Guid Id, string Name);

public enum SignalScope { App, Tenant, User, Resource }

var control = new SignalTopic("poll-control", SignalScope.Resource) { AllowAnonymous = true };
services.AddSignalTopic(control);
services.AddSignalResourceResolver<GameWaitResolver>();

public interface ISignalResourceResolver
{
    /// <summary>The resource this request may wait for on this topic, or null to refuse.</summary>
    Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct);
}

await signals.RaiseAsync(control, SignalTarget.Resource(gameId), ct);
```

`AllowAnonymous` is valid only with scope `Resource`. `RaiseAsync` without a target for a resource topic logs a warning
and raises nothing, as other missing targets do.

```typescript
const signals = new SignalClient({ api, enabled: config.signals?.enabled === true,
  anonymous: true, idleAfterMs: 60 * 60_000 });
signals.subscribe('poll-control', () => { signals.keepAlive(); void load(); },
  { headers: () => ({ 'X-Player-Token': token }) });
```

### A2. Team names

`MembershipQuery` already loads the user's teams; it adds their id and name. The registry API returns the record as it
is, so it needs no own change. `TenantResolver` puts the teams in the context. The `config` directory for development
keeps its one synthetic team, now with a name, and may list named teams per membership, so that choosing between teams
can be tried locally. Code that runs as system (tasks) has no teams, as now.

### A3. Waiting

Transport, hub and polling loop are unchanged: a resource key is one more row. The resolver runs before the hub. The
platform opens no SQL connection for a resource wait; the anonymous endpoint also does no membership lookup. A wait that
was admitted runs on for at most `signals:waitSeconds` after access is withdrawn, and carries no data anyway.

The new function is named `GetAnonymousSignals`: a GET function whose name sorts after `StaticContent` gets no requests.

The app sends its own header, not `Authorization`. A cross-origin front-end must add it to
`httpAccessControl:allowHeaders`.

### A4. Load and abuse

- The request names about 50 players; the app's plan says 200. The design is for 200 (decided by the operator). 150
  waiting clients were measured (client-signals-v1, P01). No load test here; Presentation Polls has its own.
- Anonymous callers can cause resolver calls, and a valid token can open many waits, which cost running time and
  instance capacity. Accepted and documented; the anonymous endpoint takes at most 5 topics.
- One row per resource and topic stays in the table. A few hundred bytes each; not cleaned up.
- A tick reads one row per waited key after a change, so the cost grows with the number of games, not of players.

## Steps

| Step | Outcome | Delivers | Approval |
|---|---|---|---|
| P01 | An app reads its user's teams with names: contracts, resolver, management query, development directory, tests | R1 | no |
| P02 | Resource topics can be declared and raised; a resolver is registered; wrong setups do not start; delivery between two hosts on Azurite | R2, R3 (contract) | no |
| P03 | Both endpoints serve resource topics; tests prove refusal, no leak, no anonymous access to other scopes, and no SQL | R3 to R7 | no |
| P04 | `SignalClient` with headers, anonymous endpoint, `keepAlive` and refusal handling; Angular and React wrappers | R8 | no |
| P05 | A sample shows an anonymous page following one resource, checked on a local host; docs; security review | - | no |
| P06 | 0.5.0 released; management app deployed and healthy on 0.5.0, so that apps get team names from it | R9 | yes: push to `main` (deploys the management app) and package publishing |

Steps run strictly in order.

## Verification

1. All tests pass in CI, including those on Azurite.
2. On a locally running sample: an anonymous page with a valid token follows a change within a second; a wrong token and
   an unknown resource get the same 403; a tenant or user topic on the anonymous endpoint gets 400; a signed-in user of
   another tenant is refused by the sample's resolver.
3. The management app on 0.5.0 is healthy. That its membership answer holds `teams` with names is proven by the tests of P01
   on the same commit, which read back the JSON of the endpoint. It cannot be read in production: only an app's own identity
   may. Presentation Polls is the first to show it there; until then it is an open point in the progress file.
4. A template app built from 0.5.0 starts, with signals off, as before.

A local check is enough (decided by the operator): no temporary app in Azure and no load test with many clients.
Resource waits use the transport that `client-signals-v1` verifies in Azure, and Presentation Polls load tests 200
players there (its P22).
