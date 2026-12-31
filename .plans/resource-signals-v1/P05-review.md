# Security review of the branch `resource-signals-v1`

The review covers `git diff $(git merge-base main HEAD) -- src clients samples apps docs` and the new
files of the sample that are not committed yet (`git status --short samples`): the share links, the
resolver, the public page and the two new endpoints.

Verdicts: **OK**, **ACCEPTED RISK** (with what makes it acceptable) and **FINDING** (fixed here, with
the test that fails without the fix; when such a test is not possible, that is said too).

| # | Question | Verdict | Evidence |
|---|---|---|---|
| 1 | Can a request choose the resource id in any other way than through the resolver? | OK | The resource id comes only from the resolver: `src/PS.AppPlatform/Endpoints/SignalEndpoints.cs:80` (a resource topic goes to the resolver), `:98-106` (its answer makes the key), `src/PS.AppPlatform/Signals/SignalKey.cs:20` (the key holds `res-<id>` only). The version behind the colon is never an id: `SignalEndpoints.cs:56`, `:105-106`. In the sample the only place a project id is read is the resolver: `samples/MultiTenantSample/Signals/ProjectWaitResolver.cs:27-40`. |
| 2 | Is a null from the resolver, `Guid.Empty`, an exception and a cancelled request always "nobody"? | OK | A null and `Guid.Empty` are a refusal: `SignalEndpoints.cs:104-113` with `SignalKey.cs:20` (`r != Guid.Empty`). An exception of the resolver is a server error without a body, so the client backs off: `SignalEndpoints.cs:132-137`. A cancelled request is an empty answer: `SignalEndpoints.cs:124-131`. The three are different on purpose: a broken resolver must not look like a refusal. |
| 3 | Is `[AllowAnonymous]` only on `GetAnonymousSignals`? Can an app, tenant or user topic, or a resource topic without `AllowAnonymous`, be waited for or recognised on it? | OK | `src/PS.AppPlatform.Functions/endpoints/SignalFunctions.cs:12` (`[Authorize]`) and `:19` (`[AllowAnonymous]`, with the reason). A topic that is not an anonymous resource is refused before anything else: `SignalEndpoints.cs:171-172`. Only a resource topic may allow anonymous clients at all: `src/PS.AppPlatform/Signals/SignalTopic.cs:52-58`. The check script measures it: `.plans/resource-signals-v1/checks/resource-signals.mjs:165-175`. |
| 4 | Do unknown and forbidden resources differ in status, body or headers? Is a difference in time worth recording? | OK | Every refused resource gets the same answer: `SignalEndpoints.cs:115-122` (403, `{"error":"forbidden","topics":[...]}`), and the sample refuses in the same way for every token: `ProjectWaitResolver.cs:27-42`. A refusal comes before the store is read (`SignalEndpoints.cs:115` before `:141`), so a refusal is faster than an admitted wait: no answer holds a version, a name or an id. The *name of a topic* is the one difference: an unknown name is 400 `unknown_topic` and an anonymous resource topic is 403, so a caller can see which names exist (see accepted risk A). |
| 5 | Does a refusal come before anything is read from the signal store? Does the anonymous endpoint touch the database or the tenant directory? | OK | The refusal is returned before the hub is asked: `SignalEndpoints.cs:115-122`, the hub is read at `:141`. The anonymous endpoint does not read the tenant context: `SignalEndpoints.cs:70-73`, and without a sign-in the directory is not read either: `src/PS.AppPlatform/Tenancy/TenantResolver.cs:35-38`. The test: `tests/PS.AppPlatform.Tests/SignalEndpointTests.cs:417-433`. |
| 6 | Can the partition `res-<id>` be equal to the key of an app, tenant or user topic? | OK | The partitions have different prefixes: `src/PS.AppPlatform/Signals/SignalKey.cs:16-21` (`app`, `tenant-<n>`, `user-<n>`, `res-<n>`). The row key is the topic name, which holds no `:` and no `/`: `SignalTopic.cs:63-66`. |
| 7 | Does the signed-in endpoint still check membership before the resolver runs? | OK | The membership is checked in the middleware, before any endpoint: `src/PS.AppPlatform/Tenancy/TenantResolver.cs:33-52`, and a user without a membership is refused at `:59-64`. The tenant of the request is the one of the registry (`TenantResolver.cs:73-103`). The sample's resolver asks the app's own question with that tenant: `ProjectWaitResolver.cs:33-40`, and the query is filtered to it: `samples/MultiTenantSample/Signals/ProjectAccess.cs:83-88` with `src/PS.AppPlatform/Data/TenantDbContextFactories.cs:54-61`. A user of another tenant is refused: `checks/resource-signals.mjs:149-150`. |
| 8 | Do logs or answers hold a token, header value, resource id or the text of a resolver's exception? | ACCEPTED RISK | The answers hold no token, no header value and no resource id: the refusal names the topics only (`SignalEndpoints.cs:118`), the answer holds the topics with their versions (`:145`), and a version is a random id (`src/PS.AppPlatform/Signals/SignalPublisher.cs:48`). The sample stores only the hash (`samples/MultiTenantSample/Api/ProjectStatusEndpoints.cs:43`) and the cache key is the hash (`ProjectAccess.cs:47`). **But** the platform logs the exception of the resolver with its text: `SignalEndpoints.cs:135`. An app that puts a token in an exception message writes it to the log. Acceptable: the contract of the resolver says that it must not log the value it read (`src/PS.AppPlatform/Signals/ISignalResourceResolver.cs:23-25`), and the answer holds no part of it. |
| 9 | Can a caller make memory, the hub or the table grow without limit, also through the sample's cache? | ACCEPTED RISK | The hub holds one waiter per waiting request and drops it when the request ends: `src/PS.AppPlatform/Signals/SignalHub.cs:33-36` and `:55-58`; each waiter holds at most 20 keys (`SignalEndpoints.cs:23`). The table holds one row per partition and topic: `src/PS.AppPlatform/Signals/TableSignalTransport.cs:73-85`. The sample's cache holds at most 10,000 answers of size 1, also the refusals: `ProjectAccess.cs:24`, `:32`, `:63-67` (the share of a token) and `:92-96` (the answer whether a tenant owns a project). **But** a caller can open as many waits as it likes, and every wait runs the app's resolver: there is no rate limit (see accepted risk B). |
| 10 | Can the headers of a subscription replace `Authorization` or the tenant header in the client? Do they go to the app's own API only? | OK | The headers of a subscription are read for every request: `clients/app-client/src/signal-client.ts:230-248`. The client sets `Authorization` and the tenant header after them, so a subscription cannot replace either: `clients/app-client/src/api-client.ts:79-87`. The path of the wait is relative to the root of the app's own API: `api-client.ts:74-76` and `signal-client.ts:294-295`. |
| 11 | Can the client be brought into a request loop by refusals? | OK | A refusal names the topics, marks them and pauses a second: `clients/app-client/src/signal-client.ts:333-347`. A marked topic is not asked again until a new subscription or `reset()`: `signal-client.ts:222-224`, `:126-127`. The loop stops when no topic is left: `signal-client.ts:250-252`. The check script measures it: `checks/resource-signals.mjs:129-139` (one listener call, one request in three seconds). |
| 12 | Do `Teams` show a team that the user is not in, or one of another tenant? | OK | The teams come from the teams of the user's own tenant and are cut down to the ids of that user's memberships: `apps/Management/Registry/MembershipQuery.cs:66-82`. The memberships are the user's own: `MembershipQuery.cs:46-49`. The directory reads the teams of the settings of one membership: `src/PS.AppPlatform/Tenancy/ConfigTenantDirectory.cs:93-121`. |
| 13 | In the sample: is the token stored only as a hash, absent from URLs that reach the server, and is all output on the page text and not HTML? | OK | Only the hash is stored: `samples/MultiTenantSample/Data/ProjectShare.cs:12` and `samples/MultiTenantSample/Database/Scripts/140_CreateProjectShares.sql:11-16` (a unique index on the hash). The token is answered once, when the link is made: `ProjectStatusEndpoints.cs:37-49`. It travels in a header, never in a URL: `samples/MultiTenantSample/wwwroot/index.html:24` (the fragment is not sent), `:49-51` and `:78-80`. All output of the page goes in with `textContent`: `index.html:44-46`, `:61-63`. The host log holds no share token (the grep of task 6). |
| 14 | Does the new endpoint answer a bad request with a bad request? (found by the review) | FINDING, fixed | `PUT api/projects/{id}/status` answered **500** for a body that is not JSON: the `JsonException` of `System.Text.Json` escaped the endpoint (`samples/MultiTenantSample/Api/ProjectStatusEndpoints.cs:57-58` before the fix). The platform's own endpoints catch it and answer 400 (`src/PS.AppPlatform/Endpoints/BackgroundTaskEndpoints.cs:162-165`). Fixed: the endpoint catches `JsonException` and answers 400 (`ProjectStatusEndpoints.cs:57-68`). The test is a case of the check script: `checks/resource-signals.mjs:177-183`; it answers 500 without the fix. |
| 15 | Does the sample's cache keep every answer of the resolver? (found by the code review of this step) | FINDING, fixed | `ProjectAccess.OwnsAsync` asked the database on every call (`samples/MultiTenantSample/Signals/ProjectAccess.cs:73-79` before the fix), so a signed-in user with `X-Project-Id` caused one query per wait, also for a made-up project id. The design says that the class keeps every answer, also a "no", for 30 seconds, and its own comment says so (`ProjectAccess.cs:11-14`); accepted risk B below repeated that. Fixed: the answer is cached with the key `owns:<tenant>:<project>`, with size 1 and the same 30 seconds (`ProjectAccess.cs:73-99`). **There is no test case for this:** the check script talks to the host and cannot see how many queries the host makes, so no case can fail without the fix. The build and the checks show that nothing else broke. |

