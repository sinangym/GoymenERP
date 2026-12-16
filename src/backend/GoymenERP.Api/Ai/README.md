# AI runtime and gateway (`ai-gateway.v1`)

Sources: AI-D3/AI-D4 (data never leaves above its class), AI-D22 (lean core), AI-D24 (task × data class model table,
document/e-mail text only on a company-internal model), AI-D30 (budget ends → work stops), AI-D34 (a/b/c/d), DALGA_PLANI_v2
A.1, WORK_AI_TAMAMLAMA_PLANI_v1 WP-A1.

**Off by default.** `Ai:Enabled=false`; the shipped provider kind is `Fake`, which the runtime never admits in Production.
No external or company-internal model is wired: provider and contract, key, KVKK confirmation, monthly budget, hardware
(OPEN-014) and production activation (AI-D6) are human gates. Every feature switch is off until a Settings version turns it
on.

## AI-D78 external boundary (14 December 2026)

`SINAN_KARARLARI_2026-12-14_AI_DIJITAL_EKIP` AI-D78: no personal data leaves. Before any external call the request is
masked inside the company by `AiPersonalDataMaskingSessionV1` (BuildingBlocks): person names (company lists + name
shapes), phone, e-mail, national id, IBAN, address lines, sole-proprietor titles and a person's tax number become tokens;
every counterparty title becomes `CARI-n`, decoded only on the server. Amounts, quantities, products, units, dates and
ratios go as they are; the administrator's content-type switches (`AiEgressContentSwitchesV1`) come open and can close
a type (S10, S12). Every external call goes through `AiExternalEgressGateV1`, the single last gate in front of
`IAiExternalTransportV1`: a body without a masking clearance, with residual personal data in any decoded string, or with
an image the local inspector did not clear is refused (fail-closed). Until the owner read ports for the company lists
and a local image inspector exist, the registered sources answer unavailable, so no free text and no image leaves.
A document photo is governed by the image switch and the image inspector only: closing amount, product, quantity or any
other text type does not hold it back (Sinan's answer on Issue #1189, P2-2). A value the external reader returns that
still holds a token shape after server-side restoring (a token the session never issued) is never used.
The gateway's cloud placement rules below are unchanged by this slice.

Limits to keep in mind (review notes): masking is dictionary-based for titles — a legal-person title that is not in the
company's counterparty list is not coded. When the administrator closes a content type, its values are masked wherever
they can be recognized (currency sign, percent sign, the type's own word next to a number, unit words, product codes,
dates) and the rest of the text leaves (Sinan's answer on Issue #1189); closing free text keeps every text in. A
closed date takes the clock time or time range written right after it ("15.01.2027 08.30 14.45" becomes one value), so
a time left beside a masked date never reads as part of a number; a time followed by a currency or unit word stays (it
is an amount or a quantity). A time-shaped amount before a word that is not in the unit list is masked with the date
(more masking, the safe direction). The number check does not read a date written with a month name as a date, so a
year and a time or value after it ("28 Şubat 2027 08.30") are masked as a number also with the date open when together
they reach the number length (more masking,
the safe direction). Where the number check has already masked the run (a time range glued with a
hyphen, a repeated time), the digits go inside that token instead, with the date open as well. An
amount counts as signed with a currency symbol, code or word before or after it ("TL 1.250", "500 dolar", "5 bin TL"),
and the type word may stand before or after the number. An address line is recognized by its markers, including a door
number written without a colon right after a road word ("Ankara Yolu No 45"); after a document word ("Sipariş No 45")
it is a document number. A door number written only as "Numara 45" is not recognized (residual risk, S10/S12); "Kapı No" counts as an
address only after a road word. Number runs follow one ordered rule table (`AiPersonalDataPatternsV1.IsBenignRun`; the first matching rule wins):

| # | The run leaves as it is when | Otherwise |
|---|---|---|
| A | (Sinan, Issue #1189 7731948908, P2-1 option A) three or more formatted amounts (thousands dots and/or a decimal part) followed by a unit or currency word, whatever the length ("12,50 13,40 14,30 TL", "1.250 2.500 3.750 adet") | — |
| H | (hard invariant) it has fewer than ten digits, or it is dated values: at least one 2000–2099 calendar date and otherwise nothing ("Vadeler 15.01.2027 15.02.2027"), one group of fewer than seven digits ("15.01.2027 12500 adet"), or formatted amounts followed by a unit or currency word, below ten digits together ("15.01.2027 1.250.000,00 TL", "15.01.2027 1.250 2.500 adet") or three or more of them (rule A's list) | a number, whatever the date, clock, unit, currency or list context; rules 0–7 apply only below ten digits |
| 0 | it is one count, ", " and one amount, below ten digits ("KUTU-40, 1.250,50 TL") | judged whole |
| 1 | it has fewer than seven digits, or is a single amount or date | — |
| 2 | — | seven consecutive plain digits, a plain group led by zero or an unformatted group make it a number |
| 3 | formatted groups only: below seven digits; three or more comma-decimal prices below ten digits; two or more formatted amounts followed by a unit or currency word ("1.250 2.500 adet", "12,5 13,4 kg") | a number |
| 4 | a calendar date and one count of at most four digits (five when a unit follows) | — |
| 5 | — | (subsumed by H) |
| 6 | one short count (three digits at most) written last, after a date or an amount | — |
| 7 | plain and formatted digits together stay below seven | a number |

A date counts as a date only with a valid day and month; from ten digits on, only a four-digit year in 2000–2099 counts
(so "16.01.27 1250 adet" is masked while "15.01.2027 1250 adet" goes). A clock time ("08.30", "08:30") is exempt only once, right
after a calendar date; any other clock-shaped group counts like an amount. A unit word already masked as a closed value still counts as the unit after a list. Two formatted amounts followed by a unit or currency word go only below ten digits (rule 3: "Miktar 1.250 2.500
adet" goes, "Tutarlar 1.250,00 2.400,00 TL" is masked). Conscious losses (masked although they may be legitimate):
lists of ten or more digits without a unit or currency word, or with only two values ("1.250,00 2.400,00 3.150,00",
"Tutarlar 1.250,00 2.400,00 TL"), two clock times without a date ("Vardiya 08.30 17.30"), a date with a two-digit year next to a
four-digit count ("16.01.27 1250 adet"), three plain quantities separated by commas ("1250, 2500, 3750 adet"), a date
range written with a hyphen ("15.01.2027-20.01.2027"), a date next to an amount of seven or more digits without a unit
or currency word ("15.01.2027 1.250.000"), two clock times without a date ("Vardiya 08:30-17:30", "08:30 17:30 arası"),
digit groups joined by other punctuation reaching seven digits: calculation lines without a unit ("1.250 + 2.500 =
3.750", "12 * 1.250 = 15.000", "2*1.250,00=2.500,00 TL"), dimensions ("Ölçü 1200*800*150 mm", "Ölçü 120*80*60 cm"),
a clock time with seconds or a clock range after a date ("15.01.2027 08:30:00", "15.01.2027 08:30-17:30 arası"),
values joined by an arrow, a comparison or another sign ("Sipariş 4512 → 1.250 adet", "Fiyat 12.500 → 13.750",
"Stok 1.250 < 2.500", "Fırın 180° 1.250 adet", "15.01.2027 08:30 → 16.01.2027 17:00", "12,50 € * 2 = 25,00 €"),
"Sipariş [4512] 1.250 adet" (masked as "[[[numara:1]] adet": the opening bracket stays), two large amounts each with a
leading currency sign ("₺1.250.000 ₺2.400.000"), an amount followed by ", " and a count ("Toplam 1.250.000, 40 adet"),
and document numbers listed with ";", "#" or "|"
("Siparişler 4512; 4513; 4514", "Sipariş #4512 #4513"); a calculation line of three or more formatted amounts ending
with a unit goes under rule A ("1.250 + 2.500 = 3.750 adet"), and document numbers written with digit groups ("SP-2027-0145").
Any Unicode punctuation or symbol between two digit groups (":", ";", "|", "*", "+", "=", "%", "#", "@", quotes, "×",
"°", currency signs, square brackets and the rest of the P and S classes, as well as dashes, dots, slashes and commas)
joins them into one run, also when several signs follow each other ("1.250 € - 2.500 €"). Tokens this session issued
are shielded while runs are masked and taken out before the last check; any other token-shaped text is raw text whose
brackets and digits count. A sign after the last digit is not part of the run, so "Toplam 1.250.000 €" or
"Tutar 1.250.000,00 (KDV dahil)" goes and is never refused. A currency sign right before the last value marks the run
as amounts ("₺1.250 ₺2.400 ₺3.150"); a sign in the middle does not. A masked closed value is a unit for the check (it splits runs like
a unit word and keeps the unit context after a list). A closed-value token written back from an earlier call of the
same session is judged when masking: digit groups around it are judged together when every side is a plain digit
group, and apart otherwise, each with the unit after it ("100 [[kapali-deger:1]] 25.000 TL" goes); apart or not, the
joined run (calendar dates left out) is a number from ten digits on unless it reads as values (Sinan's list, or one
count, short or formatted, and one formatted amount; a short count led by zero does not count). That exception is the
same class as the raw text with the unit word open ("5 adet 321.234.567", "532 adet 1.234.567", "5.321 adet 234.567"),
where the word splits the run: a number deliberately written that way goes in both cases (residual risk, digits split
by a unit). Dates are left out of the joined run also inside a part ("Sevk 15.01.2027 100 [[kapali-deger:1]]
16.01.2027 200" goes). Catching a number split by a written-back unit is the masking side's job alone:
the last check reads the masked closed value as a unit and does not join digits across it. Past the joiner capacity a
written-back closed value is masked as a plain space (digits join, the stricter side). Conscious loss: plain quantities around a written-back unit ("1250
[[kapali-deger:1]] 2500") are masked in the later call. The colon of a two-digit clock time ("08:30") stays a
clock time unless the clock is glued to more digits by another sign. One clock time right after a date belongs to the
date when, with it, one other value or two or more formatted amounts stay below ten digits ("15.01.2027 08:30 100
adet", "15.01.2027 08:30, 1.250 adet"); three or more formatted amounts followed by a unit go as Sinan's list (rule A),
the clock not counted, the same accepted risk. A single formatted amount never starts with a zero unless it is a lone "0" before a decimal part
("0,50"); a number written as three or more amounts that start with "0," still goes under rule A, the same accepted
risk. Residual risk (S10/S12): digits deliberately split by letters (or by token-shaped text that this session did not issue, whose letters split it the same way, or by an e-mail address that takes some of the digits into its own token) stay separate groups (the deliberate-split class Sinan accepted, Issue #1189 comment 7763082413, AI-D99 candidate); a number deliberately written as three or more formatted amounts followed by a
unit or currency word goes (risk accepted by Sinan, Issue #1189 7731948908); a number whose first part reads as a
2000–2099 date followed by a group of fewer than seven digits ("05.06.2023 456"), or by formatted amounts of fewer than ten digits
together and a unit or currency word, is not caught (a date with three or more amounts falls under Sinan's list
decision); below ten digits, a date followed by one clock time goes, and so does a count followed by
", " and one decimal amount (rule 0). The property test (`AiPersonalDataNumberPropertyTests`) fixes every other
grouping of seven sample numbers (two to five groups, forty-five separators (two of them square bracket pairs), comma-decimal and thousands forms, and
the first two groups written as a clock time, eight contexts, with the date before or after the values): 896 088
combinations must be masked or caught, with no
seven-digit stretch of the number left; the 120
combinations in the accepted list or dated-amount form are counted, not asserted (their amount test is written in the
test itself, not copied from the production pattern). A second property test fixes the other side: ordinary amounts
of seven to nine digits with a currency sign, a bracket, a dash or a closing mark after them, and price pairs joined by
signs, are never refused and go unchanged. Identifiers the server writes itself (tool ids, versions, field
names) are declared as structure and are not taken for closed values; personal-data detection still sees them. The dictionary and policy sources are scoped
to the request's server company; a real source must come with a cross-company test.

## Layers

| Layer | Type | Owner | Does |
|---|---|---|---|
| Ask endpoint | `AiAskService` (`POST /api/v1/ai/ask`) | Api | ERP-000J §8 order: actor, server company, `ai.panel.use`, tool allowlist, tool permissions, argument canonicalization, data class, owner READ, fence, Group E security events. Then calls the gateway. |
| Planning | `IAiModelProviderV1.PlanAsync` | Api | Untrusted model output: a list of READ tool calls, re-checked before any tool runs. |
| **Gateway** | `IAiGatewayV1.ComposeAsync` (`Gateway/AiGateway.cs`) | Api | Feature switch → source check → task × data class route → budget reservation → compose → settle → grounding check. |
| Composition | `IAiAnswerComposerV1` | Api | One composer per (provider kind, placement). Only `FakeAiAnswerComposer` (Cloud and OnPremises) exists. |
| Policy + ledger | `ISettingsAiGatewayPolicyProviderV1`, `ISettingsAiBudgetLedgerV1` | Settings | Versioned policy and append-only usage ledger (`src/backend/Modules/Settings/README.md`). |

## Contract for other AI packages (B1–B5, C*)

Call `IAiGatewayV1.ComposeAsync(AiGatewayRequestV1)` (scoped service). Never call a composer directly.

```csharp
var result = await gateway.ComposeAsync(new AiGatewayRequestV1(
    Feature: AiFeatureV1.Summary,              // your package's switch
    TaskKind: AiTaskKindV1.Summarize,          // your column of the model table
    Instruction: instructionText,              // bounded by Ai:MaxQuestionLength
    ContentDataClass: AiDataClassV1.Internal,  // class of the instruction text itself, by content (AI-D34 d)
    Grounding: releasedToolResults,            // AiGroundingItemV1 per READ result you already released
    Caller: new AiGatewayCallerV1(companyId, actorId, correlationId, causationId)));  // server-resolved only
```

Your package owns, **before** the call: authority (permission measured fresh), the owner READ tools, the data class of each
source and the Group E security events. The gateway owns: the switch, the route, the budget, the model call and the check
of the text against the sources. It never runs a tool, never writes a business record, never executes a command (WP-C1
does that under its own approval path) and never receives an authority it could widen.

| Status | Meaning | Caller does |
|---|---|---|
| `Answered` | `Answer.Text` is supported by `Answer.Citations` (`Grounded=true`); for `Chat` an ungrounded reply (`Grounded=false`, no citations). | Show text + citations. |
| `CannotAnswer` | `no_source` (nothing to rest on; no model call, no budget) or `unsupported_by_sources` (the text held a number or citation the sources do not; units still recorded). | Show "cannot answer"; never show model text. |
| `FeatureDisabled` | The switch is off in the policy in force, or no policy is recorded. | Hide/disable the feature. |
| `BudgetExhausted` | The month's ceiling is reached, or no ceiling/reservation is recorded. | Stop; notify (AI-D30). |
| `DataClassRefused` | Effective class above `Ai:MaxDataClass`, no exact task × class route, or a route the fixed rules forbid. | Refuse; record your refusal event. |
| `RuntimeUnavailable` | Runtime off or not ready. | Treat as disabled. |
| `Invalid` | Malformed request (no caller, empty instruction, undefined enum, a source of another tool, `Chat` with grounding, `Converse` outside `Chat`). | Programming error. |
| `Unavailable` | Policy store, ledger or model failed, or the policy version changed between read and reservation. | Retry later. |

### Fixed rules (no Settings version loosens them)

- **Numbers only from tools.** Every number in the text (after `[n]` citation markers are removed) must appear verbatim in a
  cited source — its content, title, version or as-of date. Totals, differences, rounding and reformatting are refused;
  calculators stay in the backend.
- **No source, no answer.** Every feature except `Chat` needs at least one grounding item.
- **Effective data class** = highest of `ContentDataClass` and every source. The route is the exact (task, class) cell.
- **Cloud ≤ Internal.** Confidential and strictly confidential content never goes to a cloud model (no pseudonymization yet).
- **Document and e-mail free text** (`Document`, `Email` features) only on an `OnPremises` route.
- **General chat** (`Chat`): only `TaskKind.Converse`, no grounding (ERP tools closed, AI-D28 b).
- The model sees the deployment name, task, instruction and numbered sources only — no company, actor, session or policy.

### Budget

Before the model call the gateway reserves the version's per-request units in the Settings ledger (refused when the ceiling
would be passed, when the ceiling/reservation is empty, or when the policy version changed); after the call it settles the
provider-reported units (zero on failure). The ledger is append-only; the month is the `Europe/Istanbul` calendar month.

### Management screen (WP-A5, AI-20)

`/ayarlar/yapay-zeka-ag-gecidi` (AY-YZG-01, Settings provider 1.21) on `settings.ai-gateway.manage` reads the policy
(`GET …/ai-gateway`), the month's usage per feature (`GET …/ai-gateway/usage`, counts only from the ledger) and records a
new version (`POST …/ai-gateway/versions`, K3). A version with any feature switched on is refused unless both budget values
are entered — a positive monthly ceiling and a per-request reservation (YOL-D21). Acceptance counts come from an
`IAiAcceptanceCountSourceV1` (`Gateway/AiAcceptanceCountsContractsV1.cs`); none is registered until the WP-C9 learning
record, so the usage answer says `acceptanceMeasured: false` (never zeros). The AI security events (`ai.request.refused`,
`ai.tool.called`, `ai.authz.denied`) are listed read-only through `GET /api/v1/security-events` only with the screen control
`settings.ai-gateway.events.read` (`settings.ai-gateway.manage` + `platform.security-events.read`). Neither name is granted.

### Versioning

`AiGatewayContractV1.Version = "ai-gateway.v1"`. Enum values (`AiFeatureV1`, `AiTaskKindV1`, `AiModelPlacementV1`) are
stored by Settings and never renumbered; a new member takes the next number and needs a Settings check-constraint widening.
A breaking change is a new `…V2` contract beside this one.


## Evaluation runner (WP-A2, `ai-eval-runner.v1`)

`Evaluation/AiEvalRunner` runs the SENTETIK set (`contracts/ai/eval/eval-set-v1.json`) for one candidate, or two for the
YOL-D21 provider comparison. Per item: classify (AI-D44/AI-D42: personal data → Confidential) → an item with personal data
is **withheld** from an external candidate (neither planner nor gateway called) → plan with the candidate's
`IAiModelProviderV1` → run catalog READ tools only when the item grants the permission (out-of-authority items grant none)
→ compose through `IAiGatewayV1` (Panel × Answer) → score source accuracy (citations only to returned sources, expected
sources among the cited content), correct answer, abstention, refusal. A gateway status other than Answered/CannotAnswer
fails the item (a closed feature is not a correct refusal). `AiEvalReportWriter` writes JSON and Turkish Markdown with
identities, verdicts and reason codes only (no question/answer text).

- Candidates: `AiEvalCandidateV1` = name + kind (`Fake` | `External`) + planner + gateway. Only a Fake candidate may plan
  with the expected call as a hint (oracle harness self-check); an external candidate never does. No external candidate
  is wired: provider, contract, key, KVKK and budget are human gates (S5, OPEN-020).
- Tools: `AiEvalFixtureToolRunner` — real `decisions.lookup.v1` over the index; pending shipments from the recorded fixture
  result (the tool itself is pinned against the same fixtures in `LogisticsPendingShipmentsAiToolTests`).
- Scoring has no model judge (ASSUMPTION-AI-EVAL-SCORING-1: identities, summary term coverage ≥ 0.5, marker phrases;
  `AiEvalScoringOptionsV1`). A real provider comparison should add a human-reviewed sample.
- Human review (AI-D47): `AiEvalHumanReviewV1` samples 10 % (rounded up) of each candidate's evaluated answers by SHA-256 of
  seed + item id (reproducible; both compared candidates get the same sample; withheld items never sampled), writes the
  review sheet (`goymen.ai.eval-human-review.v1`; the reviewer fills `humanVerdict` = `dogru`/`yanlis` and an optional
  `note`), and compares the marked copy strictly (header, items, automatic verdicts unchanged; every item marked) into a
  difference report: automatic vs human pass rate on the sample, agreement, difference in points, both disagreement kinds.
- Person names (AI-D44/AI-D49) without the index: `AiEvalPersonNameScreenV1` — host-supplied known names (e.g. Identity's
  user directory), common given name + capitalized surname, honorific (`Bey`/`Hanım`/`Sayın`).
- Run: `GOYMEN_AI_EVAL_REPORT_DIR=<dir> dotnet test tests/GoymenERP.Api.IntegrationTests --filter
  "FullyQualifiedName~AiEvalRunnerTests"` writes `ai-eval-report.json` / `.md`. CI wiring is WP16.

## Open points (NEEDS-SINAN, fail-closed until decided)

- Monthly budget value and its unit (provider billing unit/tokens vs. currency) — S5.
- Pseudonymization for confidential data on cloud models (until then: refused).
- Classification of a free-typed panel question (today: `Internal`).
- Which features and routes to switch on per company (a Settings version, human decision).
