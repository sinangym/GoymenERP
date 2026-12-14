---
name: gpt-subagent
description: Use when a Claude session wants to hand a bounded task to a GPT model (Sinan's ChatGPT Pro via Codex CLI) to save Claude tokens or run work in parallel — repo-wide scans, test skeletons, long CI/log reading, golden table checks, a second-opinion review. Covers when it pays off, model choice (Sol fast / Astra deep / Luna cheap), the device-code login, the exact non-interactive command, and how Claude must verify the output (GOV-D25).
---

# GPT as a sub-agent (GOV-D25)

Decision: `docs/decisions/SINAN_KARARLARI_2026-12-15_DIJITAL_EKIP.md` GOV-D25. Claude chooses what goes to GPT,
balancing speed and Claude/ChatGPT limits. Not every session has to use it; skip it when it will not help.
GPT output never enters a PR before Claude has checked it. Review, CI, merge and human gates are unchanged; whether a
GPT review counts as an *independent* review is not decided (`NEEDS-SINAN`), so do not sign `REVIEW-READY`/`DELTA-OK`
on GPT's word alone.

## When it pays off

| Hand to GPT | Keep in Claude |
|---|---|
| Large, bounded, mechanical, easy to verify: list/scan across many files, test skeletons, reading long CI logs, checking a golden table, drafting fixtures | K3 code (money, stock, production, permission, migration), decisions, anything touching `docs/decisions/**` wording |
| A second opinion review of a diff (extra findings, not a signature) | Small tasks — the brief + reading the result costs more than doing it |
| Work that can run in parallel while Claude does something else | Anything needing secrets, deployment or production |

Rule of thumb: delegate if Claude would otherwise read more than ~10 files or ~2k lines and the result can be checked
mechanically (diff against `find`/`grep`, tests, compile).

## Models (ChatGPT Pro catalogue, 15 Dec 2026 — re-check with `codex debug models`)

| Model | Use |
|---|---|
| `gpt-6.2-sol` | default: fast coding/scan work, `model_reasoning_effort=low` or `medium` |
| `gpt-6.3-astra` | hard analysis, second-opinion review, `medium`/`high` |
| `gpt-6-luna` | trivial bulk work |

Trial (15 Dec, same read-only scan of 27 `*AiTool.cs` classes): Sol 26 s / 17k tokens, Astra 33 s / 14.5k tokens,
both 27/27 correct after Claude's check.

## Setup in a cloud session

The environment must allow `auth.openai.com`, `chatgpt.com`, `api.openai.com`. Login lives only in the session's
container (`~/.codex/auth.json`, never commit or print it), so each new container needs a new login:

```bash
npm i --prefix "$SCRATCH/codexcli" @openai/codex          # SCRATCH = the session scratchpad
"$SCRATCH/codexcli/node_modules/.bin/codex" login --device-auth > "$SCRATCH/codex_login.log" 2>&1   # run in background
```

Give Sinan the URL and the 9-character code from the log (it expires in 15 minutes). Spell ambiguous characters
(`O` letter vs `0` zero, `3` vs `E`). Only a code started in *this* session's container logs *this* container in.

## Running a task

```bash
C="$SCRATCH/codexcli/node_modules/.bin/codex"
"$C" exec -m gpt-6.2-sol -c model_reasoning_effort=low -s read-only --ephemeral \
  -C /home/user/GoymenERP -o "$SCRATCH/out.md" "<brief>" < /dev/null > "$SCRATCH/run.log" 2>&1
```

- `< /dev/null` is required: without it `codex exec` waits on stdin forever.
- `-s read-only` by default. Use `-s workspace-write` only on a scratch worktree, never on the branch you push, then
  review the diff yourself.
- `--ephemeral` keeps no session history; `-o` writes only the final message.
- Independent tasks can run in parallel (`&` + `wait`).
- The proxy may log refused telemetry hosts (`ab.chatgpt.com`, `*.oaiusercontent.com`); tasks still complete — do not
  add those hosts.

## Brief and verification

Brief like a peer: goal, exact output format, files or paths in scope, what is out of scope. Then verify before use:
compare lists against `find`/`grep`, run the relevant tests, read every changed line of a diff. Record in the PR body
which parts came from GPT (model name) and how Claude verified them. Never send secrets, `.env` files or customer data
in a brief.
