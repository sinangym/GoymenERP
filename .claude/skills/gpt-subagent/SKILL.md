---
name: gpt-subagent
description: Use when a Claude session wants to hand a bounded task to a GPT model (Sinan's ChatGPT Pro via Codex CLI) to speed up GöymenERP coding, testing or review and to save Claude tokens — repo-wide scans, test skeletons, long CI/log reading, golden table checks, or one of the two independent reviews of a K3/governance PR. Covers when it pays off, model choice (Sol fast / Astra deep / Luna cheap), the device-code login, the gpt.sh runner (unprivileged user, token-free, exact-commit copy), the standard review brief and how Claude verifies the output (GOV-D26).
---

# GPT as a sub-agent (GOV-D26)

Decision: `docs/decisions/SINAN_KARARLARI_2026-12-15_GPT_ALT_AJAN.md` GOV-D26. Any GöymenERP session may use it.
The session chooses what goes to GPT, balancing speed and Claude/ChatGPT limits; not every session has to use it,
and it is skipped when it will not help. GPT-written code or text never enters a PR before Claude has checked it.

## When it pays off

| Hand to GPT | Keep in Claude |
|---|---|
| Large, bounded, mechanical, easy to verify: list/scan across many files, test skeletons, reading long CI logs, checking a golden table, drafting fixtures | K3 code (money, stock, production, permission, migration), decisions, wording of `docs/decisions/**` |
| One of the two independent reviews of a K3/governance PR (below); extra findings on any diff | Small tasks — the brief + reading the result costs more than doing it |
| Work that can run in parallel while Claude does something else | Anything needing secrets, deployment or production |

Rule of thumb: delegate if Claude would otherwise read more than ~10 files or ~2k lines and the result can be checked
mechanically (compare with `find`/`grep`, run tests, compile).

## Models (ChatGPT Pro catalogue, 15 Dec 2026 — re-check with `codex debug models`)

| Model | Use |
|---|---|
| `gpt-6.2-sol` | default: fast coding/scan work, effort `low` or `medium` |
| `gpt-6.3-astra` | hard analysis and reviews, effort `medium`/`high` |
| `gpt-6-luna` | trivial bulk work |

Measured 15 Dec: a read-only scan of 27 `*AiTool.cs` classes took Sol 26 s and Astra 33 s, both 27/27 correct after
Claude's check; Astra reviews of PR #1412 took 45–65 s and found real P1s that two Claude reviews also found.

## Setup (once per container)

The goymenerp environment allows `auth.openai.com`, `chatgpt.com`, `api.openai.com` and its setup script installs
`@openai/codex@0.177.4`. Never widen the network yourself; host changes are environment changes the user approves.

```bash
G=.claude/skills/gpt-subagent/gpt.sh          # from the repository root
"$G" setup                                    # Codex CLI, user "codexgpt", public CA bundle copy
"$G" login > "$SCRATCH/codex_login.log" 2>&1  # Bash tool with run_in_background; SCRATCH = your scratchpad
```

Read the URL and the 9-character code from the log and give them to Sinan in your reply (expires in 15 minutes).
Spell ambiguous characters (`O` letter vs `0` zero, `3` vs `E`). A code started in another session's container does
not log yours in. `"$G" status` shows the login.

## Running a task

```bash
"$G" run gpt-6.2-sol low HEAD "$SCRATCH/out_scan.md" "<brief>"
```

- GPT runs as the unprivileged user `codexgpt` with a cleaned environment (`env -i`: only HOME, PATH, LANG, proxy and
  a CA copy; a proxy URL with user:password is dropped) on a `git archive` copy of the given commit, with
  `-s read-only`, `--ephemeral` and `< /dev/null` (without it `codex exec` waits on the Bash tool's open stdin).
- Verified 15 Dec: as `codexgpt`, `/root`, `/proc/*/environ` of the session's processes, the session ingress token
  and `/root/.codex/auth.json` are not readable and no token variable is set. GPT can read the repository copy and
  world-readable system files. Remaining risk: anything world-readable in the container; do not make secrets
  world-readable and do not pass paths outside the copy in a brief.
- One output file per task, so parallel runs (`&` + `wait`) never overwrite each other.
- Changes GPT proposes come back as text or a patch in the output; Claude applies and checks them on its own branch.
- The proxy may log refused telemetry hosts (`ab.chatgpt.com`, `*.oaiusercontent.com`); tasks still complete — do not
  add those hosts.

## GPT as one of two independent reviews (K3, governance/decision PRs)

The other review is a Claude reviewer as before. The GPT review must not carry the author's context (SAT-D13):

1. Prefer that a session other than the PR author (coordinator/review session) runs it. If the author runs it, use
   only the standard brief below, unchanged except for the placeholders.
2. Run it on the exact head: `"$G" review gpt-6.3-astra medium origin/main <head-sha> "$SCRATCH/review_<pr>_<sha7>.md" "<brief>"`
   (the copy then also holds `PR.diff` = `git diff origin/main...<head-sha>`).
3. Post the output unchanged in the review comment, with model, effort, commit and the brief, and the signature line
   in the `review-signatures` format with the model named, e.g.
   `K3-REVIEW-B APPROVE <sha> (GPT-6.3-Astra via Codex, effort medium)`. Nobody signs GPT's output as their own review.
4. Before acting on a finding, the author checks it against the source, as with any review.

Standard brief (fill `<…>` only):

```
You are an independent reviewer of GöymenERP PR #<n>, exact head <sha>, class <K3|DOCS>. This directory is that
commit. Read AGENTS.md, .claude/skills/review-signatures/SKILL.md and the skills it points to for this kind of change.
The change under review is PR.diff in this directory; read the changed files in full. Report concrete problems
only, each with severity P0-P3, file:line and one sentence, in Turkish. End with exactly one line:
<K3-REVIEW-B|DOCS-REVIEW-2> <APPROVE|REQUEST-CHANGES> <sha> (<model> via Codex)
Approve only if no P0/P1/P2 remains.
```

In K1/K2 PRs (one review) GPT is a second opinion only; whether it may replace that review is `NEEDS-SINAN`.

## Brief and verification (all tasks)

Brief like a peer: goal, exact output format, files or paths in scope, what is out of scope. Never put secrets,
`.env` content, customer data or the AI security details kept outside the repository (AI-D75) in a brief. Verify
before use: compare lists against `find`/`grep`, run the relevant tests, read every changed line, check each finding
against the source. Record in the PR which parts came from GPT (model name) and how Claude verified them.
