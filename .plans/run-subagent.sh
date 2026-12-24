#!/usr/bin/env bash
# Start one sub-agent of the controller/sub-agent process (.plans/controller-subagent-execution.md §6).
#
#   bash .plans/run-subagent.sh <role> <plan> <step> <name> [model]
#
#   role   planner | executor | status | reviewer | publisher
#   plan   plan name, e.g. platform-update-v1
#   step   run directory under .plans/<plan>/runs/, e.g. P1 or FINAL
#   name   file stem, e.g. 02-exec-P1a-a1; the prompt must exist at
#          .plans/<plan>/runs/<step>/<name>.prompt.md
#   model  executor only: haiku (default) | sonnet | opus. Other roles have a fixed model.
#
# Writes <name>.json and <name>.err next to the prompt. For the read-only roles (planner, status,
# reviewer) it also saves the JSON "result" field as <name>.report.md. Prints "exit=<code>".
#
# The model, permission mode, tool lists and timeout of every role are fixed here, so the
# permission rule that allows this script cannot start an agent with wider rights than §6 gives.

set -u

usage() {
  echo "usage: bash .plans/run-subagent.sh <planner|executor|status|reviewer|publisher> <plan> <step> <name> [haiku|sonnet|opus]" >&2
  exit 2
}

[ $# -ge 4 ] && [ $# -le 5 ] || usage
role=$1 plan=$2 step=$3 name=$4 model_arg=${5:-}

# Names become paths: allow only plain names, no slashes or "..".
for value in "$plan" "$step" "$name"; do
  if ! [[ $value =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]] || [[ $value == *..* ]]; then
    echo "invalid name: '$value'" >&2
    exit 2
  fi
done

if [ -n "$model_arg" ] && [ "$role" != executor ]; then
  echo "only the executor takes a model argument" >&2
  exit 2
fi

case $role in
  planner)
    model=opus mode=default timeout_s=600
    allowed=(Read Glob Grep)
    disallowed=(Edit Write Bash)
    ;;
  executor)
    model=${model_arg:-haiku}
    case $model in haiku|sonnet|opus) ;; *) echo "invalid executor model: '$model'" >&2; exit 2 ;; esac
    mode=acceptEdits timeout_s=1200
    allowed=(Read Glob Grep Edit Write Bash)
    disallowed=("Bash(git commit:*)" "Bash(git push:*)" "Bash(git tag:*)" "Bash(git reset:*)"
                "Bash(git rebase:*)" "Bash(git merge:*)" "Bash(gh:*)")
    ;;
  status)
    model=haiku mode=default timeout_s=600
    allowed=(Read Glob Grep Bash)
    disallowed=(Edit Write "Bash(git commit:*)" "Bash(git push:*)")
    ;;
  reviewer)
    model=sonnet mode=default timeout_s=600
    allowed=(Read Glob Grep "Bash(git diff:*)" "Bash(git log:*)" "Bash(git show:*)" "Bash(git status:*)")
    disallowed=(Edit Write)
    ;;
  publisher)
    model=haiku mode=acceptEdits timeout_s=1800
    allowed=(Read Glob Grep Write "Bash(git:*)" "Bash(gh:*)")
    disallowed=("Bash(git push --force:*)" "Bash(git push -f:*)" "Bash(git reset:*)")
    ;;
  *)
    usage
    ;;
esac

# Always run from the repository root (the parent of this script's folder).
cd "$(dirname "$0")/.." || exit 2

run=".plans/$plan/runs/$step"
prompt="$run/$name.prompt.md"
if [ ! -f "$prompt" ]; then
  echo "prompt not found: $prompt" >&2
  exit 2
fi

# The env -u prefix lets a child claude start inside the controller's Claude Code session (§6).
env -u CLAUDECODE -u CLAUDE_CODE_CHILD_SESSION -u CLAUDE_CODE_SESSION_ID \
    -u CLAUDE_CODE_MESSAGING_SOCKET -u CLAUDE_CODE_MESSAGING_TOKEN \
    -u CLAUDE_CODE_SESSION_ATTENDED -u CLAUDE_CODE_ENTRYPOINT \
  timeout "$timeout_s" claude -p \
    --model "$model" \
    --output-format json \
    --permission-mode "$mode" \
    --allowedTools "${allowed[@]}" \
    --disallowedTools "${disallowed[@]}" \
    < "$prompt" > "$run/$name.json" 2> "$run/$name.err"
code=$?

# Read-only roles cannot write their report; save the final message as the report (§6).
case $role in
  planner|status|reviewer)
    if [ -s "$run/$name.json" ]; then
      # PYTHONUTF8=1: on Windows, Python would otherwise write the report in cp1252 and fail on non-ASCII text.
      PYTHONUTF8=1 python -c "import json,sys; print(json.load(open(sys.argv[1],encoding='utf-8')).get('result') or '')" \
        "$run/$name.json" > "$run/$name.report.md" 2>> "$run/$name.err"
    fi
    ;;
esac

echo "exit=$code"
exit "$code"
