# Anthropic Claude Code tooling for a design-system effort: research report

Date: 2026-12-09. Target repo profile: React 19 + TypeScript 6 + Vite 8 + Vitest 4 frontend
(`src/frontend/goymen-erp-web`), .NET backend, Claude Code cloud container (Linux, Node v22.23.5,
Python 3.13.18, Chromium at `/opt/pw-browsers`, Node `playwright@1.63.0` global; **Python
`playwright` module NOT installed**, verified with `python3 -I -c "import playwright"` ->
`ModuleNotFoundError`).

Nothing was installed into any project. Repos were cloned read-only into
(session scratchpad; not in the repository); docs pages were saved as markdown into
(session scratchpad; not in the repository). No script from a cloned repo was executed.

---

## 0. Source access log

| Source | Method | Result / snapshot |
|---|---|---|
| https://github.com/anthropics/skills | `git clone --depth 1` | OK, HEAD `c82f95bc9d46` (2026-12-04) |
| https://github.com/anthropics/claude-code | `git clone --depth 1` | OK, HEAD `72f95d427cd6` (2026-12-09) |
| https://github.com/anthropics/claude-plugins-official | `git clone --depth 1` | OK, HEAD `4f1a475e47fb` (2026-12-09) |
| https://github.com/agentskills/agentskills (agentskills.io source) | `git clone --depth 1` | OK, HEAD `83021e2be457` (2026-11-04); spec at `docs/specification.mdx` |
| https://github.com/microsoft/playwright-mcp | `git clone --depth 1` | OK, HEAD `24f972d84083` (2026-12-07), package version 0.0.86 |
| code.claude.com docs: `skills`, `memory`, `sub-agents`, `plugins/overview`, `plugins/create-marketplace`, `plugins/manifest-reference`, `plugins/install`, `hooks`, `output-styles`, `settings`, `cloud-environments`, `features-overview`, `best-practices`, `commands`, `chrome`, `llms.txt` | `curl https://code.claude.com/docs/en/<page>.md` (all HTTP 200; `plugins.md` redirected to `plugins/overview.md`) | Saved under `.../research/docs/` |
| Container runtime check | local `node -v`, `python3`, `ls /opt/pw-browsers`, `npm ls -g` | See header |
| Project config check (read-only) | `ls`/`cat` in `/home/user/GoymenERP` | No `CLAUDE.md`; `AGENTS.md` present; `.claude/settings.json` + 11 project skills; no `.claude/rules`, no `.claude/agents` |

Not used: WebFetch of agentskills.io (the source repo of the site was cloned instead), `gh api`.

---

## 1. anthropics/skills

### 1.1 Repo facts

* Marketplace manifest: `.claude-plugin/marketplace.json`, marketplace name `anthropic-agent-skills`,
  plugins: `document-skills` (xlsx, docx, pptx, pdf), `example-skills` (algorithmic-art,
  brand-guidelines, canvas-design, doc-coauthoring, frontend-design, internal-comms, mcp-builder,
  skill-creator, slack-gif-creator, theme-factory, web-artifacts-builder, webapp-testing),
  `claude-api`, `academy-guide`, `discernment-nudge`. All use `"strict": false` + explicit `skills` array.
* Install (README): `/plugin marketplace add anthropics/skills` then
  `/plugin install example-skills@anthropic-agent-skills` (or `document-skills@...`).
* `spec/agent-skills-spec.md` now only points to https://agentskills.io/specification.
* No repo-root LICENSE file. `THIRD_PARTY_NOTICES.md` covers bundled third-party components (BSD-2
  imageio, GPL-3.0 component, HPND, SIL OFL fonts).

### 1.2 License verification (exact)

I hashed every `skills/*/LICENSE.txt`: three byte-variants of the **Apache License 2.0** text exist
(13 files with appendix, 4 identical files for docx/pdf/pptx/xlsx, 1 variant for frontend-design ending
at "END OF TERMS AND CONDITIONS"). No proprietary/source-available text is present in this snapshot.

* **docx / pdf / pptx / xlsx are Apache-2.0 in the current snapshot.** README: "These are also open
  source (Apache 2.0)". (Earlier public versions of these four were "source-available"/proprietary;
  that is no longer what the repo contains. If you vendor them, pin the commit you verified.)
* `doc-coauthoring/` has **no LICENSE.txt and no `license:` frontmatter**, and the repo has no root
  license: treat it as unlicensed (do not copy).
* `skill-creator/` has LICENSE.txt (Apache-2.0) but no `license:` frontmatter line.

### 1.3 Skills table

Legend for cloud compatibility: the cloud container described in the header.
Recommendation is for this repo's design-system effort.

