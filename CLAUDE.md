# CLAUDE.md

Project instructions for Claude Code in this repository.

## Plan documents

- Plans are written and executed with the `plan-execution` plugin, installed once per machine
  from `PatrickSchop/claude-plan-execution`. This repository holds no copy of the process.
- Container plan `.plans/<plan>.md`, step documents `.plans/<plan>/step-*.md`, progress
  `.plans/<plan>-progress.md`.
- Step documents are written so a small model (haiku) can execute them: exact files, code,
  commands and expected output. Keep new step documents to that standard.
- `.plans/**/runs/` holds sub-agent prompts, reports and raw JSON output. It is history: never
  delete or rewrite it. It is git-ignored, so it exists only on the machine that ran the plan.
  Anything worth keeping goes into the progress file, which is committed.
