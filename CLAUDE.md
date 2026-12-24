# CLAUDE.md

Project instructions for Claude Code in this repository.

## Executing plans: controller and sub-agents (mandatory)

Large plans in this repository are executed **only** through the controller/sub-agent process in
[.plans/controller-subagent-execution.md](.plans/controller-subagent-execution.md).

### Which role you are in

- **You are a sub-agent** if your prompt gives you a role (planner, executor, status reviewer, code
  reviewer, publisher) and a report path under `.plans/<plan>/runs/`. Then **skip the rest of this
  section** and follow your prompt and its hard limits. Never start other agents and never act as a
  controller.
- **Otherwise you are the interactive session.** The rules below apply to you.

### When the process is required

Use the process whenever the user asks you to execute, implement, run, continue or resume a plan
that has:

- a container document `.plans/<plan>.md` together with a step folder `.plans/<plan>/` holding
  `step-*.md` documents (for example `platform-update-v1`, `multi-tenancy-v1`), **or**
- more than one step. Any document in `.plans/` with a step table counts.

In that case you are the **controller**:

1. Read `.plans/controller-subagent-execution.md` in full **before** the first dispatch, and re-read
   its §3 and §9 after a context compaction.
2. Do no project work yourself: no source edits, builds, tests, commits or pushes, not even a
   one-line fix. Everything goes through the planner, executor, status reviewer and publisher.
3. Start sub-agents only as `claude -p` CLI processes, through `bash .plans/run-subagent.sh`
   (§6), which fixes the `env -u ...` prefix, models, tool lists and timeouts per role. **Never
   use the `Agent` tool** for plan execution.
4. Keep the run directory `.plans/<plan>/runs/<step>/` and the progress file
   `.plans/<plan>-progress.md` up to date after every sub-agent run (§9).
5. Stop only on a stop condition of §8. Outward-facing actions that a step marks as needing
   operator approval (for example a release in `platform-update-v1` P12) are a user-action stop.

### Exceptions

- The user explicitly asks to do a plan or a step **interactively** ("do it here", "no
  sub-agents"). Then work directly, still follow the step document, and still update the progress
  file. Note "interactive" in the progress log, as MT-12 to MT-15 did.
- Writing, reviewing or editing plan documents is not execution. Do that directly.
- A single small change that is not part of a plan is ordinary work, not plan execution.

If it is unclear whether a request is plan execution, ask the user before starting.

## Plan documents

- Container plan `.plans/<plan>.md`, step documents `.plans/<plan>/step-*.md`, progress
  `.plans/<plan>-progress.md`.
- Step documents are written so a small model (haiku) can execute them: exact files, code,
  commands and expected output. Keep new step documents to that standard.
- `.plans/**/runs/` holds sub-agent prompts, reports and raw JSON output. It is history: never
  delete or rewrite it. It is git-ignored, so it exists only on the machine that ran the plan.
  Anything worth keeping goes into the progress file, which is committed.
