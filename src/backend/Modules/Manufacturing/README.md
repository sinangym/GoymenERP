# Manufacturing (MFG-1 … MFG-5 — independent slices of T15, Dilme/Sarım)

Source of truth: #275 plan v2 §7.3, §13, R3, R6 and `SINAN_KARARLARI_2026-09-18_O1_O8_VE_SON_ASAMA.md` (Ö2, Ö7), read at exact head `a5b8143b`; coordinator decisions of 2026-09-18; the approved GDC kg unit profile (#279, #284) and `Settings.Application.Contracts.V1` for mass verification.

## Current state (2026-11-02)

The slice sections below are kept as written when each slice landed. Where they say a capability is missing, this
table is the current truth (plan: `docs/delivery/URETIM_HAZIRLIK_PLANI_v1.md`):

| Earlier note | Now |
|---|---|
| MFG-5 "No HTTP, permission, host DI or UI" | The host maps 21 endpoints under `/api/v1/manufacturing` (`ManufacturingEndpoints.cs`), nine `manufacturing.*` permissions are registered (U2-a adds `manufacturing.plans.cancel`, granted to no role), and five screens are routed (`/uretim/...`). |
| MFG-5 "No Inventory integration (T15)", "Not here: Inventory movements", "No stock movement" | Input issue, unused-input return and output receipt are staged in Inventory in the same SQL transaction as the fact (`IInventoryManufacturingRealizationParticipantV1`, `ManufacturingRuntime/*Host.cs`). Input allocation is written at plan approval (U3-a, below); output lineage edges are recorded since URT-S20 (below). WIP and process loss stay Manufacturing facts with no stock effect. |
| MFG-4 / MFG-ORD "no Ö7 tolerance", "No tolerance and no write-off" | **U1-b (URT-D5/D6/D7/D23):** close reads the line-scoped tolerance (`ISettingsManufacturingToleranceProviderV1.GetScopedManufacturingToleranceAsync`: the order's work center version → the process version → the reviewed version-0 catalog, fire 5 %, mass balance ± 2 %). Per roll it applies BOTH the BAL-004 fire maximum and the mass-balance difference tolerance (`MassBalanceEngineV1.DifferencePercent`: unexplained × 100 / net issued, signed). Within both → closes; the unexplained difference stays its own category (never reclassified). Outside either → a reason plus `manufacturing.orders.close-exception.approve`. A version without a mass-balance value (published before U1-a) keeps the earlier answers (positive difference → declare a fact, negative → review). `OrderClosureDecisions` stores the source (`Catalog`/`Settings`), version (0 allowed for the catalog), line and mass-balance percent beside the fire maximum. |
| "Every engine parameter without a source yet … answers Unavailable" (AT-061 preview) | **U1-b (URT-D9, DEC-PRDCT-008):** preview, save and plan read take the Settings parameter profile of the plan's line (`ISettingsManufacturingParameterProviderV1`, optional port wired by `AddSettingsModule`; work center version → process version → version-0 catalog) and feed its numeric values to the one calculator under the engines' own names (`PlanCalculationParameters.FromCapturedSnapshots(inputs, profile)`); Product's captured dimensions stay per roll. Approval captures the profile (`manufacturing.PlanParameterSnapshots` + `PlanParameterSnapshotValues`, append-only, in the approval's save and audit) and an approved plan is always calculated from it, never from a newer profile; `PlanViewV1.parameterSnapshot` (additive) shows it. Settings refusals: profile-not-found → no snapshot (values stay unknown and named, e.g. Tube / Profile has no catalog profile); `settings_provider_unavailable` → unknown for preview/save/read but 503 for approval; denied → 403; invalid → 503. The slitting gate takes density, line speed, coil diameters and metre tolerance from the snapshot and thickness/width from Product; it still names `netUsableWidthMm` (plan-entered, not built) and `labelState` (no Inventory read at approval yet), so a slitting plan with a spec is still refused at approval. |
| Not documented below | Process-loss facts (`POST orders/{id}/process-losses`), output product/location references, cut-to-length lines, technical and commercial snapshots on plan inputs. |
| "One approved plan can open more than one order" | **U2-a (URT-D1):** one approved plan opens exactly one order. `ProductionOrder.FromApprovedPlan` refuses a plan that already opened one (`manufacturing_plan_order_exists`, 422); the store rebuilds the plan with the order it opened, and the (company, plan) order index is unique in SQL (a racing writer usually loses on the plan row's version first and gets 409; its retry answers the 422). Migration `AddManufacturingPlanLifecycle` refuses to upgrade (51188) a database where a plan already has two orders. `PlanViewV1.orderId` names the order. |
| MFG-PLAN-EDIT / URT-D2 approval | **U2-a (URT-D2, API-10):** single approval, no "Kontrolde" step. `POST /plans/{id}/rejection` (`manufacturing.plans.approve`, reason 1–256 required): the plan stays a Draft one version on, the rejection is appended (`manufacturing.PlanRejections`, audit `manufacturing.plan.rejected.v1`), and `PlanViewV1.rejections` lists them. Revisions and rejections interleave by the plan version each produced; the store reads both by `PlanVersion ≤ row.Version` (RCSI-safe). **U2-d (URT-D2, "hazırlayan ≠ onaylayan"):** the user who prepared the plan's CURRENT version — its last reviser (`PlanRevisions.RevisedBy`), else the actor who saved it (`Plans.CreatedBy`, new) — can neither approve nor reject it: `422 manufacturing_plan_self_approval`, a rule refusal (not recorded as the key's answer, nothing stored). The approval refuses before Settings or Inventory is read; the domain refuses again at the save. `PlanViewV1.preparedBy` (additive) carries the actor id, never a name. The rejection refuses the preparer before its Settings read too. A plan stored before U2-d and never revised has no preparer and is decided as before (a revised one uses its stored last reviser); a stored decision is never re-checked on rebuild. Migration `AddManufacturingPlanPreparer`; `Down` refuses (`THROW 51190`, forward fix) while a Draft never revised records its preparer — dropping it would let that Draft's creator decide it after a later Up — and otherwise drops the column (an approved or cancelled plan takes no further decision; a revised Draft keeps its preparer on its revision row). Open: the MFG browser suite seed and its in-page journeys still save and approve with one persona (`mfg-recorder`) and need a separate approver persona (seed, the central validator's closed actor/identity lists, and an identity switch in three in-page journeys) before the next `browser:mfg` run; the screen does not yet hide Approve / Reject from the preparer (U2-c). |
| U3-a plan input allocation (URT-D21/D3/D22, API-20/21) | The plan approval allocates every planned input in Inventory (Kalan Modüller B-01, `IInventoryManufacturingPlanAllocationParticipantV1`) in the approval's own SQL transaction (`ManufacturingPlanAllocationHost`, API host): both commit or neither. Each input is allocated at the label version Inventory's label detail holds at approval (URT-D3: another plan's or a sale's allocation of the same label moves it), for exactly the planned kg; a label whose product is no longer the plan's technical snapshot product refuses (`manufacturing_plan_allocation_label_identity_changed`). Manufacturing keeps the allocation identity and the returned label version (`manufacturing.PlanInputAllocations`, append-only); the order's input enters at that version, and its input issue names the allocation (`AllocationId` + `PlanId`) and revalidates the label at the version Inventory holds now. Cancelling an approved plan and closing an order release the remaining allocation in the same transaction (no stock movement). Inventory's refusals pass through unchanged (409 `inventory_manufacturing_allocation_insufficient_free_stock`, `…_owner_mismatch`, `…_parent_label_version_conflict`, …). Customer-owned inputs are allocated as `CustomerOwned` for the plan's commercial party; binding to that customer's specific fason service order is U5-b. No new HTTP endpoint and no new permission: the allocation is part of the approval. The approval, and an input issue from an allocation, now read Inventory's label detail, so the acting user needs `inventory.labels.read`. Migration `AddManufacturingPlanInputAllocations`; `Down` refuses (`THROW 51191`, forward fix) while any allocation row exists. Open: a replayed input issue after the label moved answers Inventory's idempotency conflict instead of its replay; the plan view does not show the allocation state yet (API-14). |
| No plan cancellation | **U2-a (API-11):** `POST /plans/{id}/cancellation` under the new `manufacturing.plans.cancel` (company-wide, not Critical, granted to no role — a human gate), reason 1–256 required. A Draft or an approved plan without an order becomes `Cancelled` (kept, never deleted; cancellation columns on `Plans`, audit `manufacturing.plan.cancelled.v1`); a plan with an order is `manufacturing_plan_has_order`, a cancelled plan again `manufacturing_plan_cancelled`. Order creation touches the plan row, so a cancellation and an order racing on one plan cannot both commit. `GET /plans` without `status` lists active plans only; `status=Cancelled` lists the cancelled ones (`PlanSummaryViewV1.cancelledAtUtc`). No stock allocation exists yet (U3), so nothing is released. |
| No sales order link (SAT-D219, API-16) | **U2-b:** `POST /plans/{id}/sales-order-link` (`manufacturing.plans.write`, no new permission) links a plan to an approved sales order line, moves the link to another line, or removes it (neither id). The line is read from Sales through the host (`IManufacturingSalesOrderLineReferencePortV1`, adapted from Sales's approved-line port; Manufacturing does not reference Sales): `NotApproved` / `NotFound` are 422 (`manufacturing_plan_sales_order_line_not_approved` / `…_not_found`), an unavailable or malformed answer is 503 and nothing is linked. A cancelled plan, a closed order, no change, and a customer-owned input of another party are 422; the link has its own `SalesOrderLinkRevision` (the plan `Version` does not move) and a moved revision is 409 `manufacturing_plan_sales_order_link_changed`. Audit `manufacturing.plan.sales-order-linked.v1`. `PlanViewV1.salesOrderLink` / `salesOrderLinkRevision` (additive). Sales reads the open plans and orders of an order through `IManufacturingSalesOrderSupplyReadPortV1` (supply kind Production; host adapter beside Purchasing's). Migration `AddManufacturingPlanSalesOrderLinks`; `Down` refuses (`THROW 51261`, forward fix) while any plan was ever linked. Open: the plan screen shows the link read-only (no link form yet); `production.order-closed.v1` is not published yet. |
| No termin on the plan (F-010, URT-D29) | **F-010a:** `POST /plans/{id}/due-date` (`manufacturing.plans.write`, no new permission) enters, changes or (with `requestedDueDate: null`) removes the plan's hand-entered termin — a calendar day (`yyyy-MM-dd`, `date` column `RequestedDueDate`). Nothing computes it: no line speed, calendar or capacity (URT-D29; OPEN-007 stays open). It lives on the plan (a reversible detail of URT-D29); the order reads it from its plan. The termin has its own `DueDateRevision` (the plan `Version` does not move); a moved revision is 409 `manufacturing_plan_due_date_changed`; a cancelled plan, a closed order (`manufacturing_plan_due_date_order_closed`) and no change (`manufacturing_plan_due_date_no_change`) are 422. No date rule is applied: whether a past day is refused or a termin is required is not decided (NEEDS-SINAN). Audit `manufacturing.plan.due-date-changed.v1`. `PlanViewV1.requestedDueDate` / `dueDateRevision` (additive). Migration `AddManufacturingPlanDueDate`; `Down` refuses (`THROW 51281`, forward fix) while any plan holds or held a termin. |
| Termin rules (URT-D66) | **URT-S23:** a termin before the Europe/Istanbul business day of the server's clock (`TimeProvider`, never a client date) is 422 `manufacturing_due_date_in_past` on the plan and on the order; a host that cannot resolve the zone answers 503 (no UTC fallback). A plan without a termin is not approved (422 `manufacturing_plan_due_date_required`, checked last in the approval), and an approved plan's termin cannot be removed. The order copies the plan's termin once when it opens (`Orders.DueDate`, `date`; `Orders.DueDateRevision`); `POST /orders/{id}/due-date` changes it on the order alone under the new `manufacturing.orders.write` (company-wide, not Critical; URT-D71 declares it for the same personas as plan editing, granted to no role here — the grant is a human gate) — the plan's termin does not move. A moved order termin revision is 409 `manufacturing_order_due_date_changed`; a closed order (`manufacturing_order_due_date_order_closed`) and no change (`manufacturing_order_due_date_no_change`) are 422. The order's `Version` does not move; a concurrent row write is refused by its row version. `OrderViewV1.dueDate` / `dueDateRevision` / `planDueDate` / `dueDateDiffersFromPlan` (additive); the screen shows "Emir termini plandan farklı". Audit `manufacturing.order.due-date-changed.v1`. Migration `AddManufacturingOrderDueDate`; `Down` refuses (`THROW 51466`, forward fix) while any order holds or held a termin. **URT-F1 (URT-D70):** the plan approval and the order opening also refuse a termin before the business day (422 `manufacturing_due_date_in_past`, 503 without the zone); the user moves the termin forward first. |
| Paint close on the order total (URT-D68, URT-D69) | **URT-F1:** a process without a main roll input (paint, the only one: URT-D69) measures the shortfall tolerance and the fire percent of its close on the order total (`OrderClosureAssessmentV1.OrderTotal`); the URT-D42 (2) approval path stays. The roll-based processes keep the per-coil measurement. A paint close stored under the earlier per-input rule is replayed with `PaintClosureScope.PerInput` (URT-D42 (3)); no data change, no migration. |
| Scrap price correction (URT-D72, URT-D73, URT-D74) | **URT-F1:** `POST /scrap-prices/{year}/{month}/corrections` (`manufacturing.scrap-prices.write`, the URT-D57 permission; body `expectedVersion`, `tlPerKg`, `reason` 1–256) adds the month's next version with its reason; the old version stays, the latest is effective (list and cost reader) and each version is audited (`manufacturing.scrap-price.corrected.v1`). A month without a price is 404, a stale version 409 `manufacturing_version_conflict`, the same price 422 `manufacturing_scrap_price_unchanged`. A month after the Europe/Istanbul business day is 422 `manufacturing_scrap_price_future_month` on the entry and on the correction (URT-D73). The price stays above zero (URT-D74). An unfinalised cost reads the effective price when computed; no finalised cost snapshot reads this store yet, so URT-D72 (4) needs no recomputation guard here. Migration `AddManufacturingMonthlyScrapPriceVersions` (after `AddManufacturingOrderDueDate`): `Version` (existing rows become version 1), `Reason`, `CK_MonthlyScrapPrices_Version` and the unique (company, year, month, version) index; `Down` refuses (`THROW 51627`, forward fix) while any correction is stored. |
| Output label lineage (F-008, URT-D62, URT-D63) | **URT-S20:** a declared output records one edge per input label in `manufacturing.OutputLineageEdges` (company, order, output fact, input label, output label, Inventory genealogy transformation id, consumed kg, calculator version), in the output host's own SQL transaction (audit `manufacturing.output.lineage.recorded.v1`). The inputs and their kg are exactly the genealogy inputs Inventory answers for the output label (`InventoryManufacturingOutputResultV2.GenealogyInputs`, the net-issued kg per label at the declaration); Manufacturing never writes Inventory's label tables. The share of each input is not stored: the one calculator (`ProductionLineageShareCalculatorV1`, consumed kg / total, unrounded, ordered by input label id) answers it at write (validation) and at read. `IManufacturingLabelLineageReadPortV1` reads backward by output label and forward by input label (at most 500 outputs) under the server-resolved company only. A replay writes nothing; a different edge set for the same output is refused (`manufacturing_fact_id_conflict`); an unreadable one makes the output incomplete. Outputs declared before this slice have no edges (no backfill). No HTTP endpoint and no new permission (KLN-D44). Migration `AddManufacturingOutputLineageEdges`: its Down refuses with `THROW 51543` while any edge is stored (forward fix). **URT-S21:** the output label has its own code, independent of every input label: the declaration's optional `labelCode`, trimmed, wins; omitted, the host gives the next number of the company's Ayarlar output label format (exactly one `{n}`, at most 32 characters; read through `IManufacturingOutputLabelCodePolicyReadPortV1`, no default format: without one an output with no entered code is refused `manufacturing_output_label_code_required`, 422). A number is one past the largest number ever given in the company, never reused; a candidate already taken is skipped (at most 999 attempts, then `manufacturing_output_label_code_conflict`, 409), a taken entered code is refused with the same 409 and is never renamed. The code is stored in `manufacturing.OutputLabelCodes` (one per output, unique per company; source entered/generated, number, format; audit `manufacturing.output.label-code.recorded.v1`) in the output transaction before Inventory opens the label with it. The input label number never enters the output label code or its print data; the inputs stay the lineage edges above. An optional `IManufacturingLabelCodeRegisterReadPortV1` (Inventory's registered label codes) is requested from the Inventory owner; until it is registered Inventory's output staging is the final guard for a code it already holds. Migration `AddManufacturingOutputLabelCodes`: its Down refuses with `THROW 51731` while any code is stored (forward fix). Whether an operator may still enter a code while an Ayarlar format exists is open (`ASSUMPTION-URT-S21-1`: allowed, as KLN-D41). |
| Output declarations are never corrected (F-009 D2, URT-D28, URT-D30, R6) | **D2 (domain + store, no endpoint):** an output declaration may name its plan output line (`PlanOutputLineReference`: a slit line by its 1-based position, a cut line by its id, or the class line; non-good classes, and a good product of a plan without output lines, bind to their class line — ASSUMPTION-URT-F009-1, reversible). `ProductionOrder.ReverseOutput` records an output reversal as its own fact linked to the declaration (`manufacturing.OutputReversals`, append-only, FK to the output fact, audit `manufacturing.output.reversed.v1`; reason 1–256 required, single line); the declared fact is never edited. The net output of a declaration (declared − its reversals) never goes below zero; the mass balance, the close check and the good-output remaining target use net values. A closed order refuses (`manufacturing_order_closed`); a declaration stored without a line ("satırsız") refuses its reversal fail-closed (`manufacturing_output_line_missing`). `DeclareOutputAsync` still accepts no line until the D3 command makes it required; `ReverseOutputAsync` and the line-bound `DeclareOutputAsync` overload are on the concrete `ManufacturingStore` only. Migration `AddManufacturingOutputReversals`; `Down` refuses (`THROW 51284`, forward fix) while a reversal or a line-bound declaration exists. Open: the HTTP command, its permission and the line-bound correction limits (D3/D4, URT-D31). |
| Order cancel and plan re-approval (F-009 D5, URT-D33/D34/D35) | **URT-S4:** `POST /orders/{orderId}/cancellation` (`manufacturing.orders.cancel`, registered, not granted; body `expectedVersion`, `reason`) cancels an open order with no net effect left (every output reversed, every issued kg returned); the order stays as `Cancelled` (status 3) with its cancel trace, and its plan is released (Inventory allocation release, reason `OrderCancelled`). `POST /plans/{planId}/reapproval` re-approves the released plan (one `manufacturing.PlanReapprovals` row per re-approval; the allocation key now carries the plan version). Migration `AddManufacturingOrderCancellation`: `Down` refuses (`THROW 51870`, forward fix) while a cancelled order, a re-approval or a second allocation generation of a plan exists. |
| Customer-goods plan bound to no fason order (URT-D16, URT-D22, SAT-D175, API-36) | **U5-b1:** a plan with a customer-owned input (an input carrying a commercial context) is linked only to a line of that customer's subcontract service order ("gelen fason"; Sinan karar 5, #66: incoming only). The link command asks Sales through the host (`IManufacturingSubcontractServiceOrderPortV1`, adapted from Sales's `sales.subcontract-service-order.v1` port): the order must be open, its current revision approved, its basis usable (current revision accepted or acceptance not required, or the revision the customer last accepted after a rejection, SAT-D115), the party and the company account the plan's customer, and the line a basis line. A normal order, an unknown order, another customer or a line outside the basis is 422 `manufacturing_plan_customer_goods_require_subcontract_order`; an unreadable or malformed answer, or no composed port, is 503 and nothing is linked. A plan without customer goods links as before (it may also link to a subcontract order). Sales's customer-change guard (SAT-D175) reads `IManufacturingSalesOrderBindingReadPortV1` through the host: a linked plan that is not cancelled binds the order (Bound), none is NotBound; a failure is Unreadable. On the Sales side a Bound answer locks the fason order's customer (422 `sales_subcontract_customer_locked`) while the same link is the order's Production linked supply (`ISalesOrderLinkedSupplyReadPortV1`, U2-b, SAT-D219), which Sales reads before cancelling or force-closing the order. Customer goods are allocated only through a plan's approval (U3-a), so the plan answer covers the allocations too. ASSUMPTION-URT-FASON-1 (referee: Issue #66 6829642963, pre-production only): a plan without customer goods may link to a subcontract order (reference only, no money or stock effect, reversible). No new endpoint, permission or migration. Open (U5-b2): the approval re-check of the subcontract order (a revision can add a customer input to a plan already linked to a normal order). |
| Slitting gate: `netUsableWidthMm`, line speed, `labelState` unknown | **U2-a:** the slitting spec takes an optional plan-entered `netUsableWidthMm` (Ö2 mm; save, preview, view; a slitting plan is still not revised) that cannot exceed any planned coil's captured Product width (`manufacturing_plan_net_width_exceeds_parent`). Slitting and Tube / Profile plans take an optional `lineSpeedMetresPerMinute` (URT-D9; save, revision, preview, view, history) that wins over the profile for that plan and is captured at approval with value source `Plan` (`PlanParameterSnapshotValues.ValueSource`; no snapshot exists when Settings has no profile of the process, e.g. Tube / Profile — the plan's own value is then the immutable plan content). At approval a plan with a spec reads each roll's current label through the existing Inventory parent-roll ports (Inventory unchanged): usable = still offered for production and unblocked kg ≥ planned kg; otherwise `manufacturing_plan_label_not_usable`; a moved label is Inventory's 409 `inventory_label_version_conflict` (the slitting plan must then be cancelled and re-planned). Approving a Slitting plan therefore also needs `inventory.labels.read` + `inventory.balances.read` company-wide; the shell's approve control does not require them (other processes approve without), so an approver without them gets 403 on a Slitting plan only. |
| Tube / Profile, Paint, Cold Rolling plans carry no process values (API-12) | **U2-b1 (URT-D25, D26, D27):** save, revision, preview, view and history take an optional `processSpec`: Tube / Profile `packageCount`, `piecesPerPackage`, `pieceLengthMm`, `unitKg`; Paint `packageCount`, `piecesPerPackage`, `pieceLengthMm` (the engine's profile length), `perimeterMm`, `paintDescription` (paint type / supplier, required on a Paint spec) and an optional `paintColorCode`; Cold Rolling `targetThicknessMm` (single pass). A value of another process is `manufacturing_request_invalid` (field `processSpec`) and SQL checks hold the same rule (`CK_Plans_ProcessSpecProcess`, `CK_*_ProcessSpecValues`). The engines read the numbers like the line speed: the plan's value wins over the profile, and an absent one stays named missing (fail-closed). At approval each number is captured with value source `Plan` when Settings has a profile of the process (the replaced value keeps the profile's unit). The package standard, the paint product and a default color would come from Product / Settings; until those modules start they are entered by hand on the plan (ertelendi: Ürün başlayınca). Migration `AddManufacturingPlanProcessSpecs`; `Down` refuses (51189) while any process value or plan-sourced snapshot value other than the line speed exists. |
| Who reads production reports (`manufacturing.reports.read`, URT-D90) | **URT-SC34:** URT-D90 (SINAN-CEVAP 34.16) declares the personas of `manufacturing.reports.read` — Üretim Müdürü, Üretim Planlama and Genel Müdür, company-wide. The declaration is written on the name in `ErpPermissions`; it is a persona distribution, not a grant: no role and no user receives the name in code or seed (`ManufacturingReportsPermissionRegistrationTests`), the grant is a human gate, and the name stays not Critical. The persona/grant card (`docs/security/PERSONA_GRANT_MATRISI_KARTI_v0.md`) is owned outside this module; its row is requested from the card owner. |
| Termin safety margin (URT-D89, URT-D91) | **URT-SC34:** URT-D91 (SINAN-CEVAP 34.24) keeps URT-D89 — the margin is entered per work center (hours/days) in Settings, with audit, persona Üretim Müdürü — and fixes its start: **0**, with no ready value (seed). No shipped seed carries the termin capacity key (`inputCapacityKgPerHour`) or a safety margin, and no Settings migration or approved profile catalog inserts the capacity key (`ManufacturingDueDateSuggestionSeedTests`), so an absent margin is 0 and an absent capacity is "hesaplanamadı". Today's termin suggestion (URT-S10) is unchanged. The Settings record and its use in the suggestion land in their own slices (Settings: KIM-SC33-b; calculator: URT-SC33). Whether a separate company-wide buffer exists is `NEEDS-SINAN` (URT-D91 limits). |

## What is here

### Domain (`GoymenERP.Modules.Manufacturing.Domain`)

- `ProductionPlan` — parent rolls and planned mass, an optional **declared** target (`InputMass` or `GoodOutputMass`); approval records a decision and consumes nothing.
- `ProductionOrder` — created only from an approved plan, with its own snapshot of the plan's inputs and target.
- **Realization facts**, each with its own id and UTC time (R6), with the totals derived from them:
  - `InputIssue`, `InputReturn`: the same id twice is refused (`manufacturing_input_already_issued`, `manufacturing_return_already_recorded`); a return never exceeds what was issued (`manufacturing_return_exceeds_issued`), nor — F-009 D4 — the input still unconsumed: issued minus returned minus the net output minus the latest WIP reading, on the parent roll for a roll-based process and on the order total for paint (URT-D49), refused with `manufacturing_return_exceeds_unconsumed`; outputs are reversed or the WIP re-measured first. Stored returns replay under the issued bound only.
  - `OutputDeclaration`: bound to an issued parent roll of this order; a class out of good product, second quality, usable remnant, scrap or process loss; the same id twice is refused.
  - `WipMeasurement`: the latest reading is the roll's WIP; a reading that is not strictly later than the latest is refused (`manufacturing_wip_measurement_not_latest`); the same id twice is refused.
- `MassBalance` per parent roll: `issued − returned = Σ outputs + WIP + unexplained`. The unexplained difference keeps its sign and is never folded into any class ("açıklanamayan fark otomatik fire olmaz").
- `Close` (MFG-4; Business #66 [5728619644](https://github.com/sinangym/GoymenERP/issues/66#issuecomment-5728619644), [5730092974](https://github.com/sinangym/GoymenERP/issues/66#issuecomment-5730092974), #299 [5730573197](https://github.com/sinangym/GoymenERP/pull/299#issuecomment-5730573197), on DEC-PRDCT-006/007 and Master v3 §28.9):
  - **every parent roll reconciles on its own**: `issued − returned = good + second quality + usable remnant + scrap + process loss + remaining WIP + unexplained`; rolls never offset each other;
  - refused while ANY roll has a non-zero unexplained difference (`manufacturing_unexplained_difference`; no Ö7 tolerance is approved, none is invented);
  - **remaining WIP does not block the close** when it is explicit, never negative and bound to an issued parent roll of this order, and the roll's unexplained difference is 0. The WIP stays on the closed order as its own position (`BalanceOf(roll).WorkInProgress`): never zeroed, scrapped or turned into good output;
  - WIP is never assumed: with no reading, mass nobody measured or declared stays an unexplained difference and the close is refused; writing WIP down to 0 without declaring or returning the mass does the same; WIP of a roll outside the order or of a roll nothing was issued from cannot be recorded;
  - a closed order takes no new realization (`manufacturing_order_closed`).
  - Real WIP stock/label persistence is proven later in the Inventory integration (T15); this slice proves the domain semantics.
- `RemainingTarget`: only in the basis the plan declared; `Unavailable` otherwise.
- `Kilograms`: non-negative, at most three decimals (Ö2); a fourth decimal is refused (`manufacturing_kilogram_precision_exceeded`), never rounded or cut.
- `CostResult`: R6 status only; every output is `NotCalculated`, an unknown cost has no amount (never 0), and no known cost can be built in this slice.
- **Optimistic concurrency (MFG-3, SİPARİŞ #292 P3-a):** `ProductionPlan` and `ProductionOrder` carry a `Version`. Every mutation (`Approve`; `IssueInput`, `ReturnUnusedInput`, `DeclareOutput`, `RecordWorkInProgress`, `Close`) takes the `expectedVersion` its caller read. A stale one is refused whole with `ManufacturingVersionConflictException` (`manufacturing_version_conflict`, expected and current versions) before any rule runs; a recorded change advances the version by one; a refused rule leaves it unchanged. Same pattern as Purchasing and Logistics.
- Other modules are `Guid` identities only (company, work center, parent roll/label, output label, user).
- **Stable rule codes (MFG-2):** every rule refusal is a `ManufacturingRuleException` whose `Code` is a `ManufacturingRuleCodes` constant, all prefixed `manufacturing_` like the other modules' codes (MFG-1's unprefixed codes were renamed; nothing consumed them). Tests assert the code, not only the type. Caller errors (empty id, undefined enum value, zero or negative mass where a positive one is required) stay `ArgumentException`s.
- **Read-only views (MFG-2, ÜRÜN #280 P3-1):** `PlannedInputs`, `Issues`, `Returns`, `WipMeasurements`, `Outputs`, `ProductionPlan.Inputs` and `MassBalance.OutputsByClass` are read-only wrappers; a cast cannot reach the collections behind them, so the duplicate, roll and closed-order rules cannot be bypassed.

### Application (`GoymenERP.Modules.Manufacturing.Application`, MFG-2)
- `ManufacturingMassVerifier` — verifies a measured mass against the company's kilogram unit profile through `ISettingsPrerequisiteProvider` (Contracts.V1 only; no concrete Settings provider) before a fact is recorded with it:
  - fail-closed: every Settings failure is a refusal with the owner's code kept verbatim (`settings_access_denied`, `settings_provider_unavailable`, `SettingsPrerequisiteCodesV1.UnitProfileNotFound`, `settings_profile_invalid`) — "denied", "unavailable" and "no profile" stay distinct;
  - the unit asked about is always `SettingsUnitIdentitiesV1.Kilogram`; the profile must belong to the server-resolved company the caller passes (`…_profile_company_mismatch`), be a well-formed kilogram profile for that unit (`…_profile_invalid`) and be active on the effective date (`…_profile_not_in_effect`);
  - precision = min(profile scale, Ö2's 3); more decimals are refused (`manufacturing_mass_scale_exceeded`), never rounded; the verifier works on a `decimal`, where trailing zeros are not precision. At the HTTP text boundary the API counts every written decimal, trailing zeros included (see MFG-API "Kilograms");
  - a negative mass is refused (`manufacturing_mass_negative`); a zero mass is a valid reading (WIP), and whether a fact needs a positive mass stays the order's rule;
  - the result carries the profile snapshot the port asks consumers to keep with what they record: unit, profile id, profile version as invariant text (the Purchasing/Logistics shape, SİPARİŞ #292 P3-b), the owner's raw `ProfileScale` and the applied `Scale` = min(profile, 3) — the one a consumer may offer for input or display (ÜRÜN #292 P3-1, PUR-3's shape). It authorizes nothing and is not a production policy.

## MFG-5 — persistence (`GoymenERP.Modules.Manufacturing.Infrastructure`)

Pattern: INV-2 (#293) and ADR-002/009/011. Tables in the `manufacturing` schema: `Plans`, `PlanInputs`, `Orders`, `OrderInputs`, `Facts`.

| Rule | Where | Held by |
|---|---|---|
| Every row is a tenant row: global filter on the server-resolved company; a row of another company, a company change or a write without a company is refused | `ManufacturingDbContext` | EF filter + write guard |
| A work center is referenced by (company, work center) against Organization's alternate key; a company by id; a plan/order row by (company, id) | `FK_*_WorkCenters_CompanyId_WorkCenterId`, `FK_*_Companies_CompanyId`, `FK_*_Plans_CompanyId_PlanId`, `FK_*_Orders_CompanyId_OrderId` | SQL (547) |
| Plans and orders keep their content; only approval / close, the version and the update time change. Inputs and facts are append-only; nothing is deleted. A Draft plan's edit (MFG-PLAN-EDIT) is an appended revision; the plan row stays the plan as created | `ManufacturingDbContext` | write guard |
| The stored order is rebuilt through the domain: `ProductionPlan.Restore` / `ProductionOrder.Restore` replay the stored facts through the same methods, so a stored state the rules would refuse is refused (`manufacturing_stored_record_invalid`); close is judged on stored facts | domain | domain |
| The plan / fact id is the idempotency identity: same id + same canonical content = replay with no second effect; other content = `manufacturing_plan_id_conflict` / `manufacturing_fact_id_conflict`; an order id with another plan = `manufacturing_order_id_conflict` | `ManufacturingStore` (`PayloadHash`: SHA-256 of invariant text, kg normalized so `5.00` and `5` are one content) | store + PK |
| A fact id is one fact per company and kind, even for racing writers | `PK_Facts (CompanyId, Kind, Id)` | SQL (2627 → `manufacturing_concurrent_change`) |
| Two writes that read the same order cannot both commit | `Version` (domain `expectedVersion`) + `RowVersion` | optimistic concurrency (`manufacturing_concurrent_change`) |
| A fact, the order's version and its audit event commit together or not at all | one `SaveChanges` | SQL transaction |
| Every write carries the ADR-009 envelope (actor, permission, roles, correlation, causation, idempotency key, channel) from the caller | `ManufacturingCommandMetadata` → Audit collector | same save |

Deliberate limits of this slice:

- **No HTTP, permission, host DI or UI.** `AddManufacturingModule`/`InitializeManufacturingModuleAsync` exist but the host does not call them; the permission code in the audit envelope is the caller's, and this module invents none.
- **No Inventory integration (T15).** Parent rolls and outputs stay label identities without a foreign key; no stock moves.
- **Cost** is stored as a status only; every output is `NotCalculated` and a stored known cost is refused.
- The migration and model snapshot were written by hand (no local `dotnet ef`, memory gate closed); CI's `HasPendingModelChanges` check is the verification.

## MFG-API — authorized HTTP surface (#313, approved card)

`src/backend/GoymenERP.Api/Endpoints/ManufacturingEndpoints.cs` → `ManufacturingCommandService` (Application) → the MFG-5 store. All endpoints are under `/api/v1/manufacturing`, need the company context (`X-Company-Id`) and their own **company-wide** permission. The names are registered by the central writer; the grant is a human gate.

| Endpoint | Permission | Answer |
|---|---|---|
| `POST /plans` | `manufacturing.plans.write` | 201 `PlanViewV1` (a slitting plan, Draft) |
| `POST /plans/{planId}/approval` | `manufacturing.plans.approve` | 200 `PlanViewV1` |
| `POST /plans/{planId}/revision` (MFG-PLAN-EDIT) | `manufacturing.plans.write` | 200 `PlanViewV1` (the Draft, one version on) |
| `GET /plans/{planId}/revisions` (MFG-PLAN-EDIT) | `manufacturing.plans.read` | 200 `PlanRevisionListViewV1` (the plan's history) |
| `POST /orders` | `manufacturing.orders.create` | 201 `OrderViewV1` |
| `POST /orders/{orderId}/input-issues` · `input-returns` · `wip-measurements` · `outputs` | `manufacturing.facts.record` | 200 `OrderViewV1` |
| `POST /orders/{orderId}/facts/{factId}/correction` (F-009 D3, URT-S2) | `manufacturing.facts.correct` (registered, not granted) | 200 `OrderViewV1`: an append-only output reversal plus Inventory's `manufacturing.output-reversal` movement in one transaction |
| `GET /orders/{orderId}` | `manufacturing.orders.read` | 200 `OrderViewV1`: each roll's issued − returned = outputs by class + WIP + unexplained (signed), cost `NotCalculated` |
| `GET /orders` (MFG-ORD) | `manufacturing.orders.read` | 200 `OrderListViewV1`: one page of this company's orders, newest first |
| `POST /orders/{orderId}/close` (MFG-ORD) | `manufacturing.orders.close` | 200 `OrderViewV1` (closed), or the domain's refusal |

Rules held here:

- **Company:** only from the context; no request carries one. Another company's plan or order is the same code-less 404 as an unknown id.
- **Kilograms (Ö2):** plain invariant decimal text (no sign, exponent or grouping), checked against the company's kilogram profile (`ManufacturingMassVerifier`) before anything is written. Facts use their own UTC date; plan masses use the server's date. More decimals than the profile allows is `manufacturing_mass_scale_exceeded` (422), never rounded.
  - **The text is measured, not the number** (BAL slice 2; FİNANS #353 INFO-1, coordinator ruling: consistency with Settings' `ExactPositiveDecimalV1` text rule, not a new policy). Every written decimal counts, trailing zeros included: with the approved scale 3, `10.500` is recorded and `10.5000` is refused with `manufacturing_mass_scale_exceeded`. Settings still answers first, so its refusals keep their precedence. Zero stays a valid reading (a WIP of 0), unlike Settings' positive-only wire value.
  - A text with more significant digits than a `decimal` holds exactly (over 28) is invalid text (400 `manufacturing_request_invalid`), never rounded (#353). Settings `settings_access_denied` → 403; `settings_provider_unavailable` / `settings_profile_invalid` → 503 (for example a company with no approved kilogram source); any other Settings or mass refusal → 422 with its code.
- **Authority (#276):** the endpoint policy answers first. The permission is then measured fresh with `IErpAuthorityRevalidationService` twice: before any stored answer is read (ADR-011 §5), and again after the Settings read. Only a company-wide grant writes. Its role codes and the endpoint's permission go into the ADR-009 audit envelope, together with the request's correlation, causation and channel and the `Idempotency-Key` as its hash.
- **Idempotency (ADR-011 §2–§8):** every write is one command attempt in the module's own log (`manufacturing.Commands`).
  - **Key:** unique `(CompanyId, CommandName, IdempotencyKeyHash)`. The raw `Idempotency-Key` is never stored, only the uppercase SHA-256 of the trimmed key.
  - **Request hash:** the versioned command name plus the canonical payload, with the path id included and kilograms normalized (`10.000` = `10`). The actor is stored beside it.
  - **Order of checks:** the fresh authority check runs first. Then:
    - the same key, request and actor answers the stored result with `Idempotency-Replayed: true` and `Idempotency-Original-Correlation-Id`;
    - another request or actor under the key is 409 `idempotency_conflict`, disclosing nothing.
  - **Atomicity:** a success is recorded in the same save as the business change and its audit event (`ManufacturingCommandMetadata.Completion`).
  - **Terminal answers:** a terminal not-found or version conflict is recorded on its own (§7). Validation, Settings and rule refusals are not recorded, so a retry is evaluated again.
  - **Races:** two attempts racing on one key leave one record, and the loser answers from it (§8).
  - **The approval replays too.** A lost answer retried is its 200, not a version conflict.
- **R3 underneath:** the store still recognises the caller's plan / order / fact id with the same canonical content as the same record, whatever the key (the ledger's own identity, MFG-5). Other content under that id is 409 (`*_id_conflict`). Under a new key such a success is recorded as that key's answer.
- **Concurrency:** `expectedVersion` → 409 `manufacturing_version_conflict` with `expectedVersion` / `currentVersion`; a lost race → 409 `manufacturing_concurrent_change`.
- **Refusals:** a domain rule → 422 with its code; a work center that is not this company's → 422 `manufacturing_work_center_not_found`; a malformed request → 400 `manufacturing_request_invalid` with `field`.
- **Read under concurrent writes (FİNANS #313 INFO-4):** the store re-reads an order whose row and facts were committed apart (RCSI reads each statement on its own), up to three times. If it still meets a commit, `GET /orders/{orderId}` answers 503 `service_unavailable`: a retryable consistency failure, never a 500. It is not a 409, because 409 belongs to commands. Any other store refusal keeps its own path.
- **409 / 422 codes are one declared superset:** every write endpoint declares the same 409 (6) and 422 (23) `manufacturing_*` codes (`WithWriteProblems`). For example, the plan save also declares `manufacturing_output_already_declared`.
  - It is a true superset: no endpoint returns a code it does not declare.
  - A client branches on the code, not on the endpoint. A code a screen does not handle is shown as a generic refusal.
  - Narrowing per endpoint is a separate change: the endpoint, the regenerated OpenAPI and the contract expectations change together.

Not here: cost, search beyond the order list's status filter, Inventory movements (T15), or any role assignment.

### MFG-ORD — the order list and the close (coordinator-approved card)

- **List** `GET /orders?pageSize&cursor&status`. The stored rows only: plan, work center, process, status, version, planned roll count, planned input mass (lossless text), the order's target snapshot, created and closed times. **No balance, no difference and no engine answer** — those are one order's own reads — and **no roll or order label**: the label read is Inventory's (ÜRÜN / T15), so the id travels as a technical reference and the screen says so.
  - Newest first (`createdAtUtc desc, id desc`), page size 1–100 (default 50), keyset cursor as Sales' draft list (#257): opaque, bound to the company and ordering that produced it. A cursor of another company or ordering, or one that cannot be read, is 400 on `cursor` (`manufacturing_list_cursor_invalid` inside the store) — never a silent first page. `status` is an `OrderStatus` name exactly (`Open` / `Closed`); anything else is 400 on `status`.
  - Another company's order is in no page: the list runs under the company context and the tenant filter, and it stores nothing.
- **Close** `POST /orders/{orderId}/close` with `expectedVersion`, one `Idempotency-Key` per attempt.
  - The rule is the domain's and unchanged (MFG-4, Business 5728619644): every planned roll accounts for its own issued mass, a surplus on one roll never covers a gap on another, remaining WIP stays as its own position, and any unexplained difference refuses the close with `manufacturing_unexplained_difference` (422). **No tolerance and no write-off**, here or on the screen.
  - ADR-011: the success is recorded in the same save as the close and its audit event (§6, `manufacturing.order.close.v1`); a terminal not-found or version conflict is recorded on its own and replays (§7); the loser of a race on one key answers from the winner's record (§8). A closed order refuses a second close with `manufacturing_order_closed` — a replay of the first key is the first answer, never a second close.
  - `manufacturing.orders.close` is its own permission, registered centrally and granted by a human gate. Recording a fact does not close an order.

### MFG-PLAN-LIST — the plan list (coordinator assignment, GOYMEN-CLAUDE-FULL-DELIVERY-20260926-V2)

A saved plan could be reopened only through its URL: nothing listed the company's plans, so a Draft plan whose screen was closed was lost to its user. The plan list closes that gap with the MFG-ORD list's rules and the plan read's grant; it decides no policy.

- **List** `GET /plans?pageSize&cursor&status` (`ListManufacturingPlansV1`, `manufacturing.plans.read`, company-wide). The stored rows only: plan, work center, process, status, version, planned roll count, planned input mass (lossless text), declared target, created and approved times.
  - **No engine answer, no slitting spec, no roll label, no order.** One approved plan may open more than one order (#66 5728934213 is open), so the list claims no "converted" state; the order list answers the orders.
  - Newest first (`createdAtUtc desc, id desc`), page size 1–100 (default 50), keyset cursor bound to the company and to the plan list's **own** ordering (`plans: createdAtUtc desc, id desc`). An unreadable cursor, another company's, or the order list's cursor is 400 on `cursor` — never a first page; the order list refuses a plan-list cursor the same way. The order list's own cursor is unchanged, so every order cursor already issued stays valid.
  - `status` is a `PlanStatus` name exactly (`Draft` / `Approved`); anything else is 400 on `status`.
  - `private, no-store`; a read that keeps meeting commits is a retryable 503; the list writes no audit event and no command record.
- **Port:** `IManufacturingPlanListStore`, beside `IManufacturingPlanStore`, implemented by the one `ManufacturingStore` and passed to `ManufacturingCommandService` as an optional port like its other ports. The plan store's existing implementations are not widened. Without the port the answer is 503, never an empty page.
- **Screen:** `manufacturing.plans.list` → `/uretim/planlar` (`MFG-PLAN-LIST`, static, `manufacturing.plans.read`); owner contract 1.2 → 1.3. A technical sub-view, like MFG-02; the canonical PR-02 has no locked reference. Every row opens the existing plan detail, where the existing approve and order-create controls continue the journey.
- **No new permission, grant, migration, index or policy.** The accepted authority revision, the OpenAPI baseline and the shell route table are the central writer's round.

## MFG-PLAN-EDIT — the Draft edit of a plan and its history (coordinator assignment, first release)

Readiness, from the registries at `9ebb9916`: no locked decision forbids editing a plan before it is approved. Master v3 §11.1 puts the plan lifecycle at `Taslak → … → Onaylı → …` and PR-09 ("Plan Detayı / Revizyon: snapshot ve fark") is `DECISION_ONLY_REFERENCE_MISSING`; DEC-PRDCT-008 snapshots the plan at approval. So the Draft is the one state whose content is still the planner's, and everything after approval is a separate, undecided revision flow. This slice edits the Draft only and decides no policy.

| Concern | Rule |
|---|---|
| What changes | The work center, the planned inputs (keep, change kg, remove, add) and the declared target, **as a whole**, with a reason (1–256 characters). |
| What never changes | The process (a work center of another process is `manufacturing_plan_process_fixed`, 422: process chains are open, OPEN-005/007); the slitting cut definition. URT-D37/D38 allow replacing input labels after an order cancellation: first approval/settings and the original commercial owner remain fixed, the new selection is read through Inventory free quantity and recalculated by the existing backend gate, and the plan requires a separate re-approval. Revisions are append-only and replay in plan-version order between release and re-approval. Draft input edits also retain existing slitting lines. No fason rule is read or written. |
| When | Only a **Draft** (`ProductionPlan.Revise`). An approved plan has recorded a decision and may have opened orders (one approved plan may open several, #66 5728934213); its orders carry their own input snapshot from which Inventory issues. It is refused `manufacturing_plan_not_draft` (422). Fail-closed beyond the domain: the store also refuses a plan that opened an order even if its row claims Draft. A change of nothing is `manufacturing_plan_revision_no_change` (422) — the history holds only real changes. |
| Checks | The plan save's own, in its order, after the stored plan answered (not found / stale / not a draft / spec come first, before any other owner is asked): Organization's process of the work center, Settings' kilogram profile for every mass, Inventory's exact label version for every roll (a moved label is `inventory_label_version_conflict`, 409). |
| Authority / idempotency / audit | `manufacturing.plans.write` (company-wide, the plan save's grant; no new permission). Command `manufacturing.plan.revise.v1` under ADR-011 (same key + request + actor = stored answer with `Idempotency-Replayed`; another request or actor = `idempotency_conflict`; a stale version = the key's terminal 409 `manufacturing_version_conflict` with both versions; not-found = terminal code-less 404). One audit event `manufacturing.plan.revised.v1` (`Update`, before/after, the user's reason, versions n → n+1, the request's channel — `Web` for the screen). |
| Persistence | APPEND-ONLY: migration `20260927180000_AddManufacturingPlanRevisions` adds `manufacturing.PlanRevisions` (one row per edit: work center, target, reason, who, when, the plan version it produced) and `manufacturing.PlanRevisionInputs` (its complete inputs with the accepted label version). The plan row and `PlanInputs` stay revision 0; the write guard admits no column of either new table, and the plan row only moves its version. The store rebuilds a plan through its revisions (the version counts one step per revision, then the approval), reading only the revisions its row's version counts, so a plan never pairs one version with another's content. Two editors of one version leave one revision (`manufacturing_concurrent_change`). Down refuses with 51047 while any revision exists (forward fix). |
| Next steps | The plan read, the plan list (summary of the current revision), the approval (names the revised version) and the order (its snapshot is the revised content) all read the edited plan. |
| Screen | Plan detail: `Planı düzenle` behind the `manufacturing.plans.edit` control (plans.read + plans.write; owner contract 1.3 → 1.4), shown for a Draft only when the history's last entry is the version on screen. The form starts from that entry (its label versions), sends the whole content with the read version and its own key, re-reads the plan and the history after the answer; an unknown answer is re-sent with the same key and body; a stale answer closes the form and re-reads. `Plan geçmişi` shows every entry newest first with its reason, actor, time and what it changed. |
| Central step (not in this slice) | Shell authority re-derivation for Manufacturing 1.4, the OpenAPI pin (+2 operations, +4 schemas), guard fingerprints (`ManufacturingDbContext`, `ManufacturingStore`, `ManufacturingModuleExtensions`, the migration's reviewed `Sql`) and the relational inventory names. |

## MFG-UI — the order screen (approved card, D1–D5)

- **Shell provider** `Infrastructure/Shell/ManufacturingShellCapabilityProvider`: `manufacturing.orders.detail` → `/uretim/emir/:orderId` (`manufacturing.orders.read`) and its control `manufacturing.orders.facts` (+ `manufacturing.facts.record`). Company-wide, single company.
  - **MFG-ORD adds** the list route `manufacturing.orders.list` → `/uretim/emirler` (`MFG-02`, static, `manufacturing.orders.read`) and a second control on the order screen, `manufacturing.orders.close` (+ `manufacturing.orders.close`). Four declarations in total; the controls stay their parent with only id, parent and permissions changed.
  - **Published (MFG-UI-F):** `ImplementationAvailable: true` on both rows. The `mfg` browser suite accepted the staged screen (#323, run 35438064043), and it runs on the `normal` profile since this change.
    - The facts control is the detail with only its id, parent and permissions changed, so the registry's control rule holds by construction: same route, context and scope; the parent's permission kept; never available under a staged parent.
    - Real SQL (`ManufacturingShellCapabilitySqlServerRelationalAcceptanceTests`, through the real host):
      - no grant → nothing;
      - `facts.record` alone → nothing;
      - read + record → both; read alone → the order screen only;
      - company A's grant asked in company B → nothing;
      - a site-scoped grant → nothing, since the declarations are company-wide (K-1).
    - Publishing grants nothing: every grant is a human gate.
  - `MFG-01` is a technical sub-view id. The canonical production screens (PR-09/13/14/15) are `DECISION_ONLY_REFERENCE_MISSING`, and this is not their locked reference.
  - The host registers the provider (`Program.cs`); the frontend routes are spread into `shell/router.tsx`.
- **Frontend** `src/frontend/goymen-erp-web/src/manufacturing/`:
  - The order's roll balances, as read from the server. The unexplained difference is signed; cost shows as a status.
  - Four fact forms, drawn only with the facts capability.
  - One Idempotency-Key and one fact id per frozen submit.
  - After an accepted fact the order is re-read; nothing is predicted.
  - An unknown outcome freezes the forms until the same snapshot is re-sent.
  - A 401/403 on a re-send does not settle it, because authority is measured before the stored answer.

## MFG-6 slice 1 — the Slitting and Winding engines (approved card, Business 5737790175)

`Domain/Engines`: pure, deterministic, versioned calculators of master v3 §28.4 (`SlittingEngineV1`, SLT-001…010) and §28.5 (`WindingEngineV1`, WND-001…009), exactly as written there. There is no I/O, no HTTP and no persistence yet; the preview API, the plan snapshot and the plan screen are the next slices of the card.

- **Never a guess:**
  - a missing parameter is `EngineOutcome.Unavailable` and is named;
  - a broken rule is `EngineOutcome.Refused` with an `EngineCodes` code;
  - a refusal wins over missing parameters, because a supplied value is wrong.
- **No built-in parameter:** density, line speed and the metre tolerance are inputs (OPEN-007, OPEN-004/005, Ö7).
  - Their values come from the Settings / Policy Registry (DEC-SET-001), and an approved plan snapshots them (DEC-PRDCT-008).
  - A tolerance may be a stated zero; a missing one is unavailable, never zero.
- **Ö2:** kilogram and nominal millimetre inputs take at most three decimals and are refused beyond.
- **No rounding.** Results are unrounded decimals, because the rounding policy (§28.1) is not decided. π and the square root are decimal too, so a result is the same on every platform.
- **Invariants:**
  - the used width cannot exceed the net usable width (`engine_used_width_exceeds_net_width`);
  - SLT-010's line time is the parent coil's walking metres over the line speed, never the output bands' metres.
- **Evaluation order (SLT-001…007), algebraically identical to §28.4:**
  - Line kg (SLT-003, `(HamKg / NetEn) × KullanılanEn`) is evaluated as `HamKg × KullanılanEn / NetEn`: multiply first, divide once.
  - Plan kg (SLT-006, `ΣSatırKg`) is evaluated once as `HamKg × ToplamKullanılanEn / NetEn`, not as a sum of separately rounded line values.
  - Remaining kg (SLT-007) is one subtraction.
  - SLT-001's kg per mm is **reported only**, never a multiplicand. It is often non-terminating (`28750 / 1500`), and multiplying its 28-digit rounding back would leave a residue: a full-width plan showed −1e-24 kg remaining (#340 CI).
  - No epsilon and no rounding are applied. §28.1 is not decided, so either would be a policy.
- **What holds exactly vs within decimal precision** (Ö2 inputs; tested over a seeded set of plans):
  - **Exact:** widths (SLT-002/004/005); remaining kg ≥ 0 whenever used ≤ net; plan kg + remaining kg == parent kg; a full-width plan leaves exactly 0.
  - **Within decimal precision only:** Σ line kg == plan kg. Each line is its own single division, so they agree to about 1e-23 kg, not bit for bit.
- **Versions:** every result carries `FormulaVersion`. A changed formula is a new version, never an edit (DEC-PRDCT-004).
- **Not in version 1** (each needs a sourced rule before a new version can carry it):
  - WND-010 (break-down into target-mass coils plus a remainder "above tolerance"). Its tolerance rule is not stated precisely enough to encode without choosing it.
  - WND-008's "**or** kg tolerance" branch. Version 1 encodes only the metre form, `YürüyenMetre + ToleransMetre ≥ GerekliMetre`. Whether a kg tolerance replaces the metre one, adds to it, and against which mass it is measured is not stated.
- **Golden tests** (`tests/GoymenERP.Manufacturing.UnitTests/Engines`): the master's examples at the precision it prints (±0.0005), plus an independent 40-digit reference (±1e-18). The density 7850 kg/m³ there is the test input the examples imply, not a production parameter.

- **Change log of `GDC-WND/1`** (§28.17 "yeni davranışta yeni sürüm"; FİNANS #342 INFO-1):
  - **2026-09-19, #342:** `Fit` (WND-008/009) takes WND-003's computed outer diameter as a positive computed value. It no longer takes it as an Ö2 nominal millimetre, which refused its own engine's result (e.g. 1371.1401108… mm) for "more than 3 decimals".
  - The input domain widened; every previously computed output is unchanged, and no engine result had been stored. So it stays `GDC-WND/1`. The line's maximum stays a nominal millimetre.

## MFG-6 slice 2 — the plan's slitting spec and the fail-closed approval gate (approved)

- **Spec as plan content** (`Domain/Plans/SlittingSpec`):
  - the slit lines (band width, a nominal Ö2 millimetre; count);
  - an optional winding target (kg).
  - It is set when the plan is created and never changed, like the plan's inputs and target.
  - Stored in the same save as the plan: `manufacturing.PlanSlitLines` (bound by company + plan) and `Plans.WindingTargetKg`.
  - The content hash is extended **only** for a plan that has a spec, so every plan stored before keeps its hash and replay identity (pinned by a test on the MFG-5 canonical string).
  - The same id with another spec is `manufacturing_plan_id_conflict`.
- **Scope of the gate:** only a plan that carries a spec. A plan without one (the MFG-5 plan: inputs and target) claims no engine computation and is approved as before. The live MFG-API and the `mfg` browser suite create such plans; there is no HTTP surface for a spec yet (the API slice).
- **Approval gate** (`SlittingApprovalGate`, inside `ProductionPlan.Approve`):
  - Order: the version fence first, then "only a draft", then the gate.
  - Per planned roll: the label must be known usable; SLT-001…007 and SLT-010 must compute with the roll's planned mass as the parent mass.
  - With a winding target, per roll and band width: WND-001…004 and the WND-008/009 fit.
  - Nothing is approved with gaps:
    - a missing input → `manufacturing_plan_parameters_unavailable`, naming every one (sorted, distinct);
    - an engine refusal → `manufacturing_plan_engine_refused` (the engine's code + parameter);
    - a label known not usable → `manufacturing_plan_label_not_usable`;
    - a fit that computes and fails → `manufacturing_plan_winding_does_not_fit` (`metresSufficient` / `diameterFits`). Fail-closed; an authorized exception path would be a Business decision.
  - A refusal wins over missing inputs.
  - Nothing changes on a refusal: no version, no approval, no audit.
  - A stored approval is restored without re-running the gate.
- **The outside inputs today** (`SlittingPlanParameters`): all unknown, so every approval of a plan with a spec is refused with the full list. None of these is defaulted or entered on the plan:
  - `labelState`: Inventory's module read of the label (queued, ÜRÜN);
  - `thicknessMm`, `parentWidthMm`: Product's role read (ÜRÜN; data waits on Q6 #66 5740511161);
  - `netUsableWidthMm`, `densityKgPerCubicMetre`, `lineSpeedMetresPerMinute`, `innerDiameterMm`, `maximumOuterDiameterMm`, `toleranceMetres`: the Settings / Policy Registry (DEC-SET-001, OPEN-007, OPEN-004/005).
- **No parameter snapshot yet.** Its source-version shape is the registry's and lands with the registry's first reader. The gate means no approval can happen without it.
- **Engine fix carried here:** WND-009's outer diameter is WND-003's computed value. `WindingEngineV1.Fit` now takes it as a positive computed value, not an Ö2 nominal millimetre, which a computed diameter never is. The line's maximum stays nominal. The formula is unchanged, so this is not a new version.
- **Migration** `20260919130000_AddPlanSlittingSpecs`: its Down refuses with `THROW 51047` (Manufacturing's one module number) while any spec is stored. Forward fix. Real SQL: it rolls back and forward cleanly with no spec, and refuses (51047) with one.
- **Open item** (#66 NEEDS-BUSINESS 5741547443): whether a slitting plan's parent mass is the whole coil (the label's balance) or may be a part of it. Until it is answered, the engine takes the planned mass (the kg that passes the line) and **no rule** ties it to the label's balance either way. The balance itself also needs Inventory's module read.

- **Done in the BAL slice (FİNANS #342 INFO-3):** the store's decimal(18,3) column bound, which also bounds the band width, is named neutrally: `Decimal18Scale3Limit` (was `KilogramColumnLimit`). Same value, same checks.

## MFG-7 slice 1 — the Cold Rolling engine (Business 5737790175, DEC-PRDCT-001 order)

`Domain/Engines/ColdRolling/ColdRollingEngineV1` (`GDC-CR/1`) is master v3 §28.8 (CR-001…005) exactly, on the same core (`EngineResult` / `EngineInputs` / `EngineMath`) and under the same rules as the MFG-6 engines: pure, decimal, versioned, no I/O.

- **Formula card:**

| ID | Master §28.8 | Engine (evaluation order) |
|---|---|---|
| CR-001 input metres | `HamKg × 1000 / (GirişKalınlık × En × Yoğunluk[kg/dm³])` | `inputKg × 1 000 000 / (inputThicknessMm × widthMm × density[kg/m³])` |
| CR-002 output kg | `HamKg − FireKg` | `inputKg − scrapKg` (exact) |
| CR-003 elongation | `GirişKalınlık / HedefKalınlık` | the same, one division |
| CR-004 output metres | `ÇıkışKg × 1000 / (HedefKalınlık × En × Yoğunluk[kg/dm³])` | `outputKg × 1 000 000 / (targetThicknessMm × widthMm × density[kg/m³])` |
| CR-005 reduction % | `(GirişKalınlık − HedefKalınlık) / GirişKalınlık × 100` | `(input − target) × 100 / input` |

- **Unit mapping:** density is ONE registry parameter in kg/m³, shared with WND-001 (OPEN-007, DEC-SET-001). §28.8 writes it in kg/dm³ with ×1000. With ρ[kg/dm³] = ρ[kg/m³] / 1000, the ×1000 becomes ×1 000 000; the two forms are algebraically identical. Golden check: 28 750 × 10⁶ / (2 × 1500 × 7850) = 1220.807 m.
- **Invariants (§28.8), refused with codes, never clamped:**
  - the target thickness must be below the input thickness (`engine_target_thickness_not_below_input`);
  - the scrap must be below the input mass; equal or more is `engine_scrap_not_below_input_mass`.
  - The scrap is supplied: a stated 0 is a value, a missing one is unavailable.
- **Never a guess:** a missing input is `Unavailable` and is named; Ö2 kilogram and millimetre inputs take at most three decimals and are refused beyond. Nothing rounds.
- **Refusal order (FİNANS #343 INFO-1):** "a refusal wins over missing values" covers **single-value** refusals (a non-positive value, a fourth decimal). A **cross-input** invariant (target < input thickness, scrap < input mass; SLT-004's used ≤ net width too) is checked only once every input is present. So a known-bad pair beside a missing density answers `Unavailable(density)`, and the refusal follows as soon as the missing value arrives.
- **Carried (FİNANS #343 INFO-2), for the MFG-7 plan slice:** at plan time CR-002's scrap is an estimate, after production a measured fact. The plan gate (the #342 pattern) must name `scrapKg` as unavailable until a source for it exists, never pass 0 as a default. A stated 0 comes only from someone actually stating it.
- **Carried (ÜRÜN #343 INFO-1), for the MFG-7 plan slice:** cold rolling reads two Product cards (input and target). Whether both must share the steel grade is an owner rule to state in that slice, not assume.
- **One width:** the coil's width is one input for both sides, as §28.8 uses one `En`.
- **Not in version 1:** multi-pass rolling, the pass plan, tolerance, work hardening and quality results. The master keeps these in the process model.
- **Golden tests** (`ColdRollingEngineTests`): the §28.8 example (28.750 kg, 1500 mm, 2,00 → 1,50 mm → 1220,807 m, 1627,742 m, 1,333, %25) at the master's printed precision (±0.0005), plus an independent 40-digit reference (±1e-18). Its density 7850 kg/m³ and scrap 0 kg are test inputs, not production parameters.

## MFG-8 slice 1 — the Tube / Profile and Painting engines (Business 5737790175, DEC-PRDCT-001 order)

Pure, decimal, versioned calculators on the same core and under the same rules as the MFG-6 / MFG-7 engines: no I/O, no rounding, a missing input `Unavailable` and named, a single wrong value refused with a code, Ö2 on kg / nominal mm.

- **`TubeProfileEngineV1` (`GDC-TUB/2`, master v3 §28.6):**

| ID | Master | Call |
|---|---|---|
| TUB-001 pieces | `PaketSayısı × PaketİçiAdet` | `Run` (exact) |
| TUB-002 metres | `ToplamAdet × Boy(mm) / 1000` | `Run` |
| TUB-003 running minutes | `ToplamMetre / HatHızı(m/dk)` | `Run` |
| TUB-004 kg | `BirimKg × ToplamAdet` | `Mass` (unit kg ≤ 4 decimals; total rounded to 3) |

  - **Unit kg** (§28.6: the product / package master's; the geometric estimate is lower priority) is `Unavailable(unitKg)` until Product supplies it. This engine never estimates it.
  - TUB-004 is its own call, so a missing unit mass never hides the length and time.
  - **Unit kg precision (AG-182, `GDC-TUB/2`; closes SİPARİŞ #344 INFO-1):** the unit kg carries at most 4 decimals and is never pre-rounded; the total is rounded once to 3 decimals, half away from zero (1,2345 × 3 = 3,7035 → 3,704). A 5th decimal is refused. Kg quantities and nominal mm keep Ö2's 3 decimals in every engine.
  - **Old plans (AG-182):** a plan read is recalculated by the current engine from its captured parameters; only the stored answer of a repeated same-key command can still show the earlier `GDC-TUB/1` text.
  - **TUB-003 is the running time only.** Set-up, die change, planned stops and cleaning are not part of it; the capacity calendar adds them (§28.6).
- **`PaintingEngineV1` (`GDC-PNT/1`, master v3 §28.7):**

| ID | Master | Call |
|---|---|---|
| PNT-001 pieces | `PaketSayısı × PaketİçiAdet` | `Run` (exact) |
| PNT-002 profile metres | `Adet × Boy(mm) / 1000` | `Run` |
| PNT-003 line-pass metres | `ToplamProfilMetre / EşZamanlıProfilAdedi` | `Run` (one division) |
| PNT-004 minutes | `HatGeçişMetre / HatHızı` | `Run` (one division) |
| PNT-005 area | `ProfilÇevre(mm) × Boy(mm) × Adet / 1 000 000` | `Area` |
| PNT-006 theoretical litres | `Alan × Mikron / (KatıMaddeOranı × 1000) × FireKatsayısı` | `Paint`, evaluated as `Alan × Mikron × FireKatsayısı / (KatıMaddeOranı × 1000)` (algebraically identical) |

  - **Inputs, never hard-coded (§28.7):** the simultaneous profile count, the solids ratio, the scrap factor, the line speed and the film thickness.
  - **Solids ratio:** a fraction by definition; above 1 is refused (`engine_ratio_above_one`), never read as a percentage.
  - **Theoretical litres only:** not the cost, not the actual consumption.
  - **Scrap factor below 1 (FİNANS #344 INFO-1):** `GDC-PNT/1` accepts any positive `FireKatsayısı`, including 0 < factor < 1, which would mean negative loss and is almost certainly an input mistake. It is not refused in this version: refusing it (a validity check like the solids ratio's, not a policy number) is carried to the next Painting slice, as a new version.
  - **Not in version 1:** colour change, transfer efficiency, paint density, coats, thinner, gun / line loss and rework (separate parameters or realizations, §28.7).
- **Golden tests** (`TubeProfileAndPaintingEngineTests`): every result is exact in decimal (cross-checked with Python `decimal` at prec 40).
  - §28.6: 20 × 50 × 6 m at 30 m/dk → 1000 pieces, 6000 m, 200 dk.
  - §28.7: 10 × 50 × 6 m, perimeter 160 mm, 20 m/dk, 80 µm, solids 0,55, factor 1,10 → 480 m², 76,800 L, 50 dk.
  - **Flag on the §28.7 golden:** the example does **not** state `EşZamanlıProfilAdedi`. 50 dk follows only with 3 (3000 m / 3 / 20 m/dk), so 3 is **derived from the master's result**. It is used only as a test input, and it is not a default.
  - PNT-004 is also measured with an explicitly stated count (2 → 1500 m, 75 dk).

## MFG-9 slice 1 — the Cut-to-Length engine (Business 5737790175, DEC-PRDCT-001 order: the fifth engine)

`Domain/Engines/CutToLength/CutToLengthEngineV1` (`GDC-CUT/1`) is master v3 §28.3 (CUT-001…008), on the same core and under the same rules as the engines above.

| ID | Master §28.3 | Engine (call, evaluation order) |
|---|---|---|
| CUT-001 unit kg | `SacBirimKg(t, en, hedefBoy)` = §28.2 MAT-002 `t × en × boy × ρ[kg/dm³] / 1 000 000` | `Plan`: `t × W × L × ρ[kg/m³] / 10⁹` |
| CUT-002 line kg | `BirimKg × Adet` | `Plan`: `t × W × L × ρ × n / 10⁹` (one division) |
| CUT-003 line metres | `HedefBoy(mm) / 1000 × Adet` | `Plan`: `L × n / 1000` |
| CUT-004 input metres | `HamKg × 1000 / (t × en × ρ[kg/dm³])` | `Plan`: `HamKg × 10⁶ / (t × W × ρ[kg/m³])` |
| CUT-005 remaining kg | `HamKg − ΣPlanKg` | `Plan`, exact |
| CUT-006 remaining metres | `HamToplamMetre − ΣPlanMetre` | `Plan`: `remainingKg × 10⁶ / (t × W × ρ)` (algebraically identical) |
| CUT-007 pieces per raw length | `floor(HamBoy / (HedefBoy + KesimPayı))` | `CutsPerRawLength` |
| CUT-008 length scrap | `HamBoy − (HedefBoy × KesimAdedi) − (KesimPayı × KesimSayısı)` | `LengthScrap`, exact |

- **Density:** the one registry density in kg/m³, shared with WND / CR. The kg/dm³ forms of §28.2 / §28.3 map with ρ[kg/dm³] = ρ[kg/m³] / 1000.
- **Exactness:**
  - The planned kg is exact in decimal: each line divides a finite product by 10⁹, which terminates.
  - CUT-006 is evaluated from the remaining kg, so an exact fit leaves exactly 0. `HamToplamMetre − ΣPlanMetre` would subtract CUT-004's often non-terminating quotient and could leave a 10⁻²⁵ residue (the #340 lesson).
- **Negative remainders are refused** (§28.3: no normal record, an automatic block):
  - planned kg above the input kg → `engine_plan_exceeds_input_mass`;
  - pieces + cuts above the raw length → `engine_cuts_exceed_raw_length`.
  - Planned metres above the coil's metres is the same condition as the kg one, so it is checked once, exactly.
  - The authorized exception is Business's and is not encoded. A zero remainder is a value.
- **The kerf (KesimPayı) is mandatory for CUT-007 / CUT-008**, the master's "hedef davranış". It is versioned by material / machine / saw profile (OPEN-007). A missing kerf is `Unavailable(kerfMm)`; a stated 0 is a value.
- **CUT-008's pieces and cuts are both stated by the caller.** §28.3 does not define KesimSayısı against KesimAdedi (N or N−1 cuts), so the engine never derives one from the other. A stated 0 cuts is a value; negative is refused.
- **Golden:** §28.3's example has no kerf, so it covers CUT-001…006: 28.750 kg, 3 × 1500; 3000×50 + 6000×55 + 4500×10 → 525,000 m; 18.545,625 kg plan; 10.204,375 kg remaining. Every value is exact; CUT-004 / CUT-006 are checked against a 40-digit reference.
  - The master states no kerf golden ("yeni sürümde ayrıca hesaplanır"), so none is invented: CUT-007 / CUT-008 are tested with explicit inputs.
  - Density 7850 kg/m³ is a test input.

## MFG-BAL — the mass-balance calculator (coordinator-approved consistency slice)

`Domain/Engines/Balance/MassBalanceEngineV1` (`GDC-BAL/1`) is master v3 §28.9 BAL-003, BAL-004 and BAL-006, on the same core as the five process engines. Every input is explicit and named; nothing is derived inside the engine.

| ID | Master §28.9 | Engine |
|---|---|---|
| BAL-003 mass difference | `Toplam Fiilî Girdi − (İyi Ürün + İkinci Kalite + Geri Kazanılabilir Yan Ürün + Hurda + Stok Dışı Proses Kaybı + Kalan WIP + Onaylı Ölçüm Düzeltmesi)` | `Difference`, exact; signed (never clamped); the correction is signed too |
| BAL-004 fire % | `FireKg / HammaddeKg × 100` | `ScrapPercent`: `FireKg × 100 / HammaddeKg` (one division), both masses stated by the caller |
| BAL-006 actual unit kg | `GerçekKg / GerçekAdet` | `ActualUnitMass`; a missing count is `Unavailable(actualCount)` |

- **MFG-4's close runs on BAL-003.** `MassBalance` (one parent roll) computes its difference through the engine: one calculator for the close, the order read and any report (AGENTS).
  - The order's facts map one to one: net issued (issued − returned) → actual input; good product, second quality, usable remnant (the recoverable by-product), scrap and process loss (the non-stock process loss) → their classes; the latest WIP reading → remaining WIP.
  - A test pins that every `OutputClass` is a BAL-003 category, so a class added later cannot drop out of the balance.
  - **The approved measurement correction** is the sum of the order's recorded corrections. The order has no correction fact yet, so that sum is 0. This is a fact of the data, not a default. Ö7's correction and exception path is a recorded dependency.
  - The close's behaviour is unchanged and stays pinned by `WipCloseTests` and `OrderTargetAndCloseTests`: per roll, never offset, refused while any roll's difference is non-zero, WIP a position of its own.
- **The GDC-BAL/1 read (BAL slice 2):** `GET /api/v1/manufacturing/orders/{orderId}/mass-balance` (`GetManufacturingOrderMassBalanceV1` → `MassBalanceViewV1`).
  - Same order, company context, read permission (`manufacturing.orders.read`) and answers as the order read: another company's order and an unknown id are the same code-less 404; a read that keeps meeting commits is a retryable 503; `private, no-store`. It computes and stores nothing.
  - Per planned parent roll: **BAL-003** (`difference`: actual input, accounted, signed difference, fully accounted), the same calculation the close uses.
  - **BAL-004** (`scrapPercent`) and **BAL-006** (`actualUnitKg`) are the engine's own answer to the inputs the order can supply without a decision: none. So they answer `Unavailable` and name the inputs (`fireKg`, `rawMaterialKg`; `actualKg`, `actualCount`), never a number.
    - BAL-004 waits for Business (#66 5744055923): is "Fire" only scrap, or scrap + non-stock process loss, and is the base the issued or the net issued mass?
    - BAL-006 needs a piece count, which the order's kg-only facts do not have. It belongs to the count-producing processes (the TUB / CUT realization slices).
    - A plan or report that one day feeds BAL-004 must say where its inputs come from: the calculator accepts fire above the raw material (a percent above 100); no bound is decided and none is invented (FİNANS #353 INFO-2).
  - **The order screen's panel** ("Kütle dengesi (GDC-BAL/1)", #323 screen, normal runtime): its own read, keyed by the order's version, so every re-read after an accepted fact reads the balance again. `Unavailable` shows "Hesaplanamıyor — eksik girdi: …" with the inputs in the user's words; nothing is summed on the client. No new shell declaration: the panel is part of the order screen and needs its read grant.
  - Real SQL through the host: `ManufacturingApiSqlServerRelationalAcceptanceTests.The_mass_balance_read_is_bal003_of_the_stored_facts_only_for_the_context_company_and_the_read_grant`. Browser: the `mfg` suite reads the panel after a fact (recorder) and with the read grant alone (reader).
- **`MassBalance.Reconciliation` stays a computed getter** (SİPARİŞ #353 INFO-1): caching it in the record would survive a `with` copy and go stale; the calculation is seven sums and one subtraction. The read computes it once per roll.
- **Not in version 1:** BAL-005 (the distribution of an empty actual quantity needs the §28.1 rounding stage, not decided), tolerance (Ö7: no approved profile; the close refuses any non-zero difference) and BAL-001 / BAL-002 (the donor's reference behaviour only).
- **Golden:** §28.9 states no worked example, so none is invented. `MassBalanceEngineTests` uses explicit inputs with exact expected values.

## MFG-PREVIEW — the live plan preview (AT-061 / AT-062, DEC-PRDCT-005)

Readiness: DEC-PRDCT-005 is locked (button-less backend preview after a 300–500 ms debounce; an old result is never shown as current; a preview is not a record or a stock movement). DEC-PRDCT-004 and AGENTS put formula, UI and report on one deterministic backend calculator. OPEN-007 leaves density, speed, kerf, tolerance and rounding values open, so the preview names them missing and never defaults one.

| Concern | Rule |
|---|---|
| Calculator | `Domain/Plans/ProductionPlanCalculatorV1` (`GDC-PLAN-CALC/1`) is the ONE calculation of a plan content. It composes the versioned engines and adds no formula, value, rounding or tolerance of its own. It returns the planned roll count and the exact planned input mass. Per roll, with the roll's planned mass as the engine's input mass, it runs Slitting SLT-001…007 (the spec's lines, or the lines named missing) + SLT-010, Cold Rolling CR-001…005, and Cut to Length CUT-001…006 (cut lines named missing). Per plan it runs Tube TUB-001…003 + TUB-004 and Paint PNT-001…006. For an `InputMass` target it computes target − planned input, signed. A `GoodOutputMass` target is `Unavailable(theoreticalGoodOutputKg)`: no plan formula defines a theoretical good output. |
| Outside values | `PlanCalculationParameters` holds engine parameter names. A roll value wins over the plan value, and an absent name is unknown. Today nothing is wired (`Unknown`): no Settings / Policy Registry, no Product thickness/width read into the plan, and no Inventory label state. So every engine answers `Unavailable` and names what it needs. |
| Endpoint | `POST /plans/preview` (`PreviewManufacturingPlanV1`) takes `PlanPreviewRequestV1` (the save body without a plan id) and answers 200 `PlanPreviewViewV1`. It needs `manufacturing.plans.write` (company-wide), the grant of the form that sends it. It has no new permission and no Idempotency-Key, and it is `private, no-store`. |
| Checks | The save's own checks, in the save's order. First the grammar, then a fresh authority check, then Organization's process of the work center. Then Settings' kilogram profile for every mass and Inventory's exact label version for every roll, then the fence again, then the plan's domain rules. A refusal is the save's own answer for the same content (400 field, 404, 409 label version, 422 code, 503). |
| Writes | None. No store call, command record or audit event. The would-be plan's id is transient. |
| Equality | For the same content, the preview is `PlanPreviewView(Calculate(plan the save stores))`. This is pinned by `ManufacturingPlanPreviewTests` for all five processes and again by the `mfg` browser case against the real stack. A save stores the content; nothing computed is stored. The parameter snapshot at approval (DEC-PRDCT-008) waits for the registry. |
| Screen | The create form and the Draft edit form call it 400 ms after the last change. They abort the in-flight request of an older content and keep the last answer with the input snapshot it answered. That answer is "güncel" only for that snapshot. Refused and failed previews state the reason and field. The panel lists missing parameters with their labels, and the save is never gated by the preview. |
| Central step (not in this slice) | OpenAPI baseline: +1 operation and +6 schemas. The `OpenApiContractGenerationTests` expectations. No permission, shell, migration, guard fingerprint or relational-inventory change. |

## MFG-COST — the production receipt cost calculator (#1146, K3: money/formula)

`Domain/Costing/ProductionReceiptCostCalculatorV1` (contract version 1) is the single deterministic production receipt cost of v1: SAT-D305 (4), SAT-D307, SAT-D316, SAT-D317, URT-D40 and Sinan's answers of #66 6857496471 and #66 6864631364, recorded in `docs/decisions/SINAN_KARARLARI_2026-11-13_EK1.md` as SAT-D326, SAT-D327 and URT-D44…URT-D47, and #66 6874860782 (SINAN-CEVAP (10), the remnant share with scrap in cost, URT-D46 (6)). It is a pure Domain calculator. There is no endpoint, store, migration, permission or OpenAPI change, and nothing calls it yet: the order-closing slice and the Inventory / Settings ports feed it later.

| Rule | Source |
|---|---|
| Net input cost = Σ issued kg × stamped issue cost − Σ returned kg × the linked issue's stamped cost; consumed kg = issued − returned | SAT-D317 (2) |
| **Net raw-material kg cost** = net input cost / consumed kg, after returns | URT-D44 / #66 6864631364 (1) |
| A usable remnant returns to stock at the net raw-material kg cost; its value leaves the cost and its kg leave the divisor; with scrap in cost too, the scrap share is borne by the product only | URT-D46 / #66 6864631364 (14); with scrap in cost #66 6874860782 (SINAN-CEVAP (10), answering URT-D46 (6)) |
| Scrap in cost (default): cost per kg = (net − remnant value − Σ weighed scrap kg × its month's scrap price) / (good + second quality kg); the scrap value goes to the scrap stock, not to an expense. Golden: 1000 kg × 40, 900 good, 50 remnant, 50 scrap × 10 → (40 000 − 2 000 − 500) / 900 = 41.67 TL/kg (replaces the 42.22 example of URT-D59 (3)) | SAT-D305 (2), SAT-D307, URT-D75, URT-D65 |
| A scrap price must be above zero; zero or below is unreadable (`scrap_price_unreadable`) in both settings | URT-D74 |
| Scrap out of cost: each weighing × the scrap price of **its own month**; cost per kg = (net − remnant value − scrap expense) / (good + second quality kg) | SAT-D316 (1), SAT-D326 (1) / #66 6857496471 (1), URT-D47 / #66 6864631364 (15) |
| A weighing with kg whose month has no price entered → **pending** (`scrap_price_missing`), never zero; a zero-kg weighing with no price → computed | URT-D47 / #66 6864631364 (15), SAT-D326 (4) / #66 6857496471 (4) |
| Any scrap price above the net raw-material kg cost → stop (`scrap_price_above_raw_material_cost`); equal computes | SAT-D326 (3) / #66 6857496471 (3), URT-D44 / #66 6864631364 (1) |
| Paint (litres) and any other non-kg input are not loaded; the value carries a note with the Turkish text of `ProductionReceiptCostTextsV1.resx` ("boya maliyeti dahil değil", "kg dışı girdi maliyeti dahil değil") | SAT-D327 / #66 6857496471 (5), URT-D45 / #66 6864631364 (13) |
| A cost per kg of zero or below is unreadable; more out (good + second + remnant + weighed scrap + declared process loss) than in is unreadable | SAT-D326 (2) / #66 6857496471 (2), URT-D40 |
| Open order → pending (`order_not_closed`) | SAT-D317 (1) |

- **Goldens** (`ProductionReceiptCostCalculatorTests`):
  - 1000 kg × 40 TL; 900 good + 50 second quality; 50 kg scrap × 10 TL → 39 500 / 950 = 41.578947… TL/kg.
  - 500 kg × 40 + 500 kg × 50, 400 kg of the 50 TL lot returned → net 25 000 / 600 = 41.67 TL/kg; a 43 TL/kg scrap price stops.
  - 1000 kg × 40; 900 good, 50 remnant, 50 kg scrap × 10 TL → remnant 2 000 TL, (40 000 − 2 000 − 500) / 900 = 41.67 TL/kg.
  - 1000 kg × 40 TL; 900 good + 50 second quality; 30 kg scrap weighed in October × 10 TL and 20 kg in November × 12 TL (each at its own month's price; the prices are test values) → (40 000 − 540) / 950 TL/kg.
- Fail-closed: an unreadable answer (issue cost, setting, scrap price, mass, overflow, invalid input) carries no amount and wins over a missing scrap price. Sums run in id order, so the input order never changes the result.
- **Not here (port contract / NEEDS-SINAN):** the rounding stage and remainder (SAT-D265), the currency and money type, a zero-cost issue (SAT-D297), WIP and the measurement correction (the DEC-PRDCT-006 items, still open in URT-D46 (6)), a reopened order, the per-coil rule of URT-D42, who enters the scrap price and the business date / time zone that places a weighing in a month.

## Behaviour kept on purpose — Business decision pending

- ~~One approved plan can open more than one order~~ — decided by Sinan (URT-D1, "tek plan = tek emir"); since U2-a a second order for the same plan is refused (`manufacturing_plan_order_exists`), pinned by `ReadOnlyViewTests.One_approved_plan_opens_exactly_one_order`.

## What this module is not

- No stock movement, lot or label: Inventory owns those.
- No trim/kerf value, tolerance number, template, rounding stage or roll-substitution policy. The only formulas are the five process engines (MFG-6…9, DEC-PRDCT-001's order complete), the mass-balance calculator (MFG-BAL) and the production receipt cost calculator (MFG-COST) above, and every parameter is supplied to them.
- No UI beyond the order screen and its list (MFG-UI, MFG-ORD); HTTP since MFG-API, persistence since MFG-5 (above).
- No planning or capacity on top of the engines yet, and the production receipt cost (MFG-COST) is not wired to an order: each engine's plan slice (the #342 pattern) comes with its sources.

## dependency_wait

- **Real stock movement** for issue/return/output and label identity: Inventory on main.
- **T15 integration with Inventory** (ÜRÜN #280 Not-1, as the Inventory owner):
  - an `InputIssue` is met by an Inventory `Issue` movement and an `OutputDeclaration` by a `Receipt`; the MFG fact and the Inventory movement are written in **one transaction**, so "Manufacturing recorded the issue, Inventory refused it" cannot happen (the same principle as the T09 acceptance share);
  - a **blocked** parent roll, or one whose document is still pending (Ö3 flag), is checked **before** the MFG fact is recorded; Manufacturing does not know about blocks and must not, the integration asks Inventory first;
  - **subcontract / customer-owned goods:** the output's owner and custodian are inherited from the parent roll's Inventory position; Manufacturing does not choose them (which is why it carries no owner).
- **Command surface:** the verifier's refusal is mapped and its snapshot retained by the command handler that records a fact; nothing binds it to the domain methods yet.
- **Ö7 profile**: approved tolerance/formula numbers and the "reason + single approval" exception path with a named approver. Until then every non-zero difference keeps the order open.
- **Known cost**: its money shape (a currency identity, not a code string) comes with T25/Finance.
- **Estimated facts**: every fact here is an actual measurement; R6's actual/estimated distinction arrives with the first estimated source.


### Queue permission follow-up (URT-D106)

`manufacturing.plans.reorder` is registered company-wide and granted to no role. URT-D106 supersedes URT-D101 for
manual queue movement; priority-score entry remains under `manufacturing.plans.approve` (URT-D103). W8 connects the
separate reorder capability to its endpoint and controls; shell provider version is 1.12.

# W7 — URT-SC33 priority and queue

URT-D97/D103 stores a signed Int32 priority score (technical default zero, higher first) in append-only
`manufacturing.PlanPriorityVersions`, under the existing `manufacturing.plans.approve` permission. Every write carries
the plan version and the independent priority revision, a reason, audit context and ADR-011 idempotency. It does not
change plan content or invalidate approval. The parent update participates in the plan's optimistic concurrency fence.
The real work-center queue and termin suggestion read this stored score and the remaining input kg; URT-D107 exposes
over-plan output as a non-blocking flag with zero remaining kg. W8 implements the subsequent URT-D110 manual-order answer.

Migration `20261116184005_AddManufacturingPlanPriorities` was generated with `dotnet ef`. Up is DDL only. Down first
refuses with **THROW 51943** while any priority history exists (forward fix), then drops the empty table. SQL guard,
persistence-model, command, HTTP and UI acceptance sources are written; runtime acceptance is **NOT_RUN** in this wave.

URT-D35's optional `planAllocationShortfall` problem extension contains only the refused owner snapshot's company,
plan, label, product, observed label version, requested/available/missing kg and proven single free position. It is
never persisted or replayed. The initial approval and reapproval screens display it separately from a fresh advisory
read. Inventory's host mapping and central OpenAPI schema are integrated by the train owner after the Inventory owner
commit; without that mapping the unchanged code-only refusal remains valid and no quantity is fabricated.

## W8 — URT-SC33 persisted manual queue (URT-D110)

The real queue and termin suggestion use the same persisted sequence once a manager moves an existing queued plan.
Existing relative order survives due-date and priority changes. An arriving eligible member is inserted before the
first existing member whose current automatic key is later (termin, score, creation moment, plan id). Thus B20→A10
plus C15 becomes C→B→A. Departed members leave the current sequence; immutable prior snapshots retain the history.
A draft target is placed by the same arrival rule only in the read result and never becomes a saved queue member.

`POST /api/v1/manufacturing/plans/{planId}/work-center-queue/reorder` needs both plans read and the separate reorder
permission, expected plan version, independent expected queue revision, reason and an idempotency key. The command
owns a Serializable transaction; its sequence, audit and exact ADR-011 response commit together. All ordinary
membership mutations synchronize existing manual queues inside the same Manufacturing owner or Inventory host
transaction. A failed membership save rolls back the business write, and a concurrent revision loser adds no snapshot.
No permission grant, role assignment or cross-module write bypass is introduced.

Migration `20261116210842_AddManufacturingManualQueues` was generated with `dotnet ef`; it creates append-only,
company-filtered `WorkCenterQueueVersions` and `WorkCenterQueueEntries` with composite owner foreign keys and unique
sequence/member constraints. Up is DDL only. Down first refuses with **THROW 51946** while either table has history;
an empty store may roll back. Unit, real-SQL/HTTP and frontend acceptance sources are written; runtime is **NOT_RUN**.

### URT-S8 reasoned reopening and close history (URT-D32/D36/D56/D77/D81)

`POST /api/v1/manufacturing/orders/{orderId}/reopening` requires orders read and the separately registered
`manufacturing.orders.reopen` permission, expected order version, reason and idempotency key. It asks Accounting's
existing period-status port for the close's Europe/Istanbul business day and rechecks the period and captured authority
immediately before staging. Missing, closed, unreadable and denied period outcomes remain distinct. URT-D81 permits
legacy output-above-input orders to enter this same controlled reopening path before an approved weighing correction.

Every reopen appends its prior close header and reasoned reopening; a subsequent close adds another closure decision
instead of replacing the first. Current corrected facts are not used to re-evaluate an historical close. The store
requires the Inventory-owned shared transaction so reopening and the prior cost-generation reversal cannot split.
The shell control remains staged until the actual Inventory generation participant is composed; no missing cost or
unstamped movement is converted into a successful zero or today's average. The frontend freezes an ambiguous request,
including reason, version and key, across reload and repeats only that exact request.

Migration `20261116214107_AddManufacturingOrderReopenings` was generated with `dotnet ef`. It adds company-filtered,
append-only `OrderReopenings` and expands the closure-decision key by `OrderVersion`. Up is DDL only. Down's first
operation refuses with **THROW 51951** if reopening history or multiple close generations would be lost; an empty
history with a single legacy close per order remains reversible. Registration adds no grant, role or Critical flag.
# Cost generation history — URT-S8 / URT-D36, URT-D56, URT-D58, URT-D67

`20261116232039_AddManufacturingCostGenerations` adds company-scoped, append-only cost evidence for each physical close.
Pending/unreadable results carry no fictional money; later recognition retains the generation identity and appends a revision.
Reopening records the Inventory owner's exact reversal before a second close creates a new generation.
Down guard **51960** refuses while any generation history exists (forward fix); an empty table may be dropped.

### Actual non-kg consumption — URT-SC36 / URT-D45, SAT-D327

`GET/POST /api/v1/manufacturing/orders/{orderId}/non-kg-inputs` reads the company's actual consumption history and
records the material description, kind, unit, exact decimal-text quantity, UTC time and reason. The existing
`manufacturing.facts.record` permission writes; orders read releases the history. Painting-engine estimates are never
actual consumption. These facts create no duplicate Inventory movement and apply no non-kg money or mass conversion.

Facts are append-only. A correction references the still-active original fact in the same company/order and unit;
the previous quantity is retained. A zero replacement can correct a mistaken entry without deleting it. The expected
order version fences close/cancel; an independent expected consumption revision serializes writes. The parent metadata
update is explicitly marked modified even for a fixed clock. Fact, audit and ADR-011 reply share the owner transaction.

The cost composition source reads this actual history and snapshots it in cost evidence. Only active, nonzero facts
enable the existing paint/non-kg cost-exclusion notes; no provider is never treated as a proven empty history.
Migration `20261116234916_AddManufacturingNonKgInputFacts` was generated with `dotnet ef`, including same-company order
and self-replacement foreign keys. Up is DDL only; Down first refuses with **THROW 51963** while any fact exists.
No database was changed. Unit, SQL/HTTP and frontend test sources are written; runtime is **NOT_RUN**.

Original foreign-cost provenance may be a normalized integer ratio when a purchase-unit conversion is not a finite
decimal, for example `1 / 3` per kg. The calculator and report retain that exact ratio and the exact kept-quantity
foreign amount; their scalar fields are null. Existing finite-decimal currency lines retain their previous JSON shape.
Actual issue TL/USD moving-average stamps remain authoritative; foreign ratio times FX is never substituted for them.
No new rounding, tolerance, money policy or migration is introduced by this display evidence.

### URT-S4 — explicit paint owner references (URT-D25)

Paint selection now captures Product membership and Product/Membership/Source versions, the active Cari Supplier party/account and versions, and an optional Settings PaintColor/version. Product names, free text and steel taxonomy never prove paint membership. An absent process spec remains an incomplete draft; a submitted Paint spec and its approval/reapproval require genuine owner validation. The optional color note is not a Settings master. No new Manufacturing permission or role grant is introduced.

Creation content and each revision retain an immutable nullable `PaintSelectionJson`. Old free-text content remains readable; an absent typed selection preserves the old request/content hash shape. `20261117014136_AddManufacturingPaintSelections` was generated by EF CLI. Up changes only additive nullable schema/checks. Down's first SQL refuses with **51976** while either creation or revision carries a snapshot, before any constraint/column removal (forward fix). Real-SQL guard/history/company isolation and HTTP/DOM/unit sources are present; runtime **NOT_RUN**.

Host registration: `IManufacturingPaintSelectionSourceV1` → `ManufacturingPaintSelectionSourceV1`. The catalog is `GET /api/v1/manufacturing/references/paint-selections?q=...` on the existing company-wide PlansWrite scope; the existing authorized Cari source keeps its own read fence. Central composition, OpenAPI, recovery and architecture/relational inventories are integration work.

### AK-7 — output piece count (URT-D112, KLN-D119)

A counted product's output is declared with its piece count and the weighed kg (`DeclareInventoryOutputRequestV1.PieceCount`).
The command asks the Product owner (`IProductTheoreticalKilogramsPerUnitReadPortV1`, Settings piece identity): a found
figure makes the product counted (pieces required, `manufacturing_output_pieces_required`). AG-020: for a family counted in
pieces (tube, profile, long product, mesh) this holds whatever units the card names; in any other family a card without
the piece unit makes it uncounted (pieces refused, `manufacturing_output_pieces_not_applicable`). A counted product whose card
gives no figure (no dimension, weight-table row, unit profile or policy, or a family Product has no
kg/piece formula for, e.g. flat bar, angle or solid bar), or whose weight rows conflict, is declared all the
same with its pieces and weighed kg: the theoretical kg per piece stays empty (never guessed, zero or derived from the
weighing), the read shows the real kg/piece and no deviation, the audit says `deviationCalculable: false`; an
unreadable owner answers 503. The theoretical kg per piece and its source versions are captured on the fact (snapshot).
Cost stays per kg (`ProductionReceiptCostCalculatorV1` unchanged). A correction names the pieces it takes back
(`CorrectOutputRequestV1.PieceCount`, zero allowed); the net kg and net pieces reach zero together. The order read lists
counted outputs (`OrderViewV1.OutputPieces`) with real kg/piece (BAL-006), deviation kg/piece and percent
(`OutputPieceDeviationCalculatorV1`, ASSUMPTION-AK7-1 display scale); no threshold is applied (URT-D51 (5) open).
Migration `20261122095554_AddManufacturingOutputPieces` (EF CLI) adds nullable columns and checks only, no backfill; Down
first refuses with **THROW 52061** while a counted output or counted reversal exists (forward fix). SQL tests are written;
runtime **NOT_RUN** locally. Migration `20261222195520_AllowManufacturingOutputPiecesWithoutTheoreticalKg` only widens
`CK_Facts_OutputPieces` for a counted output without a theoretical figure; Down refuses with **THROW 52658** while one exists.

AK-7b: the host (`ManufacturingInventoryReturnOutputHost`) hands the fact's pieces to Inventory in the same transaction —
`InventoryManufacturingOutputRequestV2.PieceCount` opens the output label with pieces + weighed kg and
`InventoryManufacturingOutputReversalRequestV1.PieceCount` takes the corrected pieces back from it; an uncounted output or
correction sends none, so every earlier request and fact keeps its hash. The output product selector
(`GET /api/v1/manufacturing/references/output-products`) answers each candidate's `pieceCounting`
(`Counted` / `NotCounted` / `SourceMissing` / `Unavailable`) from the same Product owner port by the declaration's own rule
(`ManufacturingOutputPieceCountingRuleV1`), so the form shows the piece field only for a counted product; the declaration
still decides on the server. `SettingsHostWiringTests` proves the real host hands `ManufacturingCommandService` the port.
Still closed: a production **input** issue/return from a piece-tracking label (Manufacturing sends no piece count for
inputs, so Inventory refuses it fail-closed), and the deviation threshold (URT-D51 (5) open; ASSUMPTION-AK7-1 is a
reversible display scale only).
