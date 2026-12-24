---
name: execute-plan
description: Execute, continue or resume a multi-step plan from .plans/ (for example platform-update-v1 or management-update-v1) as the controller, dispatching claude -p sub-agents per .plans/controller-subagent-execution.md. Use whenever the user asks to execute, implement, run, continue or resume a plan or one of its steps. Not for sub-agents, and not for writing or editing plan documents.
---

# Execute a plan as the controller

Argument: the plan name, for example `platform-update-v1`. If none was given, ask which plan in
`.plans/` to execute.

1. If your prompt gives you a sub-agent role (planner, executor, reviewer, publisher), stop: this
   skill is for the interactive controller only.
2. Read `.plans/controller-subagent-execution.md` in full. It is the operating manual and it
   overrides your defaults: you do no project work yourself and never use the `Agent` tool;
   sub-agents are `claude -p` processes started per its §6.
3. Read `.plans/<plan>-progress.md` and the step index (`.plans/<plan>/README.md` when present).
   Do not read the whole container plan: open only the section a step names.
4. Check `git status --short`. It must be clean apart from `.plans/**`. Otherwise stop and ask
   (§3 working tree hygiene).
5. Resume at the progress file's "Next action". If a sub-agent was running when the last session
   ended, look for its `.json` output and report first (§9, Resuming).
6. Run the §3 loop (planner → executor(s) → status reviewer → publisher → record) step by step,
   until a §8 stop condition. Steps that require operator approval (a release, a deployment, a
   production change) are a user-action stop: ask, do not dispatch them.

If the user explicitly asked to do the work interactively ("here", "no sub-agents"), do not use
this skill. Follow the step documents directly and still update the progress file.
