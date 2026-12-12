> **Ham kanıt (ajan çıktısı, 9 Aralık 2026).** Bütünleşik denetim oturumunun salt-okur araştırma ajanı tarafından üretildi; düzenlenmedi. Etiketler: [V]/[V-opened] doğrulandı, [V-search] yalnız arama özeti, [I] çıkarım. Bağlayıcı karar değildir; özet ve düzeltmeler üst klasördeki numaralı dokümanlardadır.

# Claude tooling desk research (2026-12-09)

Legend: **[V-opened URL]** = read on that official page/repo file today; **[V-search]** = seen only in a search/listing; **[I]** = my inference, not stated verbatim.
Docs were fetched as raw markdown (`<page>.md`) from code.claude.com / platform.claude.com; GitHub repos were shallow-cloned read-only into the scratchpad (nothing installed, no settings changed).
Local Claude Code in this container: `2.1.340` (`claude --version`).

## Pages / sources opened

code.claude.com/docs/en/ (raw `.md`):
- memory, skills, context-window, headless, commands, code-review, code-review-local, ultrareview
- plugins/install (same content as discover-plugins), plugins/loading, plugins/anthropic-marketplaces, plugins/security, plugins/components, plugins/code-intelligence
- cloud-environments, settings, claude-code-on-the-web

platform.claude.com/docs/en/ (raw `.md`):
- manage-claude/api-and-data-retention (I requested build-with-claude/zero-data-retention and got this page; its front matter gives the canonical URL)
- manage-claude/data-residency (requested at build-with-claude/data-residency)
- cli-sdks-libraries/sdks/csharp (requested at api/sdks/csharp)
- api/versioning, api/overview, cli-sdks-libraries/overview

GitHub, each a shallow clone of `HEAD`:
- anthropics/claude-plugins-official @ `4f1a475e47fb7cc0cf237586d973cc3d14b2a9c2` (2026-12-09)
- anthropics/skills @ `c82f95bc9d46711013adb11f692bcd915f559ce0` (2026-12-04; unshallowed afterwards to get the last commit for each skill)
- anthropics/anthropic-sdk-csharp @ `94d9f08598dd202552aed0e6e4044d39871c0cb9` (2026-12-07)

NuGet: api.nuget.org flatcontainer `anthropic/index.json`, `anthropic/13.18.0/anthropic.nuspec`, registration `13.18.0.json`, `microsoft.extensions.ai.abstractions/10.5.1` nuspec.

`gh api` against the anthropics repos returned 403 in this session (GitHub API access is not enabled). Public `git clone` worked.

---

## A. Memory files: AGENTS.md, CLAUDE.md, .claude/rules