| Skill | Path | License | Purpose | Files / deps | Install | Cloud compat | Recommendation |
|---|---|---|---|---|---|---|---|
| frontend-design | `skills/frontend-design/` | Apache-2.0 | Distinctive, non-templated visual design for new UI or reshaping UI; plan-review-build-critique | `SKILL.md` (71 lines) + LICENSE only; no deps | marketplace `example-skills`, or plugin `frontend-design@claude-plugins-official` (identical SKILL.md, verified by `diff`), or copy dir into `.claude/skills/` | Full (pure instructions; screenshots optional) | **Adopt** (as subordinate to a project design skill; see section 4) |
| webapp-testing | `skills/webapp-testing/` | Apache-2.0 | Drive local web app with **Python** Playwright; screenshots, DOM recon, console logs | `scripts/with_server.py` (starts servers via `subprocess.Popen(shell=True)`, polls port), `examples/element_discovery.py`, `static_html_automation.py`, `console_logging.py`. Needs `pip install playwright` | marketplace `example-skills` or copy | **Partial**: Python Playwright not installed here; installing it needs a Chromium revision matching `/opt/pw-browsers` (chromium-1243) or a browser download. Node Playwright 1.63 is already present | **Adopt-later / adapt**: write a project skill that uses the preinstalled Node Playwright (`npx playwright`, already allowed in `.claude/settings.json`) and reuse the reconnaissance-then-action pattern; do not vendor the Python scripts |
| web-artifacts-builder | `skills/web-artifacts-builder/` | Apache-2.0 | Build claude.ai single-file HTML artifacts (React 18 + Tailwind 3.4.1 + shadcn/ui, bundled with Parcel) | `scripts/init-artifact.sh` (installs pnpm globally, `pnpm create vite`, Tailwind, Radix), `bundle-artifact.sh`, `shadcn-components.tar.gz` (49 entries) | marketplace or copy | Runs (Node 22) but needs network + global pnpm | **Skip**: different stack (Tailwind/shadcn/React 18) and purpose (claude.ai artifacts), would contaminate the repo's CSS-token approach |
| theme-factory | `skills/theme-factory/` | Apache-2.0 | Apply one of 10 preset color/font themes to slides/docs/HTML, or generate a theme | `themes/*.md` (4 hex colors + 2 fonts each), `theme-showcase.pdf` | marketplace or copy | Full | **Skip**: preset palettes would compete with project tokens; aimed at decks/artifacts |
| brand-guidelines | `skills/brand-guidelines/` | Apache-2.0 | Apply **Anthropic's** brand (colors `#141413`, `#faf9f5`, `#d97757` …, Poppins/Lora), via python-pptx | `SKILL.md` only | marketplace or copy | Full | **Skip** as-is; useful only as a *template* for writing a Goymen brand/token skill |
| skill-creator | `skills/skill-creator/` | Apache-2.0 (file), no frontmatter license | Create/iterate skills; eval loop with/without-skill runs, grader/analyzer/comparator agents, description optimization | `agents/{analyzer,comparator,grader}.md`, `scripts/*.py` (run_eval, run_loop, improve_description, package_skill, quick_validate …), `eval-viewer/` | marketplace, plugin `skill-creator@claude-plugins-official`, or already synced in this session as `anthropic-skills:skill-creator` | Mostly (Python; eval loop launches `claude -p` runs) | **Adopt** (use in-session, do not vendor): to author and test the project design skill and its trigger description |
| canvas-design | `skills/canvas-design/` | Apache-2.0 | Static posters/art as .png/.pdf from a written "design philosophy" | `canvas-fonts/` (~80 OFL TTFs) | marketplace or copy | Full (Python imaging) | **Skip**: art output, not product UI |
| algorithmic-art | `skills/algorithmic-art/` | Apache-2.0 | p5.js generative art with seeded randomness | `templates/generator_template.js`, `viewer.html` | marketplace or copy | Full | **Skip** |
| mcp-builder | `skills/mcp-builder/` | Apache-2.0 | Guide for building MCP servers (Python FastMCP / TS SDK) + evaluation harness | `reference/*.md`, `scripts/evaluation.py`, `connections.py`, `requirements.txt` (`anthropic>=0.39.0`, `mcp>=1.1.0`) | marketplace or copy | Full | **Skip** for design work (AGENTS.md also forbids exposing raw SQL to AI tools; any MCP work is a separate decision) |
| docx / pdf / pptx / xlsx | `skills/{docx,pdf,pptx,xlsx}/` | Apache-2.0 (current snapshot) | Office/PDF file manipulation | Python scripts | `document-skills` plugin; already synced in this session as `anthropic-skills:*` | Full | Skip for design system |
| doc-coauthoring | `skills/doc-coauthoring/` | **No license file** | Structured doc co-writing workflow | `SKILL.md` | marketplace | Full | Skip (unlicensed for copying) |
| internal-comms, slack-gif-creator, claude-api, academy-guide, discernment-nudge | `skills/<name>/` | Apache-2.0 | Comms templates, Slack GIFs, Claude API reference, Academy pointers, follow-up questions | various | marketplace | Full | Skip (claude-api is already a bundled Claude Code skill) |

### 1.4 Per-skill summaries (the nine requested)

**frontend-design** – see section 3 (full summary + quotes).

**webapp-testing** – "To test local web applications, write native Python Playwright scripts."
Decision tree: static HTML -> read file for selectors; dynamic app -> if no server, run
`python scripts/with_server.py --help`, then e.g.
`python scripts/with_server.py --server "npm run dev" --port 5173 -- python your_automation.py`
(multiple `--server/--port` pairs supported); if server running -> "Reconnaissance-then-action":
navigate, `wait_for_load_state('networkidle')`, screenshot/DOM, then act. Instructs to treat scripts as
black boxes ("DO NOT read the source until you try running the script first"). Always headless chromium.
Overlap: Playwright MCP (section 5), bundled `/run` and `/verify` skills (section 4.6).

**web-artifacts-builder** – 5 steps: `init-artifact.sh <name>` -> edit -> `bundle-artifact.sh` ->
`bundle.html` -> share. Stack "React 18 + TypeScript + Vite + Parcel (bundling) + Tailwind CSS +
shadcn/ui". One design rule: "avoid using excessive centered layouts, purple gradients, uniform rounded
corners, and Inter font." Overlaps frontend-design's anti-template stance only.

**theme-factory** – show `theme-showcase.pdf`, ask user to pick one of 10 themes, wait for
confirmation, apply theme's hex colors and fonts consistently; or generate a custom theme. Each theme
file is tiny (e.g. `tech-innovation.md`: `#0066ff`, `#00ffff`, `#1e1e1e`, `#ffffff`, DejaVu Sans).

**brand-guidelines** – hard-coded Anthropic palette and Poppins/Lora typography, "Applied via
python-pptx's RGBColor class". Pattern worth copying: a skill that is nothing but the brand's token
values plus application rules.

