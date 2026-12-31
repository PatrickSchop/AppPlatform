# resource-signals-v1: execution steps

Container plan: [../resource-signals-v1.md](../resource-signals-v1.md). Progress:
[../resource-signals-v1-progress.md](../resource-signals-v1-progress.md).

A step document gives the context and the required result, and the executor writes the code. Every step has:

- the project context it needs: what to read, what to use, and the rules that apply;
- the files it touches, and what changes in each;
- signatures, data shapes, settings and behaviour;
- the test cases, and the risks that are not verified yet;
- commands to verify the result, and what each command must show;
- the commit message.

## Rules for every step

An executor sub-agent does not commit, push or update the progress file: rules 6 and 7 are for the publish script
and the controller, or for a session that does the step itself.

1. **Strictly in order.** Each step depends on the steps before it. P01 starts only when `client-signals-v1` is verified and
   the 0.4.1 fixes are on `main`.
2. **Read what the step names, and no more.** Open the files and line ranges under "Context" and every file
   you change. Do not explore the project. If something is missing, search for that one name (`git grep`, never a
   recursive search of the whole folder); if that does not settle it, stop and report what context is missing. If the code
   does not match what the step describes, stop and report the difference instead of guessing.
3. **The specification is binding, the implementation is yours.** Keep the signatures, data shapes,
   behaviour and test cases of the step. If one of them cannot work, stop and report. If the step names a
   start patch, apply it (`git apply`) and build on it instead of writing that code again. If the file is
   missing or does not apply, work from the document and say so.
4. **Stay in scope.** Do not edit older plans in `.plans/`, `apps/Management/local.settings.json`, or anything a step
   does not name. Never search or read under `.plans/**/runs/`: it holds large copies of the repository. Never edit
   `templates/content/tinyapp/WebApp/**` by hand: change `starters/angular/**` and run `bash starters/sync-to-template.sh`.
5. **Green before commit.** Run the step's "Verify" commands. All of them must pass.
6. **One commit per step**, on branch `resource-signals-v1` (made from `main`), with the message given at the end of the
   step, then push and wait for the `CI` run. Never push to `main`: that deploys the management app to production. Only
   P06, with approval, does that.
7. **Update the progress file**: step status, commit hash, test counts, and anything that deviated
   from the step. Commit and push that file too.
8. **Never weaken a check to make it pass.** Do not delete a failing test, suppress an error or lower
   a warning level. If you cannot make a check pass, stop and report.
9. **No secrets, keys, tokens, email addresses, or tenant, subscription and object ids** in any committed file or report.
10. **Keep the file format.** Some files use CRLF or start with a byte-order mark: keep what a file has.

## Standard commands

Run from the repository root in Git Bash unless a step says otherwise.

```bash
# Azurite's table service, needed by the signal tests. Start it once; it stays running.
netstat -an | grep -q "127.0.0.1:10002 .*LISTENING" \
  || (azurite-table --silent --skipApiVersionCheck --location "$(cygpath -w "$(mktemp -d)")" >/dev/null 2>&1 &)

# .NET: build once, then both test projects at the same time
dotnet build AppPlatform.slnx -c Release
(dotnet test tests/Management.Tests -c Release --no-build > /tmp/mgmt.log 2>&1; echo "mgmt exit=$?" >> /tmp/mgmt.log) &
(dotnet test tests/PS.AppPlatform.Tests -c Release --no-build > /tmp/plat.log 2>&1; echo "plat exit=$?" >> /tmp/plat.log) &
wait; grep -hE "Passed!|Failed|exit=" /tmp/mgmt.log /tmp/plat.log

# one .NET test class
dotnet test tests/PS.AppPlatform.Tests -c Release --no-build --filter FullyQualifiedName~SignalTests

# Client libraries: build, then the tests at the same time (first `npm ci --prefix clients` if clients/node_modules is missing)
npm run build --prefix clients --workspace @patrickschop/app-client --workspace @patrickschop/app-client-angular --workspace @patrickschop/app-client-react
for p in app-client app-client-angular app-client-react; do
  (cd clients/$p && npm test > /tmp/$p.log 2>&1; echo "$p exit=$?" >> /tmp/$p.log) &
done; wait; grep -hE "Tests |exit=" /tmp/app-client*.log

# the tinyapp template (needs the client libraries built; takes minutes)
bash templates/test-template.sh
```

**Start counts.** Recorded by `client-signals-v1` at commit 22e5b6a (0.4.0): build 0 warnings; Management.Tests 97,
PS.AppPlatform.Tests 320, app-client 138, app-client-angular 57, app-client-react 25 passed, 0 skipped. They were not
measured again while this plan was written, because another plan was being verified in the same working tree. The 0.4.1
fixes can add tests: before P01, run the commands above on `main` and write the counts in the progress file. Those are the
start counts that the steps compare with.

## Steps

| Step | Document | Outcome | Approval |
|---|---|---|---|
| P01 | [step-P01-team-names.md](step-P01-team-names.md) | An app reads its user's teams with names | no |
| P02 | [step-P02-resource-topics.md](step-P02-resource-topics.md) | Resource topics can be declared and raised, a resolver is registered, and wrong setups do not start | no |
| P03 | [step-P03-wait-endpoints.md](step-P03-wait-endpoints.md) | Both wait endpoints serve resource topics, without a leak, wider anonymous access or SQL | no |
| P04 | [step-P04-signal-client.md](step-P04-signal-client.md) | `SignalClient` with headers, anonymous endpoint, `keepAlive` and refusal handling; Angular and React wrappers | no |
| P05 | [step-P05-sample-docs-security.md](step-P05-sample-docs-security.md) | A sample with an anonymous page that follows one resource; docs; security review | no |
| P06 | [step-P06-release.md](step-P06-release.md) | 0.5.0 released; management app deployed and healthy on 0.5.0, so that apps get team names from it | yes: push to `main` (deploys the management app) and package publishing |

## Choices made while detailing

They change none of D1 to D6.

1. **`Teams` is ordered by name**; `TeamIds` keeps its order. The synthetic development team is named `Default`.
2. **`Guid.Empty` is not a resource**: raising for it raises nothing, and a resolver that returns it refuses.
3. **A second `AddSignalResourceResolver` call fails at once**, because an app has one resolver (D4).
4. **The resolver is called for one topic after another**, and for all of them after a refusal, so that the 403 names every
   refused topic and a shared `DbContext` is not used in parallel.
5. **P01 documents team names, and P03 adds the new endpoint to two lists in the docs.** P05 documents resource signals.
6. **A refused topic pauses the client for one second** before it asks for its other topics, so that a listener that subscribes
   again at once makes no tight loop. Only the answer `forbidden` with `topics` counts as such a refusal.
7. **`keepAlive()` is a required member of `PlatformSignals`** (P04). Typed test fakes in apps need it; P05 and P06 say so.
8. **The sample is `MultiTenantSample`** (P05), because the check needs a second tenant. Its resource is a project, opened by a
   share link whose token is stored as a hash. The page is `index.html`, because other files are cached for a year.
9. **Team names in the production membership answer cannot be checked directly** (P06): only an app's own identity may read it. P06
   relies on the deployed version and the tests of P01, one of which reads back the JSON of the endpoint (container plan,
   Verification 3).