**Claude Code reads AGENTS.md natively by default, but only when the project has no CLAUDE.md** [V-opened code.claude.com/docs/en/memory#agents-md]:
> "Claude Code can read `AGENTS.md` as your project instructions, so a repository already set up for other coding agents works without adding a `CLAUDE.md`, an import, or a setting."
> "By default, Claude reads `AGENTS.md` only when you have no `CLAUDE.md` in your working directory or above it."

Default behaviour for each combination of files (quoted table):
| Your repository has | Claude reads |
|---|---|
| An `AGENTS.md`, and no `CLAUDE.md` or `CLAUDE.local.md` in your working directory or above it | Your `AGENTS.md` |
| An `AGENTS.md` and a `CLAUDE.md` or `CLAUDE.local.md` in your working directory or above it | Your `CLAUDE.md` files only |
| A `CLAUDE.md` that already imports `AGENTS.md` | Your `CLAUDE.md`, with `AGENTS.md` included through the import |

- Files that count for that check: "a `CLAUDE.md`, `.claude/CLAUDE.md`, or `CLAUDE.local.md` in your working directory or a directory above it". Files that **don't count**, and keep loading alongside AGENTS.md: "`~/.claude/CLAUDE.md`, your organization's managed `CLAUDE.md`, and `.claude/rules/` files" [V-opened memory].
- Requires v2.1.277 or later. Before v2.1.281, some sessions (Bedrock, telemetry disabled) read CLAUDE.md only [V-opened memory].
- What gets loaded: every `AGENTS.md` and `.claude/AGENTS.md` in the cwd and the directories above it, at session start. A subdirectory's AGENTS.md loads lazily when Claude reads a file there. `@path` imports inside AGENTS.md are expanded. Not read: `AGENTS.local.md`, `AGENTS.override.md`, `.agents/` [V-opened memory].
- **If someone adds a CLAUDE.md to a repo that has AGENTS.md: under the default setting Claude stops reading AGENTS.md and reads CLAUDE.md only.** A personal `CLAUDE.local.md` has the same effect:
  > "Because `CLAUDE.local.md` counts, adding one … stops Claude from reading `AGENTS.md` for you." [V-opened memory]
- Setting: `/config` → **Project instructions**. Values: `claude-md-or-agents-md` (the default), `claude-md-and-agents-md`, `claude-md`, `managed-only`. In a file it goes in `pluginConfigs["cc-plugin-agents-md@builtin"].options.instructionFiles`, but only in `~/.claude/settings.json`, a `--settings` file, or managed settings. Project and local settings files are **ignored** for this key [V-opened memory].
- **Recommended way to share instructions:** put an `@AGENTS.md` import in a CLAUDE.md, with Claude-specific notes below it. A symlink (`ln -s AGENTS.md CLAUDE.md`) also works, but the doc says to use the import on Windows: committed symlinks need Admin or Developer Mode, or `core.symlinks` [V-opened memory, "Share one file with other coding tools"]. "Keeping the import never makes Claude read `AGENTS.md` twice, whichever Project instructions value you use." [V-opened memory]
- An AGENTS.md read through the setting does not fire `InstructionsLoaded` hooks. It does when it is imported from CLAUDE.md [V-opened memory].
- Compaction: "Project-root CLAUDE.md survives compaction: after `/compact`, Claude re-reads it from disk". The context-window table also re-injects "Project-root CLAUDE.md and unscoped rules" [V-opened memory; context-window]. Neither page explicitly says whether a root AGENTS.md that was read directly is re-injected [I: probably treated the same, not verified].
- **This repo, checked empirically:** GoymenERP has AGENTS.md and no CLAUDE.md. This 2.1.340 session received AGENTS.md as project instructions, and `~/.claude/plugins/store/cc-plugin-agents-md@disk.txt` exists [V-local]. Adding a CLAUDE.md without `@AGENTS.md` would silently drop AGENTS.md [I, based on the doc rule above].
- Size guidance: aim for under 200 lines per CLAUDE.md. Files over 4 MiB are skipped. On-demand files (subdirectory CLAUDE.md, path-scoped rules) are truncated at 40,000 chars with a 200K context window, or 150–200K chars with 1M [V-opened memory].

**`.claude/rules/*.md` with `paths`** [V-opened memory "Path-specific rules", "Rule frontmatter reference"]:
- `.md` files are discovered recursively. Rules **without** `paths` load at launch "with the same priority as `.claude/CLAUDE.md`".
- With `paths`: "A path-scoped rule loads when Claude uses the Read, Write, or Edit tool on a matching file." A Bash `cat`/`head` on a single file also counts. Patterns are relative to the directory that contains the `.claude` folder. Globs: `**/*.ts`, `src/**/*`, `/*.md` (root only), brace expansion `{ts,tsx}`, with a budget of 1,000 expanded patterns.
- "`paths` is the only field Claude Code reads from a rule; any other field is ignored without an error." Invalid YAML means the frontmatter is ignored and the rule loads unscoped, i.e. always.
- After compaction, path-scoped rules are summarized away and reload only when a matching file is touched again: "If a rule must persist across compaction, drop the `paths:` frontmatter or move it to the project-root CLAUDE.md." [V-opened context-window]
- `.claude/rules/` is available in cloud sessions ("Part of the clone") [V-opened cloud-environments].

## B. Skills (SKILL.md)

**Frontmatter fields** [V-opened code.claude.com/docs/en/skills#frontmatter-reference]. All are optional; `description` is recommended.
`name`, `description`, `when_to_use`, `argument-hint`, `arguments`, `disable-model-invocation`, `user-invocable`, `allowed-tools`, `disallowed-tools`, `model`, `effort`, `context` (`fork`), `agent`, `background`, `hooks`, `paths`, `shell` (`bash`|`powershell`), `metadata`, `license`, `compatibility`.
- `license` and `compatibility` come from the Agent Skills spec: "Claude Code accepts the field but doesn't act on it."
- `description` + `when_to_use` are truncated at 1,536 chars in the skill listing (configurable with `skillListingMaxDescChars`). The listing budget is 1% of the context window (`skillListingBudgetFraction`). When it overflows, descriptions of the least-used skills are dropped first.
- `disable-model-invocation: true` means the description is not in context and only the user can invoke the skill. `user-invocable: false` hides it from the `/` menu and leaves it to Claude.
- `paths`: same glob format as rules, but relative to the **primary working directory**. Some cases use the current directory instead: subagents, outside git, `cd` into an added dir or worktree.
- Malformed YAML means the body loads with empty metadata: `/name` still works, but Claude can't match on the description.

**Discovery**
- Project `.claude/skills/<name>/SKILL.md` loads in sessions in that repo. Nested `<subdir>/.claude/skills` load when Claude first reads or edits a file in that subdir [V-opened skills].
- Live reload: "Claude Code watches skill directories for file changes, except in bare mode … picks up the change within the current session. If a new skill doesn't appear, run `/reload-skills`." [V-opened skills]
- Cloud: "Your repo's `.claude/skills/`, `.claude/agents/`, `.claude/commands/` — Yes — Part of the clone" [V-opened cloud-environments]. Cloud sessions do **not** read `~/.claude/skills/`; they load the skills enabled on the claude.ai account, synced at session start [V-opened skills "Use skills in Cowork and cloud sessions"].
- In `-p` runs, skills are discovered as in interactive mode. `--bare` skips skill discovery [V-opened headless].

**Compaction** [V-opened skills "Skill content lifecycle"; context-window]:
> "Claude Code re-attaches the most recent invocation of each skill after the summary, keeping the first 5,000 tokens of each. Re-attached skills share a combined budget of 25,000 tokens … older skills can be dropped entirely".

The rendered SKILL.md enters the conversation once and is not re-read on later turns. Advice from the page: put the critical rules at the top, and re-invoke the skill after compaction. Hard rules belong in hooks. Skill descriptions are rebuilt after compaction (v2.1.304+).

**Size:** "Keep `SKILL.md` under 500 lines. Move detailed reference material to separate files." [V-opened skills]. skill-creator also says to add a table of contents to reference files over 300 lines [V-opened repo skill-creator/SKILL.md].

**Testing triggering**
- Docs: run a baseline in a fresh session with and without the skill. Use `skillOverrides: "off"` for personal or project skills, and `claude plugin eval` with a `tool_used: Skill` grader for plugin skills. `claude plugin validate .claude/skills` (v2.1.233+) finds frontmatter that won't parse [V-opened skills "Evaluate and iterate", "Troubleshooting"].
- skill-creator `scripts/run_eval.py` [V-opened repo file]: it temporarily writes a command file into `<project>/.claude/commands/` with the candidate description, then runs `claude -p "<query>" --output-format stream-json --verbose --include-partial-messages`, strips `CLAUDECODE` from env, and counts a trigger when a `tool_use` named `Skill` has `input.skill` containing the name (it also watches `Read`). The command file is deleted in `finally`. Defaults: 3 runs per query, threshold 0.5, 10 workers, 30 s timeout. `run_loop.py` does a 60/40 train/held-out split and up to 5 improvement iterations, and picks the best description by test score. Each run spends model tokens, and the script writes temporarily into the repo's `.claude/commands/` [I: relevant if run in CI or on a shared tree].
- In stream-json, a forked skill's messages carry `parent_tool_use_id` = the Skill `tool_use` id, or `forked-command-…` when started via `/name` [V-opened headless].

## C. Plugins (marketplace `claude-plugins-official`)

The marketplace repo is Apache-2.0 at the root. The marketplace name is `claude-plugins-official`. Claude Code adds it automatically on the first **interactive terminal** session, unless `CLAUDE_CODE_DISABLE_OFFICIAL_MARKETPLACE_AUTOINSTALL` or managed policy blocks it. Auto-update is on by default for it [V-opened plugins/anthropic-marketplaces; plugins/install].
Empirical: this cloud container has no `~/.claude/plugins/known_marketplaces.json`, so the official marketplace is not registered here [V-local].

| Plugin | Exists | License | Contents | Prereqs |
|---|---|---|---|---|
| csharp-lsp 1.0.0 | yes | Apache-2.0 | only `plugin.json` with `lspServers.csharp-ls {command:"csharp-ls", .cs→csharp}`; no commands, agents or hooks | `csharp-ls` on PATH (`dotnet tool install --global csharp-ls`; README says .NET SDK ≥ 6). Not OmniSharp. |
| typescript-lsp 1.0.0 | yes | Apache-2.0 | `lspServers.typescript {command:"typescript-language-server", args:["--stdio"]}` for .ts/.tsx/.js/.jsx/.mts/.cts/.mjs/.cjs | `npm install -g typescript-language-server typescript` |
| code-review 1.0.1 | yes | Apache-2.0 | `commands/code-review.md` (invoked as `/code-review:code-review` [I, from namespacing rule]); orchestrates Haiku, Sonnet and Opus subagents, posts only issues with ≥80 confidence; `--comment` posts via `gh pr comment` / an inline-comment MCP tool; checks **CLAUDE.md** compliance (not AGENTS.md) | `gh` CLI with auth |
| security-guidance 2.0.23 | yes | Apache-2.0 | **hooks only**: SessionStart (`ensure_agent_sdk.py`, 180 s), UserPromptSubmit, PostToolUse on Edit/Write/MultiEdit/NotebookEdit (regex pattern warnings), PostToolUse on Bash/PowerShell `git*commit*` / `git*push*` / `gt *` (async agentic commit review), Stop (async LLM diff review) | Claude Code ≥ 2.1.144, Python 3.8+; **the first session pip-installs the Agent SDK into `~/.claude/security/`**; needs credentials for the LLM layers |
| skill-creator | yes | Apache-2.0 (plugin + skill LICENSE.txt) | one skill (`skills/skill-creator`) with agents/ (grader, comparator, analyzer), scripts (run_eval, run_loop, improve_description, aggregate_benchmark, package_skill, quick_validate), eval-viewer HTML | Python, `claude` CLI on PATH |
| pr-review-toolkit 1.0.1 | yes | Apache-2.0 | `commands/review-pr.md` (aspects: comments, tests, errors, types, code, simplify, all) + 6 agents: code-reviewer (opus), code-simplifier, comment-analyzer, pr-test-analyzer, silent-failure-hunter, type-design-analyzer | none beyond git |
| frontend-design 1.1.1 | yes | Apache-2.0 | one skill `frontend-design` (identical to anthropics/skills copy) | none |

All rows: [V-opened repo plugin.json/README/LICENSE/hooks.json @4f1a475].

**security-guidance behavior** [V-opened plugins/security-guidance/README.md]:
- The hooks run automatically once the plugin is enabled. Command hooks "run with your full user permissions" [V-opened plugins/security].
- It sends diffs and related file contents to a model endpoint (`api.anthropic.com` by default, or your gateway/3P provider), by default "the newest Opus". Commit and push reviews are capped at 20/hour per session.
- Kill switches: `SECURITY_GUIDANCE_DISABLE=1`, `ENABLE_CODE_SECURITY_REVIEW=0`, `ENABLE_STOP_REVIEW=0` (recommended for multi-agent/shared worktrees), `ENABLE_COMMIT_REVIEW=0`, `ENABLE_PATTERN_RULES=0`.
- Org rules go in `.claude/claude-security-guidance.md` (8 KB prompt budget).
- It logs to `~/.claude/security/log.txt` and costs tokens.

**Install commands and scopes** [V-opened plugins/install "Choose an install scope"]:
- In a session, `/plugin install <name>@claude-plugins-official` opens the panel and asks for a scope. In a shell, `claude plugin install <name>@claude-plugins-official [--scope user|project|local]`; the default is user.
- **User scope** → `enabledPlugins` in `~/.claude/settings.json`.
- **Project scope** → "The entry goes in `.claude/settings.json`, which you commit. Committing that entry turns the plugin on for your collaborators but doesn't download it to their machines. Each collaborator also runs `claude plugin install <name>@<marketplace> --scope project` once per clone."
- **Local scope** → `.claude/settings.local.json`. Precedence: local > project > user.
- Fetched files live under `~/.claude/plugins/` (`known_marketplaces.json`, `installed_plugins.json`, `cache/`) [V-opened plugins/loading].
- `extraKnownMarketplaces`: "When you run `claude plugin marketplace add`, Claude Code writes the marketplace to `extraKnownMarketplaces` in your **user** settings". A marketplace added while installing by source "is declared in your user settings even when you pass `--scope project`" [V-opened plugins/loading; plugins/install]. For the auto-registered official marketplace, I found no statement that project-scope install writes `extraKnownMarketplaces` to `.claude/settings.json`. Expected effect: only `enabledPlugins["<name>@claude-plugins-official"]: true` [I]. The current repo `.claude/settings.json` has only `permissions` [V-local].
- Repo plugins load only after the workspace trust check; `-p` is not enough [V-opened plugins/loading].

**Cloud (claude.ai/code)**:
- "Plugins you install on your computer at user or local scope aren't available in cloud sessions." To use a plugin in a cloud session, add it at claude.ai/customize/plugins and start a new session [V-opened plugins/install, Cloud session tab].
- Cloud sessions don't add marketplaces from a repo's `extraKnownMarketplaces` [V-opened cloud-environments; plugins/loading].
- Whether a project-scope `enabledPlugins` entry for the official marketplace loads in an Anthropic-hosted cloud session is **not explicitly documented**. The docs only say such entries don't load until installed, and that the official marketplace is added on the first interactive terminal session [I: do not rely on it; use claude.ai account plugins].
- **LSP plugins: "In cloud sessions, Claude Code doesn't start plugin language servers, so Claude gets no diagnostics or code navigation there."** [V-opened plugins/code-intelligence]
- Missing LSP binary → `Executable not found in $PATH` in `/plugin` Errors [V-opened plugins/components, code-intelligence].

**anthropics/skills** @ `c82f95b` [V-opened repo]:
- README: docx/pdf/pptx/xlsx "are also open source (Apache 2.0)". Commit `2c5958e` (2026-11-06) is "Move Office skills to the Apache 2.0 license (#2146)". Before that they were source-available/proprietary [I, from memory of the earlier README].
- THIRD_PARTY_NOTICES lists FFmpeg (GPLv3), imageio (BSD-2), Pillow (HPND) and OFL fonts, which ship with some skills [V-opened].

| Skill | License (SKILL.md `license:` → LICENSE.txt) | Last commit touching it | SKILL.md lines |
|---|---|---|---|
| frontend-design | Apache-2.0 | 41bbe19 2026-09-03 | 71 |
| xlsx | Apache-2.0 | e4bb5d9 2026-11-16 | 104 |
| docx | Apache-2.0 | e4bb5d9 2026-11-16 | 92 |
| pdf | Apache-2.0 | 1780c5e 2026-11-14 | 314 |
| pptx | Apache-2.0 | e4bb5d9 2026-11-16 | 271 |
| webapp-testing | Apache-2.0 | b9e19e6 2026-04-20 | 95 (Playwright-based) |

## D. Built-in commands (current docs) [V-opened commands, code-review-local, ultrareview]

- **/code-review** `[low|medium|high|xhigh|max|ultra] [--fix] [--comment] [--max-findings n|all|default] [pr#|branch|path]`: a bundled skill. It reviews the current diff, or the target you pass, for correctness bugs; depending on model and effort it also covers cleanups. `--fix` applies the findings. `--comment` posts them to a GitHub PR or GitLab MR. With no level given, it reuses the last level you typed. `ultra` runs ultrareview in the cloud. It works in `-p`, where it waits for findings, except `ultra`.
- **/review**: an alias of `/code-review`, with the same flags. `/ship:review` is also an alias.
- **/ultrareview** `[PR or branch]`: an alias of the preferred `/code-review ultra`. It runs a multi-agent review in an Anthropic cloud sandbox and uploads a repo bundle; PR mode clones from github.com. It needs a claude.ai login, and is **not available on Bedrock, Vertex or Foundry, or to orgs with ZDR or HIPAA**. 3 free runs on Pro/Max/Ultra, then usage credits. `claude ultrareview` is the subcommand for CI.
- **/security-review**: analyzes the diff between the branch and origin's default branch for vulnerabilities (injection, auth, data exposure). It needs an `origin` remote.
- **/simplify** `[target]`: a bundled skill. Four parallel agents look at reuse, simplification, efficiency and abstraction level, and the fixes are applied. It does not look for bugs. Before v2.1.147, `/simplify` was the name of the bug-finding review command.
- Separate product: "Code Review" (code-review page), a GitHub app for Team/Enterprise that posts inline PR comments automatically.

## E. Official C# SDK (NuGet `Anthropic`)

- **Version:** 13.18.0, published 2026-12-07T18:40Z, listed, no prerelease suffix. 173 versions on NuGet [V-opened api.nuget.org]. The SDK overview table also lists C# `13.18.0` [V-opened cli-sdks-libraries/overview]. The nuspec commit is `94d9f08`.
- **GA or beta:** an official SDK ("As of version 10+, the `Anthropic` package is now the official Anthropic SDK for C#"); versions ≤3.x were tryAGI's community SDK [V-opened sdks/csharp]. There is no beta label on the package or page [I: GA]. Some sub-features are beta: `BetaToolRunner`, Managed Agents, and the `Anthropic.GoogleCloud` client is "in beta".
- **License:** Apache-2.0 since 13.0.0; earlier versions were MIT (LICENSE-MIT) [V-opened repo, nuspec].
- **Target frameworks:** `net8.0;net9.0;netstandard2.0` (Directory.Build.props) [V-opened repo]. The docs say ".NET Standard 2.0 or later". There is no net10.0 TFM; .NET 10 apps consume the net9.0 asset [I].
- **Direct dependencies** [V-opened nuspec]:
  - net8.0 and net9.0: Microsoft.Extensions.AI.Abstractions 10.5.1, System.Net.ServerSentEvents 10.0.1, System.Text.Json 10.0.13.
  - netstandard2.0 adds System.Collections.Immutable 8.0.0, System.Diagnostics.DiagnosticSource 8.0.1, System.Threading.Tasks.Extensions 4.6.3.
  - Second level: M.E.AI.Abstractions 10.5.1 → System.Text.Json ≥10.0.6, with no deps on net10.0 [V-opened nuspec].
  - On .NET 10, STJ and SSE are mostly in-box [I].
- **Custom HttpClient / handlers:** yes, in source but not on the doc page.
  - `AnthropicClient`/`ClientOptions` have `HttpClient HttpClient { get; init; }` and `IReadOnlyList<DelegatingHandler> Handlers { get; init; }`, where handlers wrap the HttpClient [V-opened src/Anthropic/AnthropicClient.cs, Core/ClientOptions.cs].
  - Warning in source: an HttpClient's own 100 s default timeout "may conflict with the SDK's own timeout handler". The SDK's internal client uses `Timeout = InfiniteTimeSpan`, so a custom one should too [I].
  - This allows an outbound proxy (via `HttpClientHandler.Proxy`) and test fakes (a stub `HttpMessageHandler`) [I].
  - `BaseUrl`/`ANTHROPIC_BASE_URL` and `ExtraHeaders` exist, and the `ANTHROPIC_CUSTOM_HEADERS` env var is honoured.
- **Streaming:** `client.Messages.CreateStreaming(params)` returns `IAsyncEnumerable<RawMessageStreamEvent>` (methods with a `Streaming` suffix), plus `SseAggregatorExtensions` [V-opened doc + source].
- **Tool use:** tools on `MessageCreateParams`; beta `BetaToolRunner` via `client.Beta.Messages.ToolRunner(...)` with raw JSON-schema tools [V-opened source; I for exact call shape].
- **Structured outputs:** `OutputConfig` + `JsonOutputFormat` models exist [V-opened source file names]. The API itself uses `output_config.format` [V-opened API docs via skill].
- **Retries and timeouts:**
  - Default `MaxRetries` = 2 (3 attempts). Retries connection errors and timeouts, 408, 409, 429 and 5xx, honours `x-should-retry` and `retry-after`.
  - Default `Timeout` = 10 min (TimeSpan).
  - Per-request: `client.WithOptions(o => o with { MaxRetries = 3 })` [V-opened doc + ClientOptions.cs].
- **IChatClient:** `client.AsIChatClient("claude-opus-5-5")` implements Microsoft.Extensions.AI `IChatClient`, also for `IBetaService` [V-opened doc].
- **Other:** OpenTelemetry tracing options, raw responses, response validation (off by default).
- **API version:** the SDK sends `anthropic-version: 2026-10-21` (13.0.0+). On 2026-10-21, `temperature`/`top_p`/`top_k` are removed (400) [V-opened Core/ParamsBase.cs; api/versioning].

**Raw Messages API for comparison** [V-opened api/overview]:
- `POST https://api.anthropic.com/v1/messages`.
- Headers: `Authorization: Bearer <token>` (access token or Developer API key) — "Yes, unless `x-api-key` is set". `x-api-key` is documented as a "Legacy fallback for `Authorization`". Also `anthropic-version` (e.g. `2026-10-21`, required), `content-type: application/json`, and `anthropic-workspace-id` for org-scoped keys.
- Request size limit 128 MB (Messages), 413 `request_too_large`.

## F. Zero Data Retention and data residency

Source: platform.claude.com/docs/en/manage-claude/api-and-data-retention [V-opened].
- There are now two ZDR flavours: "Legacy ZDR" (per-org, enabled through sales) and "Enterprise Frontier Safeguards ZDR (EFS ZDR)".
- "Under a Legacy ZDR arrangement, Anthropic does not store customer prompts or responses at rest after the API response is returned."
- ZDR orgs can't call the API from a browser (CORS rejected).
- For "No" features, "don't rely on the API to block the feature"; the data falls outside the arrangement.
- Flagged content may be retained for up to 2 years regardless of arrangement.

| Feature | ZDR eligible (Legacy & EFS) |
|---|---|
| Messages API `/v1/messages` | Yes |
| Token counting | Yes |
| Prompt caching | Yes ("KV cache representations and cryptographic hashes are held in memory for the cache TTL") |
| Structured outputs (incl. `strict: true` tools) | Yes (qualified): "Only the JSON schema is cached, for up to 24 hours since last use" |
| Client tools (bash, text editor, memory), fine-grained tool streaming, thinking, effort, citations, PDF inline, search results, context editing, threshold compaction, tool search, fast mode, 1M context, data residency (`inference_geo`) | Yes |
| Web search / web fetch | Yes only without dynamic filtering. `_20260209`+ versions are not eligible by default |
| Files API | **No** (retained until deleted or expired) |
| Batch API | **No** (29-day retention) |
| Agent Skills (`/v1/skills`, `skills` in messages) | **No** |
| Code execution tool | **No** (container data up to 30 days) |
| Programmatic tool calling | **No** |
| MCP connector (`mcp_servers`) | **No** |
| Message threads | **No** |
| Managed Agents | **No** (except self-hosted under Legacy ZDR) |
| User profiles, MCP tunnels | No |

- Custom (client-defined) tool use is not listed as a separate row. It is part of the Messages API request [I: covered by "Messages API: Yes"].
- **Covered Models** (Fable 5/5.1/5.2, Mythos 5/5.1/5.2) "require 30-day data retention … Legacy ZDR is therefore not available for any of them unless expressly authorized". A ZDR org gets `400 invalid_request_error`. A Legacy-ZDR org can enable 30-day retention for a single non-default workspace [V-opened].
- Claude Code: Legacy ZDR applies to Claude Code used with Commercial-org API keys (metrics excluded). Claude Code on Enterprise has a separate ZDR offering. Consumer plans and the Console are not covered [V-opened].

**Data residency** [V-opened platform.claude.com/docs/en/manage-claude/data-residency]:
- `inference_geo` is a per-request top-level param, or a workspace default (`default_inference_geo`), with an allowlist (`allowed_inference_geos`).
- Values: **only `"global"` (default) and `"us"`**. "Workspace geo … Currently, `"us"` is the only available workspace geo" (it controls storage location).
- Supported on Claude 4.6+ models; earlier models return 400. `usage.inference_geo` reports where inference ran.
- US-only costs 1.1x on all token categories. Supported in the Batch API. ZDR-eligible (excluding Covered Models).
- **No EU/TR region is offered** [V-opened; relevance to KVKK is my inference].

## Things worth recording (for the main session)

- Repo fact [V-local]: GoymenERP has AGENTS.md, no CLAUDE.md, `.claude/settings.json` holds only `permissions`, and 10 project skills sit in `.claude/skills/` (correction, 9 Dec 2026: there are **11**; see `09` and #1276 review). Adding a CLAUDE.md without `@AGENTS.md` would silently stop AGENTS.md loading. The project-instructions setting can't be changed from project settings.
- security-guidance auto-runs hooks, pip-installs the Agent SDK at session start, and sends diffs to an LLM. Treat enabling it as a deliberate policy decision for an ERP repo [I].
- LSP plugins (csharp-lsp, typescript-lsp) do nothing in claude.ai/code cloud sessions [V-opened].