**skill-creator** – capture intent -> interview -> write SKILL.md -> create test prompts -> spawn
with-skill and baseline runs in the same turn -> grade/aggregate -> `eval-viewer/generate_review.py`
-> iterate -> optional description optimization (`scripts/run_loop.py`, `improve_description.py`).
Writing guidance: description is "the primary triggering mechanism", make it "a little bit 'pushy'"
because Claude tends to undertrigger; keep SKILL.md < 500 lines; three-level progressive disclosure.
Identical copy in `claude-plugins-official/plugins/skill-creator` (verified `diff -q`).

**canvas-design** – two steps: write a 4–6 paragraph "design philosophy" .md, then express it as one
.png/.pdf with "90% visual design, 10% essential text", fonts from `./canvas-fonts`, a final refinement
pass ("How can I make what's already here more of a piece of art?").

**algorithmic-art** – same two-step pattern but output is p5.js (`.html` + `.js`) with seeded
randomness and parameter controls, starting from `templates/viewer.html`.

**mcp-builder** – four phases: research/plan (MCP spec, SDK docs), implement (tool naming with
prefixes, pagination, actionable errors), review/test, create 10 evaluation questions (XML output),
with `scripts/evaluation.py`.

### 1.5 Overlaps

* frontend-design vs web-artifacts-builder vs theme-factory vs brand-guidelines: all touch visual
  style. frontend-design = process + taste rules; web-artifacts-builder = artifact scaffolding with
  one-line style rule; theme-factory = pick a preset palette; brand-guidelines = fixed brand values.
  For a product with its own token system, only frontend-design's *process and critique rules* are
  additive; the other three would inject competing palettes/fonts/stacks.
* canvas-design vs algorithmic-art: same "philosophy then express" scaffold, different medium.
* webapp-testing vs Playwright MCP vs bundled `/verify`/`/run` vs `anthropic-skills:artifact-emulator`
  (synced in this session, artifacts only): all give Claude eyes on a page.
* skill-creator (skills repo) == skill-creator plugin == synced `anthropic-skills:skill-creator`.

---

## 2. Plugins: anthropics/claude-code and anthropics/claude-plugins-official

### 2.1 Where plugins live now

* `anthropics/claude-code/plugins/` now contains **only `README.md`**: "Anthropic's plugins are
  developed in claude-plugins-official. The `claude-code-plugins` marketplace in this repository still
  lists them, and installs them from there." Its `.claude-plugin/marketplace.json` (name
  `claude-code-plugins`) lists 12 plugins, each sourced via `git-subdir` from claude-plugins-official,
  plus `renames` (`ralph-wiggum` -> `ralph-loop`, `claude-opus-4-5-migration` retired).
* `anthropics/claude-code` repo license (`LICENSE.md`): "© Anthropic PBC. All rights reserved. Use is
  subject to Anthropic's Commercial Terms of Service." (proprietary).
