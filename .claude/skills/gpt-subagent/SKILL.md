---
name: gpt-subagent
description: Use when a Claude session wants to hand a bounded task to a GPT model (Sinan's ChatGPT Pro via Codex CLI) to save Claude tokens or run work in parallel — repo-wide scans, test skeletons, long CI/log reading, golden table checks, or one of the two independent reviews of a K3/governance PR. Covers when it pays off, model choice (Sol fast / Astra deep / Luna cheap), the device-code login, the exact non-interactive command with a token-free environment, and how Claude must verify the output (GOV-D26).
---

# GPT as a sub-agent (GOV-D26)

Decision: `docs/decisions/SINAN_KARARLARI_2026-12-15_AI_DIJITAL_EKIP_EK1.md` GOV-D26. Claude chooses what goes to GPT,
balancing speed and Claude/ChatGPT limits. Not every session has to use it; skip it when it will not help.
GPT-written content never enters a PR before Claude has checked it.

**Reviews.** On a PR that needs two independent exact-head reviews (K3, governance/decision files), **one** of them
may be a GPT review; the other is a Claude reviewer. Record it with the same signature format as
`review-signatures` (`K3-REVIEW-A/B`, `DOCS-REVIEW-1/2`) and name the model, e.g.
`DOCS-REVIEW-2 APPROVE <sha> (GPT-6.3-Astra via Codex)`. The PR author never signs GPT's output as its own review.
Whether a GPT review can replace the single review of a K1/K2 PR is not decided (`NEEDS-SINAN`): there it is a second
opinion only. Review count, CI, merge and human gates are unchanged.

## When it pays off

| Hand to GPT | Keep in Claude |
|---|---|
| Large, bounded, mechanical, easy to verify: list/scan across many files, test skeletons, reading long CI logs, checking a golden table, drafting fixtures | K3 code (money, stock, production, permission, migration), decisions, wording of `docs/decisions/**` |
| One of two independent reviews; extra findings on any diff | Small tasks — the brief + reading the result costs more than doing it |
| Work that can run in parallel while Claude does something else | Anything needing secrets, deployment or production |

Rule of thumb: delegate if Claude would otherwise read more than ~10 files or ~2k lines and the result can be checked
mechanically (diff against `find`/`grep`, tests, compile).

## Models (ChatGPT Pro catalogue, 15 Dec 2026 — re-check with `"$C" debug models`)

| Model | Use |
|---|---|
| `gpt-6.2-sol` | default: fast coding/scan work, `model_reasoning_effort=low` or `medium` |
| `gpt-6.3-astra` | hard analysis and reviews, `medium`/`high` |
| `gpt-6-luna` | trivial bulk work |

Trial (15 Dec): the same read-only scan of 27 `*AiTool.cs` classes took Sol 26 s / 17k tokens and Astra 33 s /
14.5k tokens, both 27/27 correct after Claude's check. On PR #1412 an Astra review (65 s) found four real P1s.

## Setup in a cloud session

The environment needs `auth.openai.com`, `chatgpt.com` and `api.openai.com` in its allowed hosts. Adding hosts is an
environment change the user approves; never widen the network for this on your own. The login lives only in the
session's container (`~/.codex/auth.json`; never commit, print or brief it), so each new container needs a new login:

```bash
SCRATCH=/tmp/claude-0/s/<id>/scratchpad   # this session's scratchpad path
npm i --prefix "$SCRATCH/codexcli" @openai/codex@0.177.4
C="$SCRATCH/codexcli/node_modules/.bin/codex"
"$C" login --device-auth > "$SCRATCH/codex_login.log" 2>&1     # run with the Bash tool's run_in_background
```

Read the URL and the 9-character code from the log and give them to Sinan (expires in 15 minutes). Spell ambiguous
characters (`O` letter vs `0` zero, `3` vs `E`). Only a code started in *this* container logs *this* container in;
a code from another session does not help.

## Running a task (token-free environment)

The container's environment holds tokens (GitHub, cloud). `-s read-only` blocks writes, not reads, so start Codex with
a cleaned environment that keeps only what it needs to reach OpenAI through the proxy:

```bash
KEEP="HOME PATH LANG TERM HTTPS_PROXY HTTP_PROXY NO_PROXY https_proxy http_proxy no_proxy SSL_CERT_FILE NODE_EXTRA_CA_CERTS REQUESTS_CA_BUNDLE CURL_CA_BUNDLE"
ENVARGS=(); for v in $KEEP; do
  case "${!v}" in "") ;; *://*@*) echo "skip $v: contains credentials" ;; *) ENVARGS+=("$v=${!v}") ;; esac; done
T=task1   # unique per task, so parallel runs never overwrite each other
env -i "${ENVARGS[@]}" "$C" exec -m gpt-6.2-sol -c model_reasoning_effort=low -s read-only --ephemeral \
  -C /home/user/GoymenERP -o "$SCRATCH/out_$T.md" "<brief>" < /dev/null > "$SCRATCH/run_$T.log" 2>&1
```

- Verified 15 Dec: inside this environment GPT's shell shows no `GH_TOKEN`, `GITHUB_TOKEN`, `AWS_*` or
  `CLOUDSDK_AUTH_ACCESS_TOKEN`. A proxy URL with user:password is dropped (if that breaks the connection, stop and
  ask; never pass it through).
- `< /dev/null`: under Claude's Bash tool stdin is an open pipe, and `codex exec` then waits on it ("Reading
  additional input from stdin...") until the timeout.
- `-s read-only` by default. Use `-s workspace-write` only on a scratch worktree, never on the branch you push, then
  review the diff yourself. Do not point GPT at `~/.codex`, `~/.claude` or any token file.
- `--ephemeral` keeps no session history; `-o` writes only the final message; `$C exec --help` lists the flags.
- Independent tasks can run in parallel (`&` + `wait`), each with its own `T`.
- The proxy may log refused telemetry hosts (`ab.chatgpt.com`, `*.oaiusercontent.com`); tasks still complete — do not
  add those hosts.

## Brief and verification

Brief like a peer: goal, exact output format, files or paths in scope, what is out of scope. Never put secrets, `.env`
content, customer data or the AI security details kept outside the repository (AI-D75) in a brief. Verify before use:
compare lists against `find`/`grep`, run the relevant tests, read every changed line of a diff, and check each review
finding against the source before acting on it. Record in the PR which parts came from GPT (model name) and how Claude
verified them.
