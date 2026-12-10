> **Ham kanıt (ajan çıktısı, 9 Aralık 2026).** Bütünleşik denetim oturumunun salt-okur araştırma ajanı tarafından üretildi; düzenlenmedi. Etiketler: [V]/[V-opened] doğrulandı, [V-search] yalnız arama özeti, [I] çıkarım. Bağlayıcı karar değildir; özet ve düzeltmeler üst klasördeki numaralı dokümanlardadır.

# Göymen ERP — planned-work inventory (anti-duplication baseline)

Read-only survey, 9 Dec 2026. Repo `/home/user/GoymenERP`, `HEAD = origin/main = e84972ae` (9 Dec 15:23 UTC).
PR status from `gh api repos/sinangym/goymenerp/pulls` (REST), taken the same evening. Nothing was changed, built or committed.

Status words used here:
- **done (main)**: merged into main.
- **in train**: merged into a `claude/tren-N` branch, not yet in main. Tren-3 → main is PR #1257 (open). Tren-4 and tren-5 are integration branches.
- **open PR**: a PR exists but is not merged.
- **code-complete/off**: the code is in main but held off behind a flag or human gate.
- **planned**: in a plan or decision, with no code/PR found.
- **deferred**: pushed out by a decision.
- **undecided**: no decision exists.

Lanes (AGENTS.md:84-88): **Codex** = backend, endpoint, real SQL, OpenAPI, formula calculator. **Claude** = all frontend, React shell, screens, generated-client use, browser/a11y. **ChatGPT** = business spec, acceptance, formula golden, backlog, arbitration. **CODEX-ORCHESTRATOR** = merge. Claude may merge its own `claude/*` PRs (25 Oct decision).
Caveat: UYGULAMA_PLANI_2026-11-26.md:35,118 records a temporary 26 Nov hand-over of all development, frontend included, to Codex. Every Dec PR listed below is a `claude/*` branch, so in practice the Claude lane now carries both backend and frontend.

---

## 1. UX and design-system items

### 1.1 Base design system — `docs/ui/UI_DESIGN_SYSTEM.md` (status: base reference; its tokens are "initial values until brand + WCAG 2.2 AA validation", :3)

| Item | Content | Line |
|---|---|---|
| Character | Plain, corporate, controlled. **"Not overly soft or decorative"**. Dark navy fixed menu, white toolbar, light neutral work surface. Single blue accent; semantic colours carry status only. | :5-11 |
| Tokens | nav-bg #071F3D, primary #0B6FE8, page-bg #F5F7FA, surface #FFF, success/warning/danger/info… Radius 8-12 px. **"No heavy shadows, wide gradients or colour clutter"**. Colour never carries meaning alone. | :13-31 |
| Shell order | Left menu → toolbar (company, search, + Yeni, notifications, help, user) → header → filter/KPI area → workspace → **right 320-380 px AI/detail panel** | :33-44 |
| Page types | Dashboard/control centre = **KPI → needs attention → daily work → risk table**; list + drawer; 360 detail; guided form; full-screen workspace; compare/preview | :46-57 |
| AI standard | AI proposes → user previews → user approves → ERP applies → audit. The panel can be closed. AI never invents price, formula, FX rate, stock or accounting facts. | :79-89 |
| Responsive | ≥1440 / 1024-1439 / 768-1023 / <768 single column. "Phone support is not proven by min-width alone; each real task flow is accepted on mobile separately." | :106-113 |
| Code tokens | `src/frontend/goymen-erp-web/src/ui/tokens.css` (`--goy-ds-*`, GOY-DS-001; per the UX report it deliberately styles no element). UX report §4.1 | UX:487 |

**Conflict to flag:** a "Premium Glass" look (blur, translucency, gradients, heavy shadows) contradicts UI_DESIGN_SYSTEM.md:8 and :31. Adopting it needs a new UI decision. The design-system file is not KARAR_SICILI, but DS-01 (below) makes it the single source of truth for tokens. Blur already appears in old prototypes, but only on modal backdrops (`docs/ui/prototypes/finance/v4/...html:87,141`, `cari-workspace-v3.html:309,318`).

### 1.2 UX report — `docs/delivery/UX_MENU_FRONTEND_INCELEME_2026-12-08.md` (report, not a decision; Sinan answered it on 8 Dec, mapping at :14-31)

**Quick wins UX-01…UX-10 (:533-544)**