* `anthropics/claude-plugins-official`: marketplace name `claude-plugins-official`, 316 entries
  (Anthropic + third-party). README: repo "only hosts Anthropic's own plugins"; third-party submissions
  moved to claude.ai/directory/manage. `/plugins` = 43 Anthropic plugins; `/external_plugins` = 14
  (asana, context7, discord, fakechat, firebase, github, gitlab, imessage, laravel-boost, linear,
  playwright, serena, telegram, terraform). Repo LICENSE: Apache-2.0. Per-plugin `LICENSE`: 42 are
  Apache-2.0; **`claude-security` is proprietary** ("Copyright (c) 2026 Anthropic, PBC. All rights
  reserved.").
* Docs: "Claude Code adds Anthropic's official marketplace for you the first time you start an
  interactive terminal session" (`plugins/install.md`). Install: `/plugin install <name>@claude-plugins-official`.

### 2.2 Plugin table (Anthropic plugins relevant to this repo; components verified from directory listings)

| Plugin | Components | What it provides | License | Fit for this repo |
|---|---|---|---|---|
| frontend-design | skill `frontend-design` | Same SKILL.md as anthropics/skills (byte-identical). plugin.json v1.1.1. README text is older ("Bold aesthetic choices… High-impact animations") than the current SKILL.md | Apache-2.0 | Adopt the skill (vendor or plugin; see 4.5) |
| code-review | command `/code-review` (`allowed-tools`: gh issue/pr/search, `mcp__github_inline_comment__create_inline_comment`) | Haiku gate (closed/draft/already reviewed), finds relevant CLAUDE.md files, Sonnet summary, 4 parallel agents (2x CLAUDE.md compliance Sonnet, 2x Opus bug), validation subagents, only high-signal issues; `--comment` posts to PR | Apache-2.0 | Optional; the **bundled** `/code-review` skill already exists in Claude Code (see 5.3). Note its CLAUDE.md-compliance step keys on CLAUDE.md, while this repo uses AGENTS.md |
| pr-review-toolkit | command `/review-pr`; agents `code-reviewer` (opus), `code-simplifier` (opus), `comment-analyzer`, `pr-test-analyzer`, `silent-failure-hunter`, `type-design-analyzer` | Aspect-specific review agents | Apache-2.0 | Adopt-later (type-design-analyzer and silent-failure-hunter fit decoder/fail-closed patterns) |
| feature-dev | command `/feature-dev`; agents `code-explorer`, `code-architect`, `code-reviewer` (sonnet; tools Glob, Grep, LS, Read, …) | 7-phase guided feature workflow with clarifying questions | Apache-2.0 | Skip (repo already has its own lane/orchestration process) |
| security-guidance | hooks only: SessionStart (pip-installs Agent SDK into `~/.claude/security/`), UserPromptSubmit, PostToolUse on Edit/Write and on `git commit`/`push`, Stop (async LLM diff review) | ~37 regex pattern warnings; LLM diff review on Stop; agentic commit reviewer. Requires Python 3.8+, CLI ≥ v2.1.144, credentials | Apache-2.0 | Adopt-later, separate decision: it adds hooks, network/model calls and pip install; any enablement in `.claude/settings.json` needs the human approval AGENTS.md requires |
| claude-security | 17 agents, 6 skills, hooks | Full vulnerability scan/patch team | **Proprietary** | Out of scope |
| hookify | commands `/hookify`, `/hookify:list`, `configure`, `help`; agent `conversation-analyzer`; skill `writing-rules`; Python hooks for PreToolUse/PostToolUse/Stop/UserPromptSubmit | Create warn/block rules from markdown files `.claude/hookify.<name>.local.md` | Apache-2.0 | Adopt-later: candidate for a mechanical "no raw hex/px outside tokens file" warning, but a plain project hook is more transparent |
| plugin-dev | command `/create-plugin`; agents `agent-creator`, `plugin-validator`, `skill-reviewer`; 7 skills (agent/command/hook/skill development, mcp-integration, plugin-settings, plugin-structure) | Authoring toolkit | Apache-2.0 | Skip unless packaging a plugin |
| skill-creator | skill `skill-creator` | Same as anthropics/skills | Apache-2.0 | Use (already synced in this session) |
| claude-md-management | command `/revise-claude-md`; skill `claude-md-improver` | Audit/refresh CLAUDE.md, capture session learnings | Apache-2.0 | Skip (repo uses AGENTS.md; built-in `/doctor prompt-audit` covers auditing) |
| code-simplifier | agent `code-simplifier` (opus) | Simplify recently modified code | Apache-2.0 | Skip (bundled `/simplify` exists) |
| playground | skill `playground` with templates incl. `design-playground.md` | Self-contained HTML explorer with controls + live preview + copyable prompt; ends with `open <file>.html` | Apache-2.0 | Adopt-later for token exploration (e.g. tuning glass blur/opacity), output stays out of `src/` |
| typescript-lsp / csharp-lsp | `lspServers` in marketplace entry (`typescript-language-server --stdio`; `csharp-ls`) | Code intelligence (needs the language server binary on PATH) | Apache-2.0 | Adopt-later (needs binaries in the environment setup) |
| agent-sdk-dev, commit-commands, ralph-loop, explanatory-/learning-output-style, mcp-server-dev, code-modernization, session-report, receipts, project-artifact, theme-examples, champion-kit, math-*, cwc-makers, claude-code-setup, claude-for-manufacturing, mcp-tunnels, other *-lsp, example-plugin | various | — | Apache-2.0 | Skip for this effort |
| external `playwright` | `.mcp.json`: `{"playwright":{"command":"npx","args":["@playwright/mcp@latest"]}}` | Microsoft Playwright MCP | (plugin wrapper; MCP is Apache-2.0) | See section 5 |

Third-party design-adjacent entries in the marketplace (not evaluated in depth, listed for awareness):
`figma`, `chrome-devtools-mcp`, `modern-web-guidance` (Google Chrome), `superdesign`, `canva`,
`adobe-for-creativity`, `ui-theme-designer` (SAP).

### 2.3 Plugins in cloud sessions (important for this repo)

From `cloud-environments.md` "What carries over":
* Repo `CLAUDE.md`, `.claude/rules/`, `.claude/skills/`, `.claude/agents/`, `.claude/commands/`: **Yes**
  ("Part of the clone").
* "Marketplaces declared in your repo's `.claude/settings.json`": **No, in an Anthropic-hosted
  environment** (`extraKnownMarketplaces` not added).
* "Plugins enabled only in your user settings": No. For cloud, add the plugin to the claude.ai account at
  claude.ai/customize/plugins (`plugins/install.md`, Cloud session tab).
* Project-scope plugin = `enabledPlugins` entry in committed `.claude/settings.json`, but each
  collaborator must still run `claude plugin install <name>@<marketplace> --scope project`.

Consequence: the only mechanism that reliably reaches every cloud session of this repo with zero
per-user setup is **committing files under `.claude/`** (skills/rules/agents). Plugins work, but via
each user's claude.ai account.

---

## 3. frontend-design SKILL.md: summary and key quotes

Source: `anthropics/skills/skills/frontend-design/SKILL.md` (71 lines; identical in
`claude-plugins-official/plugins/frontend-design/skills/frontend-design/SKILL.md`).

Frontmatter:
```yaml
name: frontend-design
description: Guidance for distinctive, intentional visual design when building new UI or reshaping an existing one. Helps with aesthetic direction, typography, and making choices that don't read as templated defaults.
license: Complete terms in LICENSE.txt
```

### 3.1 Structure
1. Role: design lead at a studio known for distinct identities; client "has already rejected proposals
   that felt cliché or templated".
2. Ground the design in the subject matter (industry, materials, vernacular; confirm subject/audience/job).
3. Design principles: hero, typography, line length, banned typographic tells, structure-as-information,
   motion restraint, copy.
4. Process: calibration list of 5 AI-design clusters; two passes (token plan -> review against brief ->
   build); CSS specificity warning.
5. Restraint and self-critique: one bold element, quality floor (responsive, focus, reduced motion,
   accessible color), screenshot critique, "remove one accessory", keep notes.
6. Writing in design: user-perspective naming, active voice, consistent action names, errors and empty
   states as direction, sentence case.

### 3.2 Key verbatim excerpts (short)

* "make deliberate, opinionated choices about palette, typography, and layout that are specific to this brief, and take aesthetic risk if justified."
* "Typography carries the personality of the page. You don't need a different typeface for display or headline text and body content: use one family or two, and if two, make them clearly distinct."
* "set a clear type scale following the default guidance of The Elements of Typographic Style with intentional weights, widths, and spacing."
* "Default to line lengths of less than 80 characters."
* Banned tells: "Accenting just a single word or phrase in a headline" / "Using all caps for labels." / "Adding unnecessary typographic labels above content."
* "Visual structure is information." … "Before adding numbered markers, check the content really is a sequence."
* "fade-and-slide-up entrances on each section and hover transitions on every card are the generic default and read as AI-generated. Motion that answers a person's action (opening, expanding, confirming) is welcome when it shows what changed."
* Calibration cluster 4: "the SaaS-card kit: content chopped into identical rounded cards, one border-radius on everything regardless of hierarchy, the same soft grey shadow (rgba(0,0,0,.1)) under each, and gradient washes as decoration;"
* Cluster 5 includes "a tracked-out ALL-CAPS eyebrow label above every heading; meta strings joined with middle dots ('A · B · C') … a monospace face for small data labels; a '→' appended to link and button text."
* Precedence hook: "Where the brief pins down a visual direction, follow it exactly — the brief's own words always win, including when it asks for one of these looks. Where it leaves an axis free, don't spend that freedom on one of these defaults."
* Two-pass plan: "create a compact token system with color, type, layout, and principles." Color: "4–6 named hex values".
* "be careful of structuring your CSS selector specificities. It's easy to generate CSS classes that cancel each other out"
* "Spend your boldness in one place." / "Build to a quality floor without announcing it: responsive down to mobile, visible keyboard focus, reduced motion respected, visually accessible, harmonious color palettes."
* "Critique your own work as you build, taking screenshots to review if your environment supports it"
* Writing: "A user manages notifications, not webhook config." / "'Save changes,' not 'Submit.'" / "the button that says 'Publish' produces a toast that says 'Published.'" / "Errors don't apologize, and they are never vague about what happened. An empty screen is an invitation to act."

### 3.3 Fit analysis for an ERP design system
* Strong fit: quality floor, motion restraint, structure-as-information, CSS specificity warning,
  copy rules (these align with the repo's `frontend-screen-states` skill: error/empty/conflict states).
* Tension: the skill is written for *one-off distinctive briefs* ("take aesthetic risk"; "Human
  creatives … always try to do something new"). An ERP design system wants *consistency across
  screens and sessions*. Left alone, the skill could push each new screen toward novelty or re-invent
  a palette. The skill's own escape hatch (the brief wins) resolves this if the project skill is
  framed as a draft brief (section 4); the binding design system stays `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` (correction 9 Dec 2026).
* "use one family or two" and the type-scale rule should be satisfied once in tokens, not per screen.

---

## 4. Combining frontend-design with a project design skill (e.g. `goymen-premium-glass`)

### 4.1 Mechanics verified in docs
* Multiple skills can be active at once; there is **no documented content-precedence rule between two
  different skills** (precedence rules in `skills.md` "Resolve skills that share a name" only cover
  same-name skills: enterprise > personal > project; plugin skills are namespaced `/plugin:skill`, so
  they coexist). Conflicts are therefore resolved by wording, not by the loader.
* Skill `paths` frontmatter: "Glob patterns for the files that activate this skill", same format as
  path-specific rules, relative to primary working directory.
* Skill lifecycle: rendered SKILL.md stays in context; after compaction only the first 5,000 tokens of
  each re-attached skill are kept (25,000 combined), so "put the most important instructions near the
  top of SKILL.md".
* Subagents do not inherit skills invoked in the main conversation; use the subagent `skills:` field to
  preload (full content injected).
* Description listing cap: `description` + `when_to_use` truncated at 1,536 chars.

### 4.2 Recommended split of responsibilities
| Layer | Owns | Must not contain |
|---|---|---|
| `docs/ui/UI_DESIGN_SYSTEM.md` (existing) | The binding design system: canonical token values and rules | Agent instructions |
| `docs/ui/premium-glass/**` | Research and experimental standard (not binding) | Agent instructions |
| Project skill `goymen-premium-glass` | "This is the brief": pointer to token source files, hard rules (use tokens only; one radius scale; glass usage limits; Turkish copy rules), review checklist, which frontend-design advice is overridden | Copies of token tables (link instead), generic taste advice already in frontend-design |
| `frontend-design` (vendored or plugin) | Generic process, anti-template tells, quality floor, critique loop | Anything project-specific |
| `.claude/rules/frontend-styles.md` (path-scoped) | 5–10 always-true mechanical rules loaded whenever CSS/TSX is touched | Long procedures |
| Optional `.claude/agents/design-reviewer.md` | Isolated visual/a11y review with `skills: [goymen-premium-glass, frontend-design]` preloaded | Edit tools (keep read-only + screenshot) |

### 4.3 Wording that establishes precedence (put at the top of the project skill)
> **Correction (9 Dec 2026, U-2/U-3):** the draft below is superseded. `docs/ui/UI_DESIGN_SYSTEM.md` + `tokens.css` stay binding and win over any premium-glass brief; glass values are experimental. See `skills-taslak/goymen-premium-glass/SKILL.md` §0.

State explicitly, using frontend-design's own rule:
"This skill is the design brief for every UI change in this repository. Where frontend-design leaves an
axis free, follow it; where this brief pins a value (palette, type scale, radius, elevation, glass,
motion), the brief wins, as frontend-design itself requires ('the brief's own words always win').
Do not invent new hex values, fonts, radii or shadows: extend the token files instead and say so."

Also list overrides explicitly, e.g. "frontend-design's 'take aesthetic risk' applies only to new
showcase surfaces approved by the user, not to standard list/form/detail screens."

### 4.4 Avoiding duplication
* Link, don't copy: the skill body references `docs/ui/UI_DESIGN_SYSTEM.md` and the CSS token file(s)
  under `src/frontend/goymen-erp-web/src/` as the single source; Claude reads them on demand
  (progressive disclosure). Keep SKILL.md < 500 lines (both agentskills spec and Claude Code docs).
* Don't restate frontend-design's general rules; reference them by name ("apply frontend-design's
  quality floor and critique pass").
* Don't put the same rule in AGENTS.md, a rule file and a skill. Mechanical always-on rules -> path rule;
  procedures/checklists -> skill; values -> docs/tokens.
* A rule that must hold every time (e.g. no raw hex outside tokens) is better enforced by a test/lint
  (oxlint/Vitest) or hook than by prose; docs: "Claude skipped a rule that must hold every time: move
  the rule into a hook".

### 4.5 Vendoring vs plugin for frontend-design
* **Vendor** (copy `SKILL.md` + `LICENSE.txt` into `.claude/skills/frontend-design/`, pin the source
  commit `c82f95bc9d46` in a README/NOTICE line): works in every cloud session from the clone; Apache-2.0
  permits it if LICENSE is kept and changes are marked. Downside: manual updates.
* **Plugin** (`frontend-design@claude-plugins-official`): auto-updates, namespaced as
  `/frontend-design:frontend-design`, but in cloud sessions it must be enabled per user on claude.ai;
  project-scope enablement edits `.claude/settings.json` (a human gate in this repo's AGENTS.md).
* Recommendation: vendor unmodified (so diffs against upstream stay trivial) and put all project
  overrides in `goymen-premium-glass`. Note any `.claude/**` change is a governance file change under
  AGENTS.md (two independent reviews; `git diff --check`).

### 4.6 Visual verification options to wire into the design skill
* Bundled `/verify` and `/run` skills (docs: "Run and verify your app"); `/run-skill-generator` records
  a per-project `.claude/skills/run-<name>/` recipe. A project skill named `verify` makes Claude run it
  before each commit (v2.1.286+, see `skills.md` "Run your checks before each commit").
* Node Playwright already in the container (`playwright@1.63.0`, browsers in `/opt/pw-browsers`);
  `npx playwright` already allowed in `.claude/settings.json`.
* Playwright MCP (section 5).

---

## 5. Playwright and review integrations

### 5.1 Playwright MCP (microsoft/playwright-mcp, Apache-2.0, v0.0.86)
* Install for Claude Code: `claude mcp add playwright npx @playwright/mcp@latest` (README); also
  available as the `playwright` external plugin in claude-plugins-official (same `npx @playwright/mcp@latest`).
  For cloud sessions, a committed `.mcp.json` (project scope) loads in single-repo sessions.
* Works via accessibility snapshots (`browser_snapshot`), plus `browser_take_screenshot`,
  `browser_console_messages`, `browser_resize`, etc. Options relevant here: `--headless`,
  `--executable-path`, `--browser`, `--isolated`, `--viewport-size`, `--caps vision`, `--output-dir`,
  `--allowed-origins`, `--no-sandbox`. Requires Node ≥ 20.
* README itself recommends that coding agents consider **Playwright CLI + SKILLS**
  (github.com/microsoft/playwright-cli) instead of MCP for token efficiency (not evaluated here).
* "Playwright MCP is **not** a security boundary."
* Cloud caveat: `npx @playwright/mcp@latest` downloads at start (needs registry access) and its bundled
  Playwright version may want a different Chromium revision than `/opt/pw-browsers/chromium-1243`;
  `--executable-path` can point at the installed Chromium. Not tested (no install performed).
* Recommendation: **Adopt-later**. For deterministic design QA, prefer Playwright tests/screenshot
  scripts run through the existing Node Playwright, which produce reviewable artifacts in CI.

### 5.2 Claude Code's own browser options
* Claude in Chrome (`chrome.md`): extension-based, runs in the user's local Chrome/Edge; "Design
  verification: build a UI from a Figma mock, then open it in the browser to verify it matches". Local
  only, not a cloud-container option.
* Desktop app built-in browser pane and computer use: local/desktop features.
* In this cloud session, Anthropic-provided skills include `run` (bundled) and
  `anthropic-skills:artifact-emulator` (artifacts only, not web apps).

### 5.3 code-review and security-review
* Bundled `/code-review` skill (`commands.md`): `/code-review [low|medium|high|xhigh|max|ultra] [--fix]
  [--comment] [--max-findings …] [pr#|branch|path]`; `/review` alias; `ultra` = cloud ultrareview.
  This is distinct from the older `code-review` plugin command (section 2.2).
* Built-in `/security-review`: "Analyze the changes on your current branch for security
  vulnerabilities … diff between your branch and origin's default branch"; needs an `origin` remote.
* `/simplify` bundled skill: reuse/simplification/efficiency/altitude, no bug hunting.
* `security-guidance` plugin (hooks) and `claude-security` plugin (proprietary) are the plugin-based
  security options (docs pages `security-guidance.md`, `claude-security.md`).
* Team/Enterprise GitHub "Code Review" (Claude Ship) is configurable with `REVIEW.md` + `CLAUDE.md`
  (`code-review-customize.md`); not evaluated.

---

## 6. Claude Code configuration facts (verified against code.claude.com docs, 2026-12-09)

### 6.1 Skills (`skills.md`)
* Locations: project `.claude/skills/<skill-name>/SKILL.md`; nested `<subdir>/.claude/skills/` (loads
  when Claude touches files there; invoke as `/<subdir>:<name>`); personal `~/.claude/skills/` (not in
  cloud); plugin `<plugin>/skills/<name>/SKILL.md` as `/plugin-name:skill-name`; claude.ai-synced.
* Frontmatter fields (all optional; `description` recommended): `name`, `description`, `when_to_use`,
  `argument-hint`, `arguments`, `disable-model-invocation`, `user-invocable`, `allowed-tools`,
  `disallowed-tools`, `model`, `effort`, `context` (`fork`), `agent`, `background`, `hooks`, `paths`,
  `shell`, `metadata`, `license`, `compatibility`. Unknown fields ignored silently.
* Portability: claude.ai upload / Skills API / `package_skill.py` accept only `name`, `description`,
  `license`, `compatibility`, `metadata`, `allowed-tools` (hard error otherwise).
* Validate: `claude plugin validate .claude/skills` (v2.1.233+).
* Security note from docs: project skill `allowed-tools` applies "even in a `-p` run in a folder you've
  never trusted", so review it in PRs.

### 6.2 Agent Skills open standard (agentskills.io; `agentskills/agentskills/docs/specification.mdx`)
* Directory: `skill-name/SKILL.md` + optional `scripts/`, `references/`, `assets/`.
* Frontmatter: `name` (required, ≤ 64 chars, lowercase a–z 0–9 and hyphens, no leading/trailing/double
  hyphen, **must match parent directory name**), `description` (required, ≤ 1024 chars), `license`,
  `compatibility` (≤ 500), `metadata` (string map), `allowed-tools` (space-separated, experimental).
* Progressive disclosure: metadata ~100 tokens at startup; instructions < 5000 tokens recommended on
  activation; resources on demand; SKILL.md < 500 lines; references one level deep.
* Validator: `skills-ref validate ./my-skill` (Python package in `skills-ref/`).
* Note: Claude Code is looser (name optional, 1,536-char listing cap) than the spec (1024-char
  description). Writing to the spec keeps skills portable.

### 6.3 CLAUDE.md / AGENTS.md / imports (`memory.md`)
* Locations: managed (`/etc/claude-code/CLAUDE.md` on Linux), `~/.claude/CLAUDE.md`, project
  `./CLAUDE.md` or `./.claude/CLAUDE.md`, `./CLAUDE.local.md`. Concatenated, not overriding; subdirectory
  CLAUDE.md load on demand. Target < 200 lines.
* Imports: `@path/to/file`, relative to the importing file, max depth four hops; ignored inside code
  spans/blocks; imports do not reduce context cost.
* **AGENTS.md (critical for this repo):** Claude Code reads `AGENTS.md` (v2.1.277+) *only when there is
  no `CLAUDE.md`, `.claude/CLAUDE.md` or `CLAUDE.local.md`* in the working directory or above (default
  setting `claude-md-or-agents-md`). `.claude/rules/` files do *not* count and load alongside AGENTS.md.
  Adding a `CLAUDE.md` would silently stop AGENTS.md loading unless it contains `@AGENTS.md`.
  `InstructionsLoaded` hooks don't fire for AGENTS.md read via the setting.
* HTML block comments in CLAUDE.md are stripped before injection.
* Project-root instructions are re-read after `/compact`; path-scoped rules reload on next match.

### 6.4 `.claude/rules/` (exists; verified)
* `.claude/rules/**/*.md`, discovered recursively. Without `paths`: loaded at launch like
  `.claude/CLAUDE.md`. With `paths`: loaded when Claude Reads/Writes/Edits (or `cat`s) a matching file.
* `paths` is the **only** frontmatter field read; YAML list or comma-separated string; patterns
  relative to the directory containing the rule's `.claude` folder; brace expansion supported.
* User-level `~/.claude/rules/` loads before project rules (not in cloud).
* Rules load in cloud sessions ("Part of the clone").

### 6.5 Subagents (`sub-agents.md`)
* `.claude/agents/*.md` (priority: managed > `--agents` > project > user > plugin). Required: `name`,
  `description`. Optional (camelCase): `tools`, `disallowedTools`, `model` (`sonnet|opus|haiku|fable|`
  full id|`inherit`), `permissionMode`, `maxTurns`, `autoCompactWindow`, `skills`, `mcpServers`,
  `hooks`, `memory` (`user|project|local`), `background`, `omitClaudeMd`, `effort`, `isolation`
  (`worktree`), `color`, `initialPrompt`, `experimental.cacheTtl`.
* Non-fork subagents load the CLAUDE.md hierarchy incl. AGENTS.md and project rules (Explore/Plan
  skip it), but **not** skills invoked in the main conversation and **not** the output style.
* `memory: project` stores in `.claude/agent-memory/<agent>/` (committable).

### 6.6 Plugins and marketplaces
* Plugin layout: `.claude-plugin/plugin.json`, `commands/`, `agents/`, `skills/`, `hooks/hooks.json`,
  `.mcp.json`, LSP via `lspServers`. Scopes: user (`~/.claude/settings.json`), project
  (`.claude/settings.json` `enabledPlugins`), local (`.claude/settings.local.json`).
* Cloud: repo-declared marketplaces not added; user-scope plugins absent; use claude.ai account plugins.

### 6.7 Hooks and output styles
* Hook events include `SessionStart`, `UserPromptSubmit`, `PreToolUse`, `PostToolUse`, `Stop`,
  `InstructionsLoaded`, `FileChanged`, `PreCompact`/`PostCompact`, `SubagentStart/Stop`, etc.
  A `PostToolUse` hook with matcher `Edit|Write` could run a token-lint on CSS files. Repo hooks
  live in `.claude/settings.json` (human-gated here).
* Output styles: `.claude/output-styles/*.md`, frontmatter `name`, `description`,
  `keep-coding-instructions`; they change tone/format for the session and do **not** reach subagents.
  Not the right place for design rules.

---

## 7. Recommended file layout for persistent design knowledge

```
AGENTS.md                                   # unchanged; 1–2 lines max: "UI work: follow skill goymen-premium-glass; tokens in docs/ui/". (Do NOT add CLAUDE.md, or if added it must start with @AGENTS.md.)
docs/ui/UI_DESIGN_SYSTEM.md                 # canonical design-system doc (exists)
docs/ui/premium-glass/**                    # glass research, experimental (not binding)
src/frontend/goymen-erp-web/src/<tokens>.css  # the only place raw values live (name per repo)
.claude/rules/frontend-styles.md            # path-scoped, ≤ 15 lines of mechanical rules
.claude/skills/goymen-premium-glass/SKILL.md          # the brief + checklist; links to docs/tokens
.claude/skills/goymen-premium-glass/references/*.md   # optional: component recipes, review checklist
.claude/skills/frontend-design/{SKILL.md,LICENSE.txt} # vendored unmodified, upstream commit pinned
.claude/agents/design-reviewer.md           # optional read-only reviewer preloading both skills
```

Why each place (from the docs):
* AGENTS.md/CLAUDE.md: "facts Claude should hold in every session"; "If an entry is a multi-step
  procedure or only matters for one part of the codebase, move it to a skill or a path-scoped rule".
* Rules: load only when matching files are touched; survive compaction by reloading on match.
* Skills: load on relevance or `paths` match; hold procedures/checklists; progressive disclosure to docs.
* Agents: isolation for review; preload skills via `skills:`.
* docs/: human-owned source of truth that also serves people and other agents (Codex/ChatGPT lanes).

### 7.1 Frontmatter examples (verified field names)

`.claude/rules/frontend-styles.md` (only `paths` is read):
```markdown
---
paths:
  - "src/frontend/goymen-erp-web/src/**/*.css"
  - "src/frontend/goymen-erp-web/src/**/*.{ts,tsx}"
---

# Frontend style rules
- Use design tokens (CSS custom properties) only; no raw hex, rgb(), px shadows or font names outside the token file.
- New visual values go into the token file and docs/ui/UI_DESIGN_SYSTEM.md in the same change.
- For any visual change, apply the goymen-premium-glass skill.
```

`.claude/skills/goymen-premium-glass/SKILL.md` (spec-portable fields + Claude Code `paths`; drop
`paths` if it must also upload to claude.ai, since upload rejects non-spec keys):
```markdown
---
name: goymen-premium-glass
description: Göymen ERP design brief and token rules (premium glass). Use for any UI, CSS, layout, color, typography, spacing, motion or visual-review work in src/frontend/goymen-erp-web, including new screens, restyling and design-system components. Overrides generic frontend-design choices where it pins a value.
license: Proprietary. Internal to the repository.
paths:
  - "src/frontend/goymen-erp-web/src/**/*.css"
  - "src/frontend/goymen-erp-web/src/ui/**"
---

# Göymen premium glass: draft design brief (not binding; UI_DESIGN_SYSTEM.md stays binding)
(Top 5,000 tokens survive compaction: put precedence + hard rules first.)
1. UI_DESIGN_SYSTEM.md + tokens.css win over this draft brief; frontend-design applies only where neither leaves an axis free.
2. Source of truth: docs/ui/UI_DESIGN_SYSTEM.md and the token CSS file. Read them before editing.
...
```

`.claude/skills/frontend-design/SKILL.md`: copy upstream verbatim (frontmatter `name`, `description`,
`license: Complete terms in LICENSE.txt`) plus `LICENSE.txt`.

`.claude/agents/design-reviewer.md` (camelCase fields; `skills` preloads full content):
```markdown
---
name: design-reviewer
description: Reviews a UI change against the Göymen design brief and tokens; takes screenshots with the repo's Playwright setup and reports deviations. Use after visual changes, before PR.
tools: Read, Grep, Glob, Bash
model: inherit
skills:
  - goymen-premium-glass
  - frontend-design
color: purple
---

You review UI diffs for token compliance, hierarchy, focus visibility, reduced motion,
contrast, and Turkish copy rules. Report findings with file:line; do not edit files.
```

Optional `paths`-free alternative for the skill: rely on `description` triggering only; adding `paths`
makes activation deterministic when CSS/UI files are touched.

---

## 8. Governance notes specific to this repo (from AGENTS.md, read-only)
* `.claude/**` files are governance/process files: merge needs two independent exact-head reviews and
  `git diff --check`; no CI requirement for doc-only PRs.
* `.claude/settings.json` changes (enabling plugins, hooks, MCP permissions) need Sinan's approval line
  on Issue #1189 (previously #66). Vendoring skills/rules/agents does not touch settings.json.
* Lanes: frontend/design system is the Claude lane; backend calculators remain Codex lane.

## 9. Summary of recommendations
| Item | Decision |
|---|---|
| frontend-design | Adopt, vendored unmodified with LICENSE, subordinate to project brief |
| Project skill `goymen-premium-glass` | Create (author/test with skill-creator) |
| `.claude/rules/frontend-styles.md` | Create (short, path-scoped) |
| design-reviewer subagent | Adopt-later (after skill stabilizes) |
| skill-creator | Use in-session (already synced), don't vendor |
| webapp-testing | Adopt-later as a Node-Playwright adaptation; don't vendor Python version |
| Playwright MCP | Adopt-later; prefer scripted Playwright screenshots |
| playground plugin | Adopt-later for token exploration |
| pr-review-toolkit, security-guidance, hookify, LSP plugins | Adopt-later, separate decisions (settings.json human gate) |
| web-artifacts-builder, theme-factory, brand-guidelines, canvas-design, algorithmic-art, mcp-builder, docx/pdf/pptx/xlsx, doc-coauthoring | Skip |
| Adding CLAUDE.md | Avoid; if needed, first line `@AGENTS.md` |
