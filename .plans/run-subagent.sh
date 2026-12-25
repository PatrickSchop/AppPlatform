#!/usr/bin/env bash
# Start one sub-agent of the controller/sub-agent process (.plans/controller-subagent-execution.md §6).
#
#   bash .plans/run-subagent.sh <role> <plan> <step> <name> [level]
#
#   role   planner | executor | status | reviewer | publisher
#   plan   plan name, e.g. platform-update-v1
#   step   run directory under .plans/<plan>/runs/, e.g. P1 or FINAL
#   name   file stem, e.g. 02-exec-P1a-a1; the prompt must exist at
#          .plans/<plan>/runs/<step>/<name>.prompt.md
#   level  executor only: light | standard (default) | heavy.
#          Status and publisher take their level from role.<role> in the config.
#          Planner and reviewer have fixed models (§6 table).
#
# The script accepts levels only, never model names. .plans/subagent-models.conf maps each level to a
# model: level.<name>=claude:<haiku|sonnet|opus> or level.<name>=openrouter:<OpenRouter slug>.
# OpenRouter levels need OPENROUTER_API_KEY, from the environment or from .plans/.openrouter.env
# (git-ignored).
#
# Writes <name>.json and <name>.err next to the prompt. For the read-only roles (planner, status,
# reviewer) it also saves the JSON "result" field as <name>.report.md. For OpenRouter runs it appends
# the account usage before and after the run to <name>.or-usage.txt (real spend; total_cost_usd is not
# reliable for non-Anthropic models). Prints "backend=... level=... model=..." and "exit=<code>".
#
# The permission mode, tool lists and timeout of every role are fixed here, so the permission rule
# that allows this script cannot start an agent with wider rights than §6 gives.

set -u

usage() {
  echo "usage: bash .plans/run-subagent.sh <planner|executor|status|reviewer|publisher> <plan> <step> <name> [light|standard|heavy]" >&2
  exit 2
}

[ $# -ge 4 ] && [ $# -le 5 ] || usage
role=$1 plan=$2 step=$3 name=$4 level_arg=${5:-}

# Names become paths: allow only plain names, no slashes or "..".
for value in "$plan" "$step" "$name"; do
  if ! [[ $value =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]] || [[ $value == *..* ]]; then
    echo "invalid name: '$value'" >&2
    exit 2
  fi
done

if [ -n "$level_arg" ] && [ "$role" != executor ]; then
  echo "only the executor takes a level argument" >&2
  exit 2
fi

backend=claude level=
case $role in
  planner)
    model=opus mode=default timeout_s=600
    allowed=(Read Glob Grep)
    disallowed=(Edit Write Bash)
    ;;
  executor)
    level=${level_arg:-standard}
    case $level in light|standard|heavy) ;; *) echo "invalid executor level: '$level'" >&2; exit 2 ;; esac
    mode=acceptEdits timeout_s=1200
    allowed=(Read Glob Grep Edit Write Bash)
    disallowed=("Bash(git commit:*)" "Bash(git push:*)" "Bash(git tag:*)" "Bash(git reset:*)"
                "Bash(git rebase:*)" "Bash(git merge:*)" "Bash(gh:*)")
    ;;
  status)
    mode=default timeout_s=600
    allowed=(Read Glob Grep Bash)
    disallowed=(Edit Write "Bash(git commit:*)" "Bash(git push:*)")
    ;;
  reviewer)
    model=sonnet mode=default timeout_s=600
    allowed=(Read Glob Grep "Bash(git diff:*)" "Bash(git log:*)" "Bash(git show:*)" "Bash(git status:*)")
    disallowed=(Edit Write)
    ;;
  publisher)
    mode=acceptEdits timeout_s=1800
    allowed=(Read Glob Grep Write "Bash(git:*)" "Bash(gh:*)")
    disallowed=("Bash(git push --force:*)" "Bash(git push -f:*)" "Bash(git reset:*)")
    ;;
  *)
    usage
    ;;
esac

# Always run from the repository root (the parent of this script's folder).
cd "$(dirname "$0")/.." || exit 2

# conf_get <key>: value of "key=value" in the model config (last match wins), spaces and CR removed.
conf="$(pwd)/.plans/subagent-models.conf"
conf_get() {
  [ -f "$conf" ] || return 0
  awk -F= -v k="$1" '{ sub(/\r$/, "") } $1 == k { v = substr($0, index($0, "=") + 1) } END { print v }' "$conf" | tr -d ' \t'
}

