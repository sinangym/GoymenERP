---
name: gpt-subagent
description: Use when a Claude session wants to hand a bounded task to a GPT model (Sinan's ChatGPT Pro via Codex CLI) to speed up GöymenERP coding, testing or review and to save Claude tokens — repo-wide scans, test skeletons, reading long files in the repository, golden table checks, or one of the two independent reviews of a K3/governance PR. Covers when it pays off, model choice (Sol fast / Astra deep / Luna cheap), the device-code login, the gpt.sh runner (unprivileged user without the session's tokens, network-less read-only sandbox, exact-commit copy, secret-checked output), the standard review brief and how Claude verifies the output (GOV-D26).
---

# GPT as a sub-agent (GOV-D26)

Decision: `docs/decisions/SINAN_KARARLARI_2026-12-15_GPT_ALT_AJAN.md` GOV-D26. Any GöymenERP session may use it.
The session chooses what goes to GPT, balancing speed and Claude/ChatGPT limits; not every session has to use it,
and it is skipped when it will not help. GPT-written code or text never enters a PR before Claude has checked it.

Human guide (the review-recording and re-run rules, narrative form): [`docs/engineering/reviews-and-merge.md`](../../../docs/engineering/reviews-and-merge.md). Keep both in sync when one of those rules changes.

## When it pays off

| Hand to GPT | Keep in Claude |
|---|---|
| Large, bounded, mechanical, easy to verify: list/scan across many files, test skeletons, reading long files in the repository (generated contracts, inventories; GPT gets only repository content, so not CI logs), checking a golden table, drafting fixtures | K3 code (money, stock, production, permission, migration), decisions, wording of `docs/decisions/**` |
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
Claude's check; an Astra review of a governance PR took 45–65 s.

## Setup (once per container)

The goymenerp environment allows `auth.openai.com`, `chatgpt.com`, `api.openai.com` and its setup script installs
`@openai/codex@0.177.4`. Never widen the network yourself; host changes are environment changes the user approves.

Bootstrap: GOV-D26 enters main with the `claude/tren-12` → main merge. Until then `gpt.sh` is not on `origin/main`,
the `git show` below fails, and no session uses GPT (the rule is not in force yet).