| ID | Scope | P/Effort | Status | Evidence |
|---|---|---|---|---|
| UX-01 | Remove decision IDs from user text + Vitest rule | P1/S | **done (main)** | #1234 `2eb6299` (9 Dec), `src/test/userTextDecisionIds.test.ts` |
| UX-02 | Clean developer language ("sunucu…", "kaynak yok"…) | P1/S | **done (main)** (#1234) | :536 |
| UX-03 | Token-based base style for native input/select/textarea/button | P1/S-M | **in train** (#1249 "UX dilim 4" → tren-3 → PR #1257) | :537 |
| UX-04 | Credit limits / opening balances: show party code + name instead of ID fragment (+backend, K3) | P1/M | **in train** (#1236 → tren-3) | :538, backend §3.4 :410-471 |
| UX-05 | Purchasing Georgia/green/cream and Manufacturing green buttons → shared tokens | P1/S | planned (no PR seen) | :539 |
| UX-06 | Visual bugs (Stock header, new party overflow, FX rates header) | P1/S | planned | :540 |
| UX-07 | Menu-name casing; menu name = page title | P2/S | planned | :541 |
| UX-08 | Empty states with an action | P2/S | planned | :542 |
| UX-09 | Single date/time format | P2/S | planned | :543 |
| UX-10 | Hard-to-undo actions → ⋯ menu + confirm | P2/S | planned | :544 |

**Menu MN-01…MN-11 (:548-560)**; decisions KLN-D124/D125/D126/D128

| ID | Scope | Status | Evidence |
|---|---|---|---|
| MN-01 | Onaylarım/Görevlerim/Bildirimlerim under Çalışma Merkezi, plus extra links | **in train** (#1255 "menü 6a" → tren-4) | :550 |
| MN-02 | Settings in 10 categories + settings home | **in train** (#1261 "menü 6d" → tren-5) | :551 |
| MN-03 | Merge prepare/approve/reverse pairs into tabbed hubs | **open PR** #1265 "menü 6e" (Accounting + Finance hubs) | :552 |
| MN-04 | All approval entries in Onaylarım (needs the backend inbox to list every type) | planned; #1265 says "C8 not in this slice" | :553 |
| MN-05 | Move Credit limit → Cari›Risk, NOPO receipt → Mal kabul, Opening → Ayarlar›İlk kurulum | **in train** (#1256 "menü 6b" → tren-4) | :554; KLN-D125 |
| MN-06 | Action-named links → in-screen buttons | partly in #1265 (prepare screens reached via the hub) | :555 |
| MN-07 | Customer returns menu vs SAT-D8 | **decided**: KLN-D126, no separate menu entry; #1256 + #1259 (invoice-level "İade başlat", tren-4) | :556 |
| MN-08 | Toolbar "+ Yeni"; Ctrl+K open by record number + settings search | "+ Yeni" **in train** (#1258 "6c"); Ctrl+K extension planned | :557 |
| MN-09 | Collapsible menu, multiple groups open | **in train** (#1258) | :558 |
| MN-10 | Favourites + role-based home widgets | decided (KLN-D127/D128); **no PR seen** | :559 |
| MN-11 | Global search: dispatch note, invoice, PO, production order, plate (+backend) | planned | :560 |

**Module redesign PM-01…PM-12 (:564-577)**

| ID | Scope | Status |
|---|---|---|
| PM-01 | Sales order draft form (searchable customer, side summary…) | partly **done (main)**: help bubbles + date defaults to today (SAT-D493), #1237 `c2573f4`. The rest is planned. |
| PM-02 | Product list columns + filters | **in train** (#1253 "UX dilim 5" → tren-4) |
| PM-03 | Product detail tabs (BS-9) | planned |
| PM-04 | Stock column in the product list (+backend port) | planned |
| PM-05 | Searchable party selector on Cari Hesap Takibi | planned |
| PM-06 | Cari 360 tabs | planned (L) |
| PM-07 | Simplify finance lists | planned |
| PM-08 | "+ Yeni tahsilat" from the list | **decided**: FNS-D165 (EK2:134); no PR seen |
| PM-09 | Work management table labels | planned |
| PM-10 | Home work cards | superseded by **KLN-D127** (counts allowed) |
| PM-11 | Replace ID inputs with pickers (reporting, AI work command…) | planned |
| PM-12 | Stock status column layout | planned |

**Design-system DS-01…DS-11 (:581-593)**; all owned by the Claude/frontend lane

| ID | Scope | P/Effort | Status |
|---|---|---|---|
| DS-01 | Token reconciliation: `tokens.css` ↔ `UI_DESIGN_SYSTEM.md` as one source; retire `--shell-*/--color-*/--space-*`; ban raw hex in module CSS | P1/M | planned (UX-03 in #1249 is related) |
| DS-02 | Form controls: TextInput, Select, Combobox (async), Textarea, Checkbox/Radio, DateInput, NumberInput (with units) | P1/M-L | planned |
| DS-03 | PageHeader, FilterBar + "Tüm filtreler" drawer, EmptyState | P1/M | planned |
| DS-04 | HelpTip/Popover + "Nasıl çalışır?" drawer | P1/S | **HelpTip done (main)**: #1237, `src/frontend/goymen-erp-web/src/ui/HelpTip.tsx`. "Nasıl çalışır?" drawer not seen. |
| DS-05 | Tabs, Section/Card, DescriptionList, Drawer | P2/M | planned |
| DS-06 | Single StatusChip (22 → 1) | P2/S | planned |
| DS-07 | Move lists to DataTable (275 `<table>` / 21 DataTable) | P2/L | planned |
| DS-08 | Typography scale 30 → 6 | P2/S-M | planned |
| DS-09 | A11y debt (table-name 42, th-scope 79, nested-main 34) | P2/M | planned |
| DS-10 | Screenshot regression only against LOCKED_VISUAL references (U-01, S-02); D-01 is not locked | P3/M | planned |
| DS-11 | Density option (Compact/Comfortable) | P3/S | planned |

Proposed order (:595-598): week 1 UX-01…06 + DS-04 + MN-01; weeks 2-3 DS-01/02/03 + PM-01/02/03/05 + MN-02/03; later Cari 360, approval aggregation, search.

### 1.3 Shell decisions of 8 Dec — `docs/decisions/SINAN_KARARLARI_2026-12-08_ACILIS_HAZIRLIK_EK2.md` (PR #1232, main)

| ID | Decision | Status | Line |
|---|---|---|---|
| KLN-D124 | Menu: KLN-D1 top headings kept. Fewer sub-links (tabs). **All approvals in Çalışma Merkezi › Onaylarım.** Prepare actions become in-screen buttons. "+ Yeni" and menu collapse added. Settings categorised. Onaylarım listing every type is a backend dependency. | 6a/6b/6c/6d in trains, 6e open PR | :139 |
| KLN-D125 | Three menu moves (Risk, Mal kabul, İlk kurulum) | in train (#1256) | :140 |
| KLN-D126 | No separate customer-returns menu entry (SAT-D8) | in train (#1256, #1259) | :141 |
| **KLN-D127** | **Home: role-based work cards with real, permission-filtered counts** (e.g. salesperson: pending quotes/orders; accounting: journals awaiting approval). Each count is server-computed from the owner module's read port, never mock or client-side. Which role sees which card is proposed in the frontend slice. **Work-card counts are not EK-26 KPIs; KPIs are activated separately per EK-26.** | **planned (no PR)** | :143 (and override note :29-33) |
| KLN-D128 | Favourites persistent (per user + company, link only, grants no permission); recent screens per session (YOL-D24) | planned (no PR) | :144 |
| SAT-D493 | Order date defaults to today (Europe/Istanbul) | done (main) #1237 | :142 |
| FNS-D165 | "+ Yeni tahsilat" from the list | planned | :134 |
| Limits | KLN-D124-D128, SAT-D493 and FNS-D165 are frontend slices. Menu changes grant nothing. | — | :167 |

Related older decisions: KLN-D1 thirteen top headings, including "12 Raporlar" (`SINAN_KARARLARI_2026-11-03_MENU.md:27`). KLN-D2 Settings sub-sections (:28). YOL-D24 session-only recent screens (`…11-22_EK_SORULAR.md:125`). DEC-GOV-007 "no empty menu" (KARAR_SICILI.md:56). D-01 home reference is `DESIGNED_NOT_LOCKED` (`docs/ui/SCREEN_CATALOG.csv:12`).

---

## 2. AI plans and code status

Hard human gates throughout: provider/contract, key, KVKK, monthly budget, hardware (OPEN-014/020), production activation (AI-D6), grants. Runtime is **off by default** (`Ai:Enabled=false`, only the `Fake` provider ships, and it is refused in Production; `src/backend/GoymenERP.Api/Ai/README.md:7-10`).
Latest AI scope decisions (`SINAN_KARARLARI_2026-12-06_ACILIS_HAZIRLIK.md`):
- **AI-D62** (:231): Anthropic vs OpenAI comparison on a 150-200 item set, built Jan 2027, run Feb 2027 in test. AI starts closed in production.
- **AI-D63** (:232): no on-prem model for now. Document/e-mail free-text reading stays closed.
- **AI-D64** (:233): **cloud AI gets only questions with no personal data; content with a person's name or a money amount never goes to the cloud and is refused.** This directly limits AI management/finance summaries.

### 2.1 `docs/delivery/AI_MERKEZI_PLAN_v1.md` (3 Nov; status table 11 Nov at :24-35; slices :74-91)

| Slice | Scope | Plan status (11 Nov) | Code evidence today |
|---|---|---|---|
| AI-0 | Plan + AI-D1…D6 | merged | — |
| AI-1 (W05.1) | ADR-008, `BuildingBlocks/Ai` contract types | merged (#945) | `src/backend/BuildingBlocks/GoymenERP.BuildingBlocks/Ai/*` |
| AI-2 (W05.2) | Durable security-event channel | PR #1093 open (AI-2a), #1097 (AI-2b) still **open** | a `SecurityEvents` module exists in main; AI events are read through `GET /api/v1/security-events` (Ai/README.md:77-79) |
| AI-3 | `Modules/Ai` runtime, `GET /api/v1/ai/capabilities`, `POST /api/v1/ai/ask` | waiting (then) | **code-complete/off**: `Endpoints/AiEndpoints.cs:31,49`, `Ai/AiAskService.cs` |
| AI-4a/4b | External egress filter; Settings AI policy | 4a merged (#970) | Settings gateway policy + ledger (Ai/README.md:20) |
| AI-5 | Right AI panel | merged (#947) | `src/frontend/goymen-erp-web/src/ai/AiPanel.tsx`, mounted at `shell/AppShell.tsx:622` |
| AI-6 | READ tools | waiting | **about 48 READ tools** (e.g. `sales.order-status.v1`, `finance.due-open-items.v1`, `reporting.otif-page.v1`, `work.overdue-approvals.v1`, `decisions.lookup.v1`) |
| AI-7 (W06) | AI Centre AI-01/02/03 (daily summary, cards, feedback, tool/policy view) | waiting | partial: feedback (`Endpoints/AiEndpoints.Feedback.cs`), gateway admin screen `/ayarlar/yapay-zeka-ag-gecidi` (Ai/README.md:70-79). **No dedicated AI-01 "AI Merkezi" daily-summary/recommendation screen found.** |
| AI-8 | External HTTP adapter (off) | waiting | `Ai/External/*` (ExternalAiModelProvider, protocol adapters) |
| AI-9 | OCR/document draft | waiting | `Ai/DocumentDrafts/*`, `POST /api/v1/ai/document-drafts` (AiEndpoints.cs:114); free text closed by AI-D63 |
| AI-10 | WRITE: preview → approve → owner command | waiting | `Ai/Commands/AiCommandPipeline.cs`, `/api/v1/ai/work-commands` (AiEndpoints.WorkCommands.cs) |

Open questions are in `docs/delivery/AI_KARAR_PAKETI_2026-11.md` (plan :37, :153-162).

### 2.2 `docs/delivery/AI_TREN_PLANI_v2.md` (22 Nov; slices :65-81, :112-121). Sequence and scope later revised by DALGA_PLANI_v2

| Slice | Scope | Status / code evidence |
|---|---|---|
| AI-11 | Model-agnostic gateway + evaluation | **code-complete/off**: `Ai/Gateway/AiGateway.cs`; eval `Ai/Evaluation/AiEvalRunner.cs`; set `contracts/ai/eval/eval-set-v1.json` |
| AI-12 | Knowledge base (decision/README/golden index, versioned, cited) | **code-complete/off**: `Ai/Knowledge/AiDecisionIndex.cs`, `ReleaseKnowledgeLookupAiTool.cs`; approval module `src/backend/Modules/AiKnowledge` (group-wide approval, AI-D46; `GET/POST /api/v1/ai/knowledge/...`) |
| AI-13 | Read tools, 3-6 per module | code-complete (about 48 tools, see 2.1) |
| AI-14 | Approval-box helper (summary/risk card, AI-D13) | Work single inbox + modelless evidence card exist (`work/WorkApprovalEvidenceSummary.tsx`, tool `work.approval-evidence.v1`). Gateway feature `Summary` (WP-B2) is declared (`BuildingBlocks/Ai/AiGatewayVocabularyV1.cs:13-14`), but **no caller was found outside the gateway** → AI summary on approval cards looks **not implemented** |
| AI-15 | Document → draft | code-complete/off (DocumentDrafts); free text closed (AI-D63) |
| AI-16 | Natural-language query/report | narrow: OTIF only (`src/frontend/goymen-erp-web/src/ai/aiDefinedQuery.ts`, tool `reporting.otif-page.v1`) |
| AI-17 | Personal assistant + memory, out-of-system chat | memory `Modules/Work/.../AssistantMemory/WorkAssistantMemoryServiceV1.cs`, `Endpoints/WorkAssistantMemoryEndpoints.cs`, `work/AssistantMemoryPage.tsx`; chat mode `AiFeatureV1.Chat` (AiAskService.cs:274) |
| AI-18 | Scheduled tasks (morning summary, read-only) | code-complete/off: `Ai/ScheduledTasks/*`, `/api/v1/ai/scheduled-tasks`, UI `ai/ScheduledTasks.tsx`; AI-D53 (max 1 morning task), AI-D60 (call outside DB lock, ask "retry?") |
| AI-19 | Learning loop (feedback → rule suggestion) | feedback only (`Ai/Feedback/*`); rule suggestion is **Y-D deferred** (DALGA_PLANI_v2.md:172-182) |
| AI-20 | AI Centre screens (usage, audit, policy, KB management) | gateway management screen exists (WP-A5); KB approval endpoints exist; no single "AI Merkezi" hub |
| AI-21 | Conversational settings/permission requests (AI-D16) | `Ai/Preparation/*` (bank institution, role assignment form, critical role request) |
| AI-22 | Scheduled external e-mail (AI-D17/D27) | `Ai/Email/*`, `/api/v1/ai/record-emails`; off until an account is connected |
| AI-23 | Security/tech watch (AI-D18) | `Ai/SecurityWatch/SecurityTechWatchAiTool.cs` |
| AI-24 | General command tools (preview + approval) | first families only: Work commands (AI-D58/D59) |
| AI-25 | Recipe library | **deferred (Y-D)**, no code |
| AI-26 | Single work box | Work module (inbox, tasks, notes, delegations, morning summary) in main |
| AI-27 | Evaluation + autonomy levels | eval runner exists; autonomy increase **deferred (Y-D)** |
| AI-28 | Knowledge graph + event memory | **deferred (Y-D)**, no code |
| AI-29 | Specialist agents + coordinator | **deferred (Y-D)**, no code |

### 2.3 `docs/delivery/WORK_AI_TAMAMLAMA_PLANI_v1.md` (22 Nov; packages :47-109; order :111-123)

Plan rule: code complete, activation at human gates, fake provider, flags off (:11-15). Code status by quick grep:

| Pkg | Scope | Code evidence |
|---|---|---|
| WP-A1 | Gateway, task × data-class table, budget ledger, per-feature kill switch | `Ai/Gateway/AiGateway.cs`, Settings ledger |
| WP-A2 | Comparison runner | `Ai/Evaluation/*` |
| WP-A3a/b/c | Read tools | about 48 tools |
| WP-A4 | Knowledge sources, decision index approval, masking | `Modules/AiKnowledge`, `Ai/Knowledge/*` |
| WP-A5 | AI management screen | `/ayarlar/yapay-zeka-ag-gecidi` (`settings/AiGatewayPage`) |
| WP-A6 | External text quarantine, tool-description pin | `BuildingBlocks/Ai/AiExternalContentQuarantineV1.cs`, `AiToolDescriptionPinV1.cs` |
| WP-B1 | Screen-bound panel, cited answer | AiPanel + `AiOpenRecordContextBindingV1.cs` |
| WP-B2 | Approval-card summary + risk flag, "disagree" + reason | **not found** (feature enum only) |
| WP-B3 | Document → draft | DocumentDrafts |
| WP-B4 | Narrow NL query (defined measures, numbers only from tools) | OTIF only |
| WP-B5 | General chat (ERP tools closed) | `AiFeatureV1.Chat` |
| WP-C1 | Approved write pipeline | `Ai/Commands/*`, `SqlAiCommandLedger.cs` |
| WP-C2 | First command family + "open screen and fill" | Work commands (AI-D58/D59) |
| WP-C3 | Conversational settings/permission request | `Ai/Preparation/*` |
| WP-C5 | Scheduled tasks + morning summary per role | `Ai/ScheduledTasks/*`, `/api/v1/work/morning-summary` |
| WP-C6 | Personal memory + manager visibility | Work AssistantMemory |
| WP-C7 | E-mail | `Ai/Email/*` |
| WP-C8 | Read-only external connection pilot | `Ai/Pilot/*`, `POST /api/v1/ai/external-read-pilot/read` |
| WP-C9 | Learning record | `Ai/Feedback/*`, `Ai/Answers/AiAnswerReceiptWriterV1.cs` (acceptance counts not yet registered, Ai/README.md:75-77) |
| WP-C10 | Security-event read + tech watch | SecurityWatch, `security.events.summary.v1` |
| WP10 | Exception-first home | `GET /api/v1/work/exception-home` (`Endpoints/WorkExceptionHomeEndpoints.cs:13`), `work/ExceptionHome.tsx` |
| WP11 | "Explain this number" (margin, production cost, mass balance) | `…/lines/{lineId}/margin-explanation` (SalesEndpoints.cs:1828), `/orders/{id}/production-cost/explanation`, `ui/ExplainTrace.tsx` |
| WP12 | Bank statement import + matching | `FinanceEndpoints.BankStatements.cs:16-17` (`/api/v1/finance/bank-statement-imports`, `…-matches`) |
| WP14 | Report centre, export, saved views, auditor pack | `Modules/Reporting` (see §6) |
| WP16 | Security scanning, AI tests in CI | AI eval CI wiring = WP16 (Ai/README.md:114) |

Per the memory note "tren2 SQL closure handoff", all this code entered main with #1209 (`cf2d2989`, 2 Dec, CI green, two K3 approvals). Several READMEs still say "real SQL/K3 acceptance pending" for individual migrations (e.g. `Modules/AiKnowledge/README.md:7,46-47`).

### 2.4 `docs/features/ERP-000J_AI_GATEWAY_CONTRACT_v1.md`
Front-matter (:1-12): `contract_status: OPEN`, `implementation_status: BLOCKED`, `production_activation: NO-GO`, owner CODEX-PLATFORM, `reviewed_base_sha d5bcd5b`, dated 2026-08-29. **Stale**: code exists, but the contract is still formally open. Production activation is still NO-GO, which matches AI-D62.

---

## 3. KAPANIS_PLANI_v1 — İP-21, İP-22, reporting/KPI/mobile; EK-26; KLN-D127

Source `docs/delivery/KAPANIS_PLANI_v1.md` (2 Dec). Phase table :13-21: İP-21/22/23 run "in parallel, behind a flag, opened after acceptance" (:20). "Later" = 13-week cash plan (FNS-D135), waves 2-6, GSP/GIN (:21). Status table :155-168: **İP-21…İP-23 = BEKLIYOR** (:165).

| İP | Full scope (verbatim summary) | Basis | Type | Status |
|---|---|---|---|---|
| **İP-21** (:56) | Reporting/Work/UI: export + saved view on operations lists; **Reports menu group**; status axes in purchasing/logistics/manufacturing; My Work four views; **four proactive alert families**; dedup sources; **management views (revenue/collection, cash risk)**; WP14/P4 dated position; over-plan shipment refusal text; Cari 360 risk validation; common summary label on lists (P22-2…P22-8, P25-13, P5-1, P5-5, P29-1, P29-2, P29-7, P29-8, P26-7, D171-1) | YOL-D69 (exports, :125), **YOL-D70** (4 alert families: overdue receivable/risk breach; late order/shipment; below floor price/low margin; pending invoice/stock mismatch; thresholds entered by Sinan in Settings, none hard-coded, :126), **YOL-D71** (no budget module in year 1; management screens show **revenue/collection split, cash risk and process exceptions**, :127). All in `SINAN_KARARLARI_2026-12-02_KAPANIS_SORULARI.md` | K2/K3 | BEKLIYOR. Also bound to it: P25-12 order confirmation/proforma/dispatch preview PDF (:93), P30-7,9 → YOL-D70 (:102) |
| **İP-22** (:57) | AI: AI-D59 three Work commands; AI-D60 scheduled call outside lock + "failed / retry?"; prompt-injection eval item; draft passivation (90 days); confidential data classification; draft duration measurement; auto-close on a new tool; role-based AI tools; C3 scope preview (P27-6, P27-7, P30-1…5, P31-8/9/11/13/15, D53-2) | AI-D59 (`…12-02_KURULUM_VE_ACILIS.md:25`: requester may approve own preview only for create task / add note / complete personal task); AI-D60 (`…KAPANIS_SORULARI.md:169`); AI-D61 (90-day draft passivation, :170); AI-D53. Later additions AI-D62/63/64 (`…12-06_ACILIS_HAZIRLIK.md:231-233`) | K3 | BEKLIYOR. AI stays off in production; may be switched on in test once a key is entered (YOL-D68, `…KAPANIS_SORULARI.md:124`) |
| İP-16 (:51) | Cari: draft + completeness gate; IBAN change request/approval; **group reconciliation screen (FNS-D132); simple consolidation report (FNS-D133)** | KIM-D63-65, CARI-DEC-004, FNS-D132/133 | K3 | BEKLIYOR |
| İP-17 (:52) | Finance/accounting: journal authority + limit; control-account guard; Mikro export + journal-number write-back; mapping table; quantity class transfer; leasing; "not an official ledger" notice | FNS-D136, D138-141 | K3 | BEKLIYOR (mapping/accounting work continues in Dec decisions) |
| İP-08 (:38) | Trial balance ↔ sub-ledger reconciliation tool, **daily difference report**, stop mechanism | YOL-D58/64, FNS-D139 | K3 | BEKLIYOR |
| İP-09 (:39) | OpenTelemetry metrics, Grafana/Prometheus/Loki (ops monitoring, not business KPI) | YOL-D64/65 | K3+DOC | BEKLIYOR |
| İP-05 (:35) | Invoice-based opening balances (receivable/payable/advance) | YOL-D52 | K3 | **in train** (#1228 → tren-3) |
| İP-06 (:36) | Cheque/note portfolio opening + endorsement / own cheque / return | YOL-D53, FNS-D134 | K3 | open PR #1266 (P2-f1b issued cheques) |

**Mobile in KAPANIS_PLANI:** no İP covers mobile. The only nearby text is the login note: VPN + web/mobile browser with password, MFA later (`…KAPANIS_SORULARI.md:64,175`).

**EK-26 KPI v1** (`docs/decisions/SINAN_KARARLARI_2026-10-21.md:216`, status SPEC, **"no activation"**):

| Screen | KPI |
|---|---|
| D-01 Role-based home | daily shipment tonnage |
| D-03 Management summary | open order tonnage |
| D-04 Operations pulse | weighbridge exception rate |
| PR-01 Production overview | line efficiency (actual/plan kg) + mass-balance deviation |
| F-01 Finance overview | overdue receivables (SRC) |
| M-01 Accounting control centre | pending/erroneous record count (SRC) |

Rule: every KPI has a `FormulaId` in a calculator and reads the owner module's port. **Code:** no `Kpi*`/`FormulaId` KPI service found in `src/`. The only KPI-linked endpoint is Sales API-41 open orders, which cites "KPI No 124" (`Modules/Sales/.../SalesReportContractsV1.cs:13-14`). Related: No 128 scheduled report = D-01/D-03/D-04 KPI snapshot exports, while M-01/F-01 are not scheduled in v1 (Finance STOP) (`…10-21.md:212`). No 143: scheduled reports run per recipient's own permission (:213).
Master screen catalogue: D-01…D-07 (`docs/master/GOYMEN_ERP_MASTER_RAPOR_V3.md:1252-1262`), PR-01 (:1354), M-01 (:1415), F-01/F-11/F-12/F-16 (:1429-1444), R-01…R-05 (:1451-1455), AI-01…03 (:1456-1458).

**KLN-D127** home work cards: see §1.3. Planned, frontend + owner read ports, no PR. ShellHome still says "no count or KPI" (`src/frontend/goymen-erp-web/src/shell/ShellHome.tsx:3-7`). Building blocks that already exist: exception home (`/api/v1/work/exception-home`), work morning summary (`/api/v1/work/morning-summary`), Work inbox counts.

---

## 4. Finance scope decisions for management finance

| Decision | Content | Line |
|---|---|---|
| YOL-D3 | Year 1: **official accounting and e-Defter stay in Mikro**; ERP prepares journals/VAT data for Mikro | `…11-22_YOL_HARITASI.md:34` |
| YOL-D63 | Waves 2-6: 2 e-Belge + Mikro export; **3 cost allocation (labour/energy/freight)**; 4 quality/quarantine; 5 direct shipment/logistics; 6 equipment/maintenance/digital factory | `…12-02_KAPANIS_SORULARI.md:119` (Q41 :51) |
| YOL-D71 | No budget module in year 1; management screens = revenue/collection split, cash risk, process exceptions | :127 (Q42 :52) |
| YOL-D70 | 4 proactive alert families, thresholds in Settings | :126 |
| FNS-D130/131 | One verified bank transaction ID across all finance channels (dedup); CSV/Excel/MT940 kept; future bank-API readers use the same contract | `…11-28_FORM_BANKA_ZAMANLI_AI.md:9-10` |
| FNS-D132 | Monthly **intercompany reconciliation**: balances side by side, differing documents, both accounting owners mark "reconciled" (audited) | `…12-02_KAPANIS_SORULARI.md:144` |
| FNS-D133 | **Simple consolidation** (management report, not IFRS): 3 companies in TL, FX at document-date TCMB rate, intercompany eliminated | :145 |
| FNS-D135 | **13-week cash plan after first go-live, behind a flag**: open AR/AP due dates, cheques/notes, loan instalments; minimum buffer per company set by GM in Settings; a week below buffer raises a warning. OPEN-011 closure is a human gate | :147; DEC-FIN-013 (30 days daily, then weekly) KARAR_SICILI.md:119; OPEN-011 ACIK_KARARLAR.md:39 |
| FNS-D137 | "Goods received not invoiced" valued report; accrual in Mikro | :149 |
| FNS-D147/148 | Customer cheque endorsement is a single record; issued cheques listed by due date; **the cash plan sees the due date** | `…12-03_YOL_D72_CEK_BIRIM.md:32-33` |
| FNS-D157 | One net balance per currency for a party that is both customer and supplier; approved offset | `…12-08_…EK2.md:117` |
| FNS-D158-D164 | FX difference: realised + unrealised computed in ERP (D158); cross-currency collection (D159); TCMB selling rate everywhere (D160); **month-end automatic valuation report + on-demand view** (D161); FX invoice candidate list, invoice issued in Mikro (D162); informational TL total (D163); rounding (D164). Accountant confirmation pending on rate type + VAT (Limits :148-151) | `…EK2.md:118-133` |
| KLN-D10 | System creates the draft journal; accounting user approves | `…11-07_MUHASEBE_FISI_VE_RECOVERY.md:73` |
| KLN-D12 | Withholding sale: 391 = VAT − withholding | :75 |
| DEC-PRDCT-009 | **Energy, labour, overhead, detailed cost and profitability deferred** to a later cost study; raw events collected now | KARAR_SICILI.md:106; OPEN-008 ACIK_KARARLAR.md:36 |
| SAT-D450 | **No surcharge/index field** (no index-linked price) | `…11-22_YOL_HARITASI.md:40` |
| ERTELENEN_KAPSAM | Deferred modules: HR/payroll, maintenance/CMMS, advanced quality/CAPA, fixed assets, CRM, **project and detailed cost management**, legal/compliance, OHS. Keeps CostCenterId/ProjectId extension points | `docs/decisions/ERTELENEN_KAPSAM.md:5-20` (there is no `docs/delivery/ERTELENEN_KAPSAM*`) |

Implementation in progress: FX-A net balance + TL total (#1248, in train tren-3); **FX-B unrealised FX / valuation report** (#1250, in train tren-4); FX-C realised FX record (#1263, open PR).

### Capability matrix

| Capability | Verdict | Evidence |
|---|---|---|
| Cash-flow analysis / 13-week cash plan | **Decided, deferred**: after first go-live, flag (FNS-D135). Buffer/source-priority policy open (OPEN-011). No code (`CashPlan`/forecast grep empty). YOL-D71 "cash risk" on management screens is in scope via İP-21 | `…KAPANIS_SORULARI.md:147`, KAPANIS_PLANI_v1.md:21,78, ACIK_KARARLAR.md:39; DALGA_PLANI_v2.md:162-164 (Wave 6 old numbering) |
| Party (cari) reconciliation, external customers / reconciliation letter | **Undecided**. Only the gap analysis lists "e-mutabakat / mutabakat mektubu" P2 (`ERP_BOSLUK_ANALIZI_v1.md:67`); BA-BS was abolished (:110). Party ledger/statement exists (`/api/v1/finance/party-ledger`). Intercompany reconciliation **decided** (FNS-D132 → İP-16, BEKLIYOR) | `…KAPANIS_SORULARI.md:144` |
| Bank reconciliation | **Decided + built**: WP12 import/matching endpoints in main (`FinanceEndpoints.BankStatements.cs:16-17`), FNS-D130/131 verified-ID dedup. Real bank formats/API readers wait for a bank choice. Finance↔Mikro/bank difference control (F-16) via İP-08/İP-17 | DALGA_PLANI_v2.md:60 (1.13) |
| Customer profitability | **Deferred / unscheduled**. Line margin exists (SAT-S12 golden, `margin-explanation` endpoint; YOL-D70 low-margin alert). "Pocket margin + customer profitability curve" was Wave 4 in DALGA_PLANI_v2.md:139-149, but YOL-D63 re-sequenced waves and no longer names profitability. DEC-PRDCT-009 defers detailed profitability | SAT_S12_SATIS_MARJI_FORMUL_GOLDEN_V1.md; SalesEndpoints.cs:1828 |
| Product profitability | **Deferred** (DEC-PRDCT-009; depends on wave-3 cost allocation YOL-D63). No decision or code | KARAR_SICILI.md:106 |
| Cost variance | **Partly in scope/built**: manufacturing cost differences prepare/approve (`AccountingEndpoints.CostDifferences.cs:19`), production cost + explanation, purchase invoice variances (AI tool `purchasing.invoice-variances.v1`), late-invoice cost difference to COGS (SAT-D413/D419). Management cost-variance analysis/report: undecided | — |
| HRC (hot-rolled coil) cost analysis | **Undecided / partly excluded**. HRC is only a product family (Q56). Index-linked price explicitly rejected (SAT-D450). Gap-analysis idea "HRC/LME index band" (`ERP_BOSLUK_ANALIZI_v1.md:138`) not adopted | `…KAPANIS_SORULARI.md:66` |
| Collection performance | **Partly**: party aging report built (YOL-D30, `party-aging`); overdue/risk alert family decided (YOL-D70); management "revenue/collection split" in scope (YOL-D71/İP-21). "Collection priority" was in old Wave 6. Master §7.12 lists "collection performance" as a report goal. No DSO/KPI definition decided | master :553; DALGA_PLANI_v2.md:164 |
| Management income statement (P&L) | **Undecided**. Official books in Mikro (YOL-D3). ERP has a trial balance (`AccountingEndpoints.cs:281`) and auditor pack. No ERP management P&L decision. Budget excluded year 1 (YOL-D71) | — |
| Management financial reports (general) | **Partly decided**: simple consolidation (FNS-D133), FX valuation report (FNS-D161), GRNI report (FNS-D137), management views (YOL-D71). EK-26 F-01 "overdue receivables" KPI spec, not activated | see above |
| Working capital | **Undecided**: no mention in decisions or plans (grep `işletme sermayesi|working capital|DSO|DPO` empty) | — |

---

## 5. Mobile

| Source | Content | Status |
|---|---|---|
| DEC-TEC-010 | Targets Windows, macOS, **iPhone, Android, iPad/tablet**, handheld terminal, kiosk/weighbridge; Chrome/Edge/Safari/Firefox. Needs device-level field acceptance | KILITLI, `KARAR_SICILI.md:149` |
| Master §5.5 / :60 | Desktop for dense work, tablet for field checks, **mobile = cards/lists, barcode, photo, qty/kg, approval and task flow**; mobile does not shrink desktop tables | `GOYMEN_ERP_MASTER_RAPOR_V3.md:60,184-188`; PWA :745,761,791; Phase 5 "mobile field maturity" :894 |
| UI_DESIGN_SYSTEM §9 | Breakpoints; real task flows accepted on mobile | :106-113 |
| Login (Q54) | Users connect over VPN and log in from web **and mobile browser** with password; MFA later (OPEN-013) | `…KAPANIS_SORULARI.md:64,175` |
| Handheld PWA | Rack/bin + handheld terminal (offline queue) in old Wave 5 "warehouse" | `DALGA_PLANI_v2.md:151-153`; `ERP_FIKIR_HAVUZU_v1.md:152`; `ERP_BOSLUK_ANALIZI_v1.md:97,125,184` (G8: "Yes, Wave 5; hardware choice is Sinan's") |
| Prototypes | Mobile finance overview / collection-risk images: `docs/ui/assets/original/finance-v3-preview/25-mobil-finans-genel-bakis.png`, `26-mobil-tahsilat-risk.png`, `finance-v4-preview/08-mobil-genel-bakis.png` (ASSET_MANIFEST.csv:93,94,102) | reference only, not locked |

**No decision or İP for a mobile management screen.** Not in KAPANIS_PLANI. Mobile management today = responsive web over VPN.

---

## 6. Reporting module catalogue and planned management reports

`src/backend/Modules/Reporting/GoymenERP.Modules.Reporting.Domain/ReportingCatalogV1.cs` (WP14, "closed report catalogue", :49-98). The reporting module **stores no numbers and reads no other module's tables**; it uses owner ports via host adapters (`Modules/Reporting/README.md:5-7`).

| Report id | Owner | Permissions | Source port | Decision |
|---|---|---|---|---|
| `stock-aging` (:57) | Inventory | inventory.labels.read + balances.read | IInventoryStockAgingReadPortV1 | YOL-D39 |
| `otif` (:58) | Sales × Logistics | sales.reports.read | ISalesOrderPromiseReadPortV1 × ISalesInvoiceableShipmentReadPortV1 | YOL-D29 |
| `recall` (:59) | Inventory | same as stock-aging | IInventoryLabelTraceV1 | YOL-D4(b) |
| `intercompany` (:60) | Counterparty × Finance | reporting.intercompany.read + open items | ICounterpartyGroupCompanyLinkReadPortV1 × IFinanceOpenItemReadServiceV1 | YOL-D31, YOL-D6 |
| `party-aging` (:61) | Finance | finance.open-items.read + amount.read | IFinanceOpenItemReadServiceV1 | YOL-D30, YOL-D45 |

Plus: CSV/XLSX export with audit record (max 5000 rows per page), auditor package ZIP (YOL-D13), personal saved views (README :35-60). Permissions are registered but granted to nobody (:56-60). Frontend: `src/frontend/goymen-erp-web/src/reporting/` (ReportCenterPage, ReportRunPage, AuditorPackagePage).

Module-owned reports outside the catalogue:
- Sales `open-orders` (API-41, KPI No 124), `lost-opportunities`, `price-variance` (NoSource) — `SalesReportContractsV1.cs:13-20`
- Manufacturing `reports/output-above-input-closures` (`ManufacturingEndpoints.cs:1137`)
- Accounting `trial-balance` (`AccountingEndpoints.cs:281`)
- Finance `party-ledger`, bank statement matches
- FX valuation report (FX-B, in train)

**Planned management reports (not built):**
- İP-21 management views: revenue/collection, cash risk (YOL-D71), Reports menu group, alert families.
- FNS-D133 simple consolidation and FNS-D132 group reconciliation (İP-16).
- FNS-D137 GRNI report (İP-14/İP-17).
- İP-08 daily trial-balance↔sub-ledger difference report.
- FNS-D161 month-end FX valuation (in progress).
- FNS-D162 FX invoice candidate list.
- FNS-D135 13-week cash plan (after go-live).
- EK-26 KPIs (spec, not activated).
- Master R-03 "Finance / Party / Profitability / Cash" (catalogue entry only, :1453).
- Auditor pack sections `cost` and `document-trail` are "not-connected" (README :43-45).

---

## 7. Lanes and process (brief)

- **Sources of truth:** KARAR_SICILI > master v3 > spec/ADR. Dated `SINAN_KARARLARI_*` count as the latest user decisions (AGENTS.md). Open policy is never locked by guess; it is marked `OPEN-*`/`NEEDS-SINAN`. Since 16 Nov, NEEDS-SINAN and merge receipts go to **Issue #1189** (AGENTS.md:14-20).
- **K-classes:** K3 = migration/constraint, money/formula/tolerance, permission/role, cross-module contract, `.github/**`, production activation. K3 needs **two independent exact-head reviews**; K1/K2 need one counter-agent review + fresh CI (AGENTS.md:72-80).
- **Human gates (unchanged):** deployment, environment, secret, workflow enablement, grant/role/Critical, production activation, `OPEN-*` closure (AGENTS.md:51-53).
- **GOV-D8 (14 Nov):** work PRs go into a `claude/tren-<n>` branch after review + local quick checks. Full CI and the main-freshness check run once on the train → main head (`SINAN_KARARLARI_2026-11-14_TREN_GOV_D8.md:47`; AGENTS.md:175-177). Live now: tren-3 → main PR #1257 (10 work PRs), tren-4 and tren-5 accumulating. Per-PR CI runs are cancelled.
- **GOV-D9 (14 Nov):** code first; tests are written but not run per PR; pins/OpenAPI/recovery/full tests/CI/reviews happen at the train head; only a green, reviewed tree enters main (`…KOD_ONCE_GOV_D9.md:33`).
- **GOV-D7:** a mechanical main merge (remerge-diff empty, generator output only) needs no separate DELTA-OK.
- **KAPANIS_PLANI tracking:** each İP status moves BEKLIYOR → TASARIM → KODDA → PR → MAIN → KABUL. Every PR names its İP and traceability rows, and §7 is updated after merge (KAPANIS_PLANI_v1.md:7-11).
- **Feature flag rule (YOL-D58):** features not needed on day 1 ship behind company/role flags and open after acceptance (`…KAPANIS_SORULARI.md:114`).
- **Key dates:** prova 18 Dec (FNS-D154 mention), target go-live 1 Jan 2027 (AI-D63 "1 Ocak takvimi"), AI provider comparison Feb 2027 (AI-D62), fixed-asset bulk entry Jan 2027 (FNS-D154).

---

## 8. Overlap guide for the new proposals

| Proposal | Already planned or decided | Gap a new plan may fill | Constraints |
|---|---|---|---|
| Premium Glass design system | DS-01…DS-11, UX-03/05 (tokens, controls, page skeleton, StatusChip, DataTable, typography, density) | Visual direction / theme only | UI_DESIGN_SYSTEM.md:8,31 explicitly reject decorative/gradient/heavy-shadow styling, so this needs a new UI decision. DS-10 ties regression to LOCKED_VISUAL refs |
| Data Intelligence dashboards / KPI services | EK-26 KPI v1 (6 KPIs, FormulaId, not activated); KLN-D127 home work cards (counts ≠ KPIs); İP-21 management views (YOL-D71); YOL-D70 alerts; WP10 exception home; reporting catalogue | KPI calculator service with FormulaId; D-03/D-04/F-01/M-01 screens; KPI activation decision | Server-side owner ports only; no mock KPI (DEC-GOV-007, ERP-000K §11); permission-filtered counts; KPI activation is separate |
| AI sidebar / command centre | AI-5 panel (built), Ctrl+K palette (YOL-D4 d), AI-20 gateway admin, AI-01 AI Merkezi (planned, not built), AI-D15 assistant/memory (built) | A unified AI-01 hub (daily summary, cards, feedback) | AI off in production; cloud AI cannot get amounts or names (AI-D64); provider comparison Feb 2027 (AI-D62) |
| Mobile management screen | DEC-TEC-010 devices; master mobile principles; responsive breakpoints; prototypes `mobil-finans-genel-bakis` | Everything: no decision, İP or code for a mobile management view | VPN + browser login (Q54); real task-flow acceptance on mobile |
| Management reports | Reporting WP14 (5 reports), FNS-D133 consolidation, FNS-D132, FNS-D137, FNS-D161 FX valuation, İP-08 daily diff, FNS-D135 cash plan (deferred) | P&L, working capital, customer/product profitability, collection performance KPIs (all undecided or deferred) | YOL-D3 (official books in Mikro), DEC-PRDCT-009 (profitability deferred), YOL-D71 (no budget year 1), SAT-D450 (no index) |
| AI knowledge | AI-12 / WP-A4 built (decision index, release knowledge, group-wide approval AI-D46, `decisions.lookup.v1`); AI-28 knowledge graph deferred (Y-D) | Knowledge-graph/event memory (needs a separate decision per Y-D) | Index must be regenerated on every new decision (`tools/generate_ai_decision_index.py`; memory note); masking of person names (AI-D36/D44) |