# Status and publisher take their level from the config.
case $role in
  status|publisher) level=$(conf_get "role.$role"); level=${level:-light} ;;
esac

# Resolve the level to a backend and a model, using the config. Planner and reviewer keep their model.
if [ -n "$level" ]; then
  case $level in light|standard|heavy) ;; *) echo "invalid level '$level' for role $role in $conf" >&2; exit 2 ;; esac
  spec=$(conf_get "level.$level")
  if [ -z "$spec" ]; then echo "level '$level' is not defined in $conf" >&2; exit 2; fi
  backend=${spec%%:*} model=${spec#*:}
  case $backend in
    claude)
      case $model in haiku|sonnet|opus) ;; *) echo "level '$level' in $conf must name haiku, sonnet or opus" >&2; exit 2 ;; esac ;;
    openrouter)
      case $model in */*) ;; *) echo "level '$level' in $conf needs an OpenRouter slug (vendor/model)" >&2; exit 2 ;; esac ;;
    *) echo "level '$level' in $conf: the backend must be claude or openrouter" >&2; exit 2 ;;
  esac
fi

run=".plans/$plan/runs/$step"
prompt="$run/$name.prompt.md"
if [ ! -f "$prompt" ]; then
  echo "prompt not found: $prompt" >&2
  exit 2
fi

# OpenRouter: point the child claude at OpenRouter for this process only. ANTHROPIC_API_KEY must be an
# empty string (unset would fall back to Anthropic). The DEFAULT_*_MODEL variables send Claude Code's
# background calls to the same slug, so they are not billed at Anthropic rates.
or_env=()
or_usage() {  # cumulative OpenRouter account usage in USD, or "unknown"
  local out
  out=$(curl -s -m 20 -H "Authorization: Bearer $OPENROUTER_API_KEY" https://openrouter.ai/api/v1/key |
        python -c "import json,sys; d=json.load(sys.stdin); d=d.get('data',d); print(d.get('usage',''))" 2>/dev/null)
  echo "${out:-unknown}"
}
if [ "$backend" = openrouter ]; then
  [ -f .plans/.openrouter.env ] && . ./.plans/.openrouter.env
  if [ -z "${OPENROUTER_API_KEY:-}" ]; then
    echo "level '$level' needs OPENROUTER_API_KEY (environment or .plans/.openrouter.env); nothing was started" >&2
    exit 2
  fi
  or_env=(
    "ANTHROPIC_BASE_URL=https://openrouter.ai/api"
    "ANTHROPIC_AUTH_TOKEN=$OPENROUTER_API_KEY"
    "ANTHROPIC_API_KEY="
    "ANTHROPIC_DEFAULT_HAIKU_MODEL=$model"
    "ANTHROPIC_DEFAULT_SONNET_MODEL=$model"
    "ANTHROPIC_DEFAULT_OPUS_MODEL=$model"
    "CLAUDE_CODE_SUBAGENT_MODEL=$model"
    "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1"
  )
  or_before=$(or_usage)
fi
echo "backend=$backend level=${level:-fixed} model=$model"

# The env -u prefix lets a child claude start inside the controller's Claude Code session (§6).
env -u CLAUDECODE -u CLAUDE_CODE_CHILD_SESSION -u CLAUDE_CODE_SESSION_ID \
    -u CLAUDE_CODE_MESSAGING_SOCKET -u CLAUDE_CODE_MESSAGING_TOKEN \
    -u CLAUDE_CODE_SESSION_ATTENDED -u CLAUDE_CODE_ENTRYPOINT \
    ${or_env[@]+"${or_env[@]}"} \
  timeout "$timeout_s" claude -p \
    --model "$model" \
    --output-format json \
    --permission-mode "$mode" \
    --allowedTools "${allowed[@]}" \
    --disallowedTools "${disallowed[@]}" \
    < "$prompt" > "$run/$name.json" 2> "$run/$name.err"
code=$?

if [ "$backend" = openrouter ]; then
  or_after=$(or_usage)
  printf 'level=%s model=%s usage_before=%s usage_after=%s\n' "$level" "$model" "$or_before" "$or_after" >> "$run/$name.or-usage.txt"
  echo "usage_before=$or_before usage_after=$or_after (cumulative; the difference is this run's spend)"
  if [ "$code" -ne 0 ] || grep -Eq '"is_error"[[:space:]]*:[[:space:]]*true' "$run/$name.json" 2>/dev/null; then
    echo "openrouter run failed: level=$level model=$model. Not retried on the subscription; the planner decides." >&2
  fi
fi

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