## Accepted risks

A. **The name of an anonymous resource topic is visible to a caller.** The anonymous endpoint answers 400
`unknown_topic` for a name it does not accept and 403 `forbidden` for a resource topic that the resolver
refused (`SignalEndpoints.cs:63-68` and `:115-122`), so a caller learns which names are registered. The
names of topics are not secret: the client must know the name to ask for it, and the answer names only the
topics that the caller asked for. The refusal itself tells nothing about the resource: not whether it
exists, and not its name, its status or its tenant.

B. **There is no rate limit.** An anonymous caller can make the app's resolver run as often as it likes
(one wait request per call), and a valid token can open many waits at the same time. The cost of one
resolver call is one query at most: the sample caches every answer, also the refusals, for 30 seconds
(the share of a token at `samples/MultiTenantSample/Signals/ProjectAccess.cs:62-67`, the answer whether a
tenant owns a project at `:90-96`), and the cache holds at most 10,000 answers
(`ProjectAccess.cs:24`). The number of waits at the same time is the number of requests at the same time.
This is written down in `docs/security.md`.

C. **The exception of a resolver goes to the log with its text** (question 8). An app that puts a token in
an exception message writes it to the log of the host. The answer never holds it.

## Fixed in this step

1. `PUT api/projects/{id}/status` answered 500 for a body that is not JSON. Now it answers 400, like the
   platform's own endpoints. The test is the seventh case of the check script
   (`.plans/resource-signals-v1/checks/resource-signals.mjs:177-183`).
2. `ProjectAccess.OwnsAsync` asked the database on every call (question 15). Now the answer is cached
   with the key `owns:<tenant>:<project>`, with size 1 and 30 seconds, also a "no"
   (`samples/MultiTenantSample/Signals/ProjectAccess.cs:73-99`). **There is no test case for this:** the
   check script cannot see how many queries the host makes, so no case could fail without the fix.

## Not changed

The behaviour of the platform's endpoints, of the client library and of the sample's data model is as the
steps P02 to P04 made it. No decision of the container plan had to change.