```bash
git fetch -q origin +refs/heads/main:refs/remotes/origin/main   # repository root; gpt.sh runs as root: main's copy,
G="$SCRATCH/gpt.sh"                           # never one from a branch or PR under review (an author's own selftest: below)
git show refs/remotes/origin/main:.claude/skills/gpt-subagent/gpt.sh > "$G" && chmod 700 "$G"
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

- GPT runs as the unprivileged user `codexgpt` with a cleaned environment (`env -i`: only HOME, USER, PATH, LANG, proxy
  variables and CA variables pointing to a CA copy; a proxy URL with user:password is dropped) on an exact copy of the given commit's tree (blob
  bytes as committed; unlike `git archive`, no `.gitattributes` export-ignore/export-subst can hide or change files), with
  `-s read-only`, `--ephemeral` and `< /dev/null` (without it `codex exec` waits on the Bash tool's open stdin).
- `-s read-only` is a **load-bearing control**: inside it GPT's commands have no network (`socket: Operation not
  permitted`). The session machine's network path carries the session's authority, so `codexgpt` outside the
  sandbox could act as the session. Never run GPT with `danger-full-access`,
  `workspace-write` with network, or a sandbox/approval bypass flag.
- The sandbox does not cover Codex's own remote tools. With Sinan's ChatGPT login, `codex exec` would otherwise
  offer his ChatGPT apps/connectors (remote tools that can write to outside systems),
  web, browser, computer use, plugins and sub-agents. `gpt.sh` therefore runs Codex with `--ignore-user-config
  --ignore-rules -c web_search=disabled -c agents.max_threads=1` and passes `--disable` for every listed feature outside its short keep
  list (`KEEP_FEATURES`), whatever its current value; a Codex upgrade's new features stay off. `code_mode_host`
  must stay on: it is how GPT runs shell commands. Fail-closed: if the feature list cannot be read or lacks `apps`,
  `plugins` or `code_mode_host`, or Codex is not the pinned `CODEX_VERSION`, nothing runs (exit 5). Verified 15 Dec
  on codex 0.177.4 with Sol and Astra: the tool list has the shell/code-mode exec, patch, clock, user-message and
  sub-agent tools and no connector, web, browser or image tool; a shell command works; `list_mcp_resources`
  returns none. Sub-agent tools are still offered; under `--ephemeral` spawning has failed in tests, and an agent
  Codex does start gets the same tools and sandbox. Before raising `CODEX_VERSION`, re-run that inventory brief
  (list tools, `wc -l AGENTS.md`, `list_mcp_resources`) with both models.
- Verified 15 Dec: as `codexgpt`, `/root`, `/proc/*/environ` of the session's processes, the session ingress token
  and `/root/.codex/auth.json` are not readable and no token variable is set. GPT can read the repository copy,
  world-readable system files and **its own ChatGPT login** (`/home/codexgpt/.codex/auth.json`, which Codex needs).
  Do not make secrets world-readable and do not pass paths outside the copy in a brief.
- Because a prompt injection in repository text could make GPT print that login, `gpt.sh` releases the answer and
  the log only after a secret check, and withholds both (exit 3) when either contains a value from that login file (also the identifiers inside its tokens, unless they occur in the commit)
  (also reversed, base64, hex, split by whitespace or quotes, and for values of 16+ characters with 8+ letters and digits split by any separators), a known token shape or a long random-looking string that does not occur in the commit
  (checked with `git grep` on the commit's objects, and a review's base, not on GPT's copy; more than 50 such strings, or a lookup over 60 s, withholds); it also withholds when the login file cannot be read. A log that fails withholds the answer too (GPT may
  have handled a login value; a log with many random-looking strings, e.g. after reading a lockfile, also fails: give such a task a narrower brief). The login is read as `codexgpt` with a timeout (never by root) before and after the run, and
  values from both are checked. Files are created root-only (umask 077) until the check passes. A withheld run
  names only the rule (`login value`, `token shape`, `opaque string`). Exit codes: 0 released, 2 usage, unknown
  commit, missing output directory or a commit that cannot be copied (also one with a submodule, so the copy is always the exact commit, or with a symlink that resolves outside the copy), 3 withheld, 4 Codex failed or its answer could not be read (then only the log is released, if it passes the check; if it does not, the exit is 3) or the released files could not be written (then nothing is released; a no-verdict run keeps 6), 5 lockdown or lock cannot be
  verified (Codex version, feature list, lock file, work root, no lock within 2 h, `codexgpt` not logged in or its login unreadable or without tokens before the run (then GPT is not started), or leftover `codexgpt` processes that
  cannot be ended before or after a review; a run that was 3 or 6 keeps its code, and its files are removed), 6 no verdict (a review answer that does not end in the head's signature line: the answer is withheld, the log released if both pass the check); 2 also for a review with an
  empty or unknown base, a base without common history, or an empty diff, and for a commit that contains Codex project files (`.codex/`, `.agents/`), which Codex would read from its working directory; any other code is an unexpected error (setup before GPT ran). An older `<out>`/`<out>.log` is removed as soon as the argument count is right and `<out>` is a `.md` path, before any other check (otherwise exit 2 and nothing is deleted).
- `"$G" selftest` (root, after setup; calls no model, takes no lock, uses a fake login) runs the behaviour tests of these checks:
  usage refusals (exit 2, each for its own reason; a selftest call that would reach the lock stops there), the
  signature line, and the secret check (plain, reversed, base64 and urlsafe base64 (both also caught by the separator-free comparison), upper and lower hex, split by
  spaces or dots, token claims, token shape, opaque string, unreadable login), each withheld by its own rule. The author
  of a change to `gpt.sh` runs the selftest of their own changed copy (code they wrote, from their own branch, in
  their own session) and records the result in the PR; nobody runs another author's branch copy of `gpt.sh` in any
  mode, since it runs as root: a reviewer reads it instead. Every other run uses main's copy.
- No deterministic check catches every transformation. So: post or quote only output that `gpt.sh` released with
  exit 0, read it before posting, and do not post anything that looks encoded or out of place; report a withheld
  or suspicious run (exit code, no text). If a leak of the login is suspected, run `"$G" logout` (it waits at most 60 s for a running task and then ends 5: end that task or log out again; the ChatGPT-side step below works regardless), ask Sinan to end
  the session on the ChatGPT side as well (log out of all devices; a local logout may not revoke a token that
  already left), and to sign in again with a new device code.
- One output file per task (`<out>` and `<out>.log`), so parallel runs (`&` + `wait`) never overwrite each other.
  All runs share the `codexgpt` user, so a `review` takes an exclusive lock (`/run/gpt-subagent.lock`, a
  root-only file, 600): no other GPT run can read its copy or answer while it runs, and it first ends leftover `codexgpt`
  processes (an orphaned `login` too; a running `gpt.sh login` holds the lock, so a review waits for it) and empties the work root `/var/tmp/gpt-subagent` (root-owned 755, so only
  `gpt.sh` creates entries there; anything else at that path stops the run with exit 5), and ends leftover
  processes again when it finishes; `login`/`logout` also take it exclusively (the
  login file must not change while a run's secret check depends on it); `run` tasks share the lock and still run in parallel. A lock wait and a Codex run
  each stop after 2 hours (Codex is killed a minute after the stop signal if it does not exit). Open file descriptors are closed before switching to
  `codexgpt`.
- GPT can read any world-readable path, such as the session checkout (with uncommitted changes and `.git`) and other
  users' public files; it cannot read root-only files. The brief points only at the copy, and a review reads only
  the copy and `../PR.diff`. Do not leave secrets in world-readable files, and never put a secret on a command line
  while GPT may run (other processes' command lines are readable).
- In `codex exec` there is no chat user: what GPT sends with its message-to-user tool is printed to the run log
  (checked 15 Dec with a marker text), so the secret check covers it with the log.
- GPT may read its own ChatGPT login into the model's context; that only sends OpenAI its own token. The risk is
  publication, which the secret check and the read-before-posting rule below cover.
- Root never follows a path that the commit or `codexgpt` controls: the copy and GPT's output directory are
  subdirectories of a fresh root-owned `/var/tmp/gpt-subagent/work.*`, the run log and `PR.diff` stay beside them (the copy
  is exactly the commit, even if it contains its own `PR.diff`), each directory is checked not to be a link before
  it is created, and the answer is read back as `codexgpt` (only when Codex exits 0), so a
  planted symlink cannot copy a root-only file into the output. The work directory is removed when `gpt.sh` exits.
- `-c model_reasoning_effort=…` is marked deprecated in codex 0.177.4 but has no dedicated flag yet; re-check it
  when the pinned version changes.
- Changes GPT proposes come back as text or a patch in the output; Claude applies and checks them on its own branch.
- The proxy may log refused telemetry hosts (`ab.chatgpt.com`, `*.oaiusercontent.com`); tasks still complete — do not
  add those hosts.

## GPT as one of two independent reviews (K3, governance/decision PRs)

The other review is a Claude reviewer as before. The GPT review must not carry the author's context (SAT-D13):

1. Prefer that a session other than the PR author (coordinator/review session) runs it. `gpt.sh review` builds the
   standard brief itself, so neither the author nor the poster can add a view to it. The brief gives a severity
   scale (a P2 behaves wrongly or unsafely in realistic use, or contradicts the code
   or another rule; wording, tests for correct behaviour and hardening with no realistic failure are P3) for the review-signatures rule (changes on P0/P1 or a blocking P2);
   give the Claude reviewer the same scale.
2. Fetch the PR's base branch and head first (`git fetch -q origin +refs/heads/<pr-base>:refs/remotes/origin/<pr-base> +refs/pull/<pr>/head`), then run it on the exact head:
   `"$G" review gpt-6.3-astra medium refs/remotes/origin/<pr-base> <head-sha> "$SCRATCH/review_<pr>_<sha7>.md" <pr> <K3|DOCS>`
   (`<pr-base>` is the PR's base branch: `main`, or `claude/tren-<n>` under GOV-D8; `../PR.diff`, one level above the
   copy, then holds `git diff refs/remotes/origin/<pr-base>...<head-sha>`; full ref names here and in the setup, because a tag named
   like the branch would win over a short name). The answer is released only if its last line is
   `<K3-REVIEW-B|DOCS-REVIEW-2> <APPROVE|REQUEST-CHANGES> <head-sha>`; otherwise the run ends 6 (no verdict). Codex
   does not load the commit's `AGENTS.md` as instructions (`project_doc_max_bytes=0`); GPT reads it as a file.
3. Post the output unchanged in a COMMENT review on that head (`review-signatures` §3). First line: GPT's final
   signature line exactly as it wrote it (`DOCS-REVIEW-2 APPROVE <sha>` or `K3-REVIEW-B …`, the exact format);
   second line: `Reviewer: <model> via Codex, effort <effort>, gpt.sh review <base> <sha>`; then the brief and the
   output. Nobody signs GPT's output as their own review. AI-D75 applies to every review, GPT's included: a finding
   that describes an AI security gap (the brief has GPT start it with `AI-D75`, and the poster also checks the rest)
   is replaced by `AI-D75: bir bulgu depo dışında Sinan'a verildi`; the author fixes it from the local output and
   gives the detail to Sinan outside the repository. Nothing else in the output is changed.
4. Every GPT review run on the same head is recorded: an exit-0 run is posted as a review (REQUEST-CHANGES too); a
   withheld run (exit 3) is posted as a review that gives only the exit code; runs ending 2, 4, 5 or 6 are named in
   the PR body with the exit code only, no text (an exit-6 log is not posted or quoted, as above; the author may
   check its findings against the source like any other hint). Do not re-run to get a different verdict: a run ending 3 or 6 may be re-run once (one re-run per head for both codes together); a run ending 2, 4
   or 5 failed before or around GPT and is re-run after fixing its cause. An exit-0 run that the poster does not
   post because it looks encoded or out of place counts as withheld. A new head gets a new run.
5. Before acting on a finding, the author checks it against the source, as with any review.

The standard brief is the `brief=` text in `gpt.sh` (review mode); quote it from the run log in the posted review.

In K1/K2 PRs (one review) GPT is a second opinion only; whether it may replace that review is `NEEDS-SINAN`.

## Brief and verification (all tasks)

Brief like a peer: goal, exact output format, files or paths in scope, what is out of scope. Never put secrets,
`.env` content, customer data or the AI security details kept outside the repository (AI-D75) in a brief. Verify
before use: compare lists against `find`/`grep`, run the relevant tests, read every changed line, check each finding
against the source. Record in the PR which parts came from GPT (model name) and how Claude verified them.
