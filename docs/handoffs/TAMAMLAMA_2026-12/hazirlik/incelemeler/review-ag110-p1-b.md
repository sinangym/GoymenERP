REVIEW claude/pay-talep-kilit-20261220 ac84098f0623f3a4695d059f0550759aa45f84d4 VERDICT: CHANGES

Reviewer: independent K3 reviewer, part 1 of 2 (backend domain, application services, stores, migrations, CHECK constraints,
Logistics hold read port, order version fence, maker≠checker). Read-only: no build, test, SQL, push, commit or GitHub write.

## Kapsam
- Range 507943f12443005ab258921eb249856eb6a6723d..ac84098f0 (20 commits, 55 files, +22222/−10). Detached checkout at
  /tmp/claude-0/s/957463723222/scratchpad/rv-ag1b, HEAD verified = ac84098f0623f3a4695d059f0550759aa45f84d4.
- Read in full: SalesContractCommitment.cs (domain), SalesShipmentRequestLedger.cs (domain, HoldOf/RevisionInForce),
  SalesOrderDraft.RevisionWithdrawal.cs, SalesContractCommitmentService.cs, SalesShipmentRequestService.cs,
  SalesDraftService.RevisionRequestFit.cs, SalesDraftService.RevisionWithdrawal.cs, the SalesDraftService.cs diff,
  SalesStore.ContractCommitments.cs, SalesStore.ShipmentRequests.cs, SalesStore.RevisionWithdrawal.cs,
  SalesShipmentRequestHoldReadPort.cs plus its contract, SalesContractCommitmentRegistration.cs, both migration bodies
  (Up/Down), the CHECK constants (SalesDbContext.ContractCommitments.cs, SalesDbContext.ShipmentRequests.cs), the write-guard
  diff in SalesDbContext.cs, the Identity.cs / ISalesOrderDraftStore.cs / SalesStore.cs diffs, and the scenario doc
  AG110_BAGLANTI_TALEP_SENARYOLARI.md.
- Checked for consistency only: the two Designer.cs files and the ModelSnapshot. The CK_ContractAllocationRevisions_Facts text is
  the same in both designers, the snapshot and the C# constant. No hand-written hash seen.
- Skimmed (test names, and the diffs of SalesPersistenceModelTests/SalesOrderDraftApprovalTests): every new unit test file.
- NOT read or verified: Api endpoint files and contract DTO files beyond the [FromServices] lines (part 2), the frontend, the
  release-knowledge note, the R18 .sql script body, the EF Designer bodies beyond the CHECK lines, pre-existing
  SalesDraftService approval/store paths (UpdateDraftDecisionWithFenceAsync, SaveAsync exception mapping, tenant query-filter
  loop). I assumed those behave as their comments say. Nothing was compiled or run, so I make no claim that it builds or that
  the tests pass.
- Decisions: docs/decisions has no AG-110 entry. AG-079/AG-109/SAT-D314/KLN-D65 appear in SINAN_KARARLARI_2026-11-12_SATIS_EK60.md,
  _2026-11-15_DALGA2_EK6/EK13.md and _2026-11-12_STOK_F017_EK.md; I did not re-read them line by line. The AG-110 rulings (C1–C10,
  R6–R18) were taken from the branch's scenario document, which relays them through the coordinator.

## Bulgular

### P1-1 — Shipped quantities recorded in a different unit are silently counted as 0 (fail-open on quantity floors)
- Files:
  - SalesShipmentRequestService.cs:143 (`shippedByLine.TryGetValue((orderLineId, line.UnitId))`), :246 (no per-entry validation)
  - SalesContractCommitmentService.cs ReleasesAsync (`.Where(item => ... && item.UnitId == commitment.UnitId)`)
  - SalesContractCommitmentService.cs IncreaseApprovalFactsAsync (`shippedRaw`, same filter), FiguresAsync (same filter)
- The port contract (ISalesOrderDeliveryReadPortV1.cs:20-22) groups totals "by the Sales order line and the unit it was recorded
  in", so another unit is a legal answer. The house precedent fails closed on it: SalesDraftService.DeliveryProgress.cs:149-153
  throws DeliveryAnswerInvalid when a positive shipment is recorded in a unit other than the order unit. These new consumers drop
  such entries instead. They also do not reject negative quantities, entries for lines the order does not have, or overflow.
- Scenario A (shipment request): a 20 t line has a 10 t request and 5 t shipped, but Logistics recorded it as 5000 kg. The service
  computes shipped = 0, and WithdrawRemainder sets the request to 0 with Delta −10, although 5 t were shipped against it. The line
  then accepts new requests for the full 20 t: 5 t shipped + 20 t requested > 20 t line. That breaks the "same quantity never
  requested twice" invariant. Revise can likewise go below the shipped part.
- Scenario B (bağlantı): a closed line is bound at 20 t and shipped 15 t (recorded in kg). The release keeps min(20, 0) = 0 and
  returns 20 t to the bağlantı remaining, so the 15 t already delivered under the contract no longer count against T.
- Scenario C (increase approval): the R8 over-shipment check (`Shipped > LineQuantity`) sees 0 and passes.
- Fix: one shared validator, the same as DeliveryProgress.cs:125-168:
  - a positive shipment in a foreign unit, a negative or overflowing figure, or an unknown line makes the answer invalid;
  - shipment request commands answer 503 (or 409 problem);
  - the increase approval answers IncreaseRecheckUnavailable("shippedQuantity");
  - releases are skipped (nothing guessed) or the command answers 503;
  - figures show null.
  Add unit tests for each consumer with a kg entry on a t line.

### P2-1 — S16 (binding, 20 Dec) is not implemented: decreasing or withdrawing an allocation is unchecked against open requests and shipped quantity
- Files: SalesContractCommitment.cs:420-487 (Revise downward, Withdraw); SalesShipmentRequestLedger.cs:280 (the determination cap
  applies only to `Delta > 0`); SalesShipmentRequestService.cs:133-139 (DeterminedQuantity is read outside the store call).
- Scenario: Ü = 20 t with 18 t of open requests. ReviseAllocation to 10, or Withdraw, is accepted, leaving 18 t requested against
  a determination of 10 (or 0). The S16 example (18 t open, share cut to 10 t) must be refused.
- No shipped floor either. On a fully bound 20 t line with 15 t shipped, Revise to 10 is accepted, Ü−S becomes −5 and the
  bağlantı reopens 10 t. ReleasesAsync, by contrast, keeps min(alloc, shipped).
- The order fence does not serialize the race. FenceOrderAsync compares only the business `Version`, which a fence write does not
  move. A request whose service read Ü before a committed decrease re-reads the order inside its own store call, sees the same
  Version, and saves against the stale Ü. This is exactly the "counter-ledger version condition + line lock" of S16.
- The scenario doc lists this as "R12 madde 3 — yazma izni yok". At this head the binding decision is therefore unmet. It must
  land, with a real-SQL race fact, before this chain reaches main.

### P2-2 — C8 deviation: after a rejection, the changed line stays held
- Files: SalesShipmentRequestLedger.cs:465-501 (HoldOf); SalesOrderDraft.cs:823-844 (Reject keeps the rejected line values and
  reverts only removals).
- Scenario: B is approved at 20 t, the pending revision sets B to 25 and is rejected. ApprovalState is Rejected and the current
  line still reads 25 ≠ archive 20, so HoldOf returns LineRevisionPending. B can take no request or bind, the hold port reports it
  as held, and the message says it waits "revizyon karara bağlanınca" although the revision has been decided.
- C8 says the old approved B line stays in force unchanged. Only the preparer's C9 withdrawal unblocks B. If the preparer is gone,
  B is stuck.
- Fix: in Rejected state, treat a line that differs only by the rejected values as open at the archived quantity (LineQuantity =
  archive quantity), or have Reject restore the line values. Either way, record the choice as NEEDS-SINAN/ASSUMPTION and add a
  test.

### P2-3 — C4: HoldOf's "common terms" set is narrower than the approved header snapshot
- File: SalesShipmentRequestLedger.cs:485-491.
- HoldOf compares PartyId, CompanyAccountId, CurrencyId, DueTerms and MoneyProfileId. It ignores DeliveryAddress, Contact,
  SalesOwner and BuyerTax, all of which RevisionHeaderSnapshot carries and API-04 re-approves.
- The same branch's WithdrawPendingRevision (SalesOrderDraft.RevisionWithdrawal.cs:70-74) treats all of them as header changes,
  so the code disagrees with itself.
- Scenario: a pending header revision changes the delivery address or the buyer tax situation. Every unchanged line answers None,
  takes requests and binds, and the Logistics hold port answers None as well. C4 says every line waits when another common term
  changes.
- Fix: compare the full RevisionHeaderSnapshot (one shared predicate with the withdrawal) and add a test per field.

### P2-4 — Forward-fix Down guards 52621/52622 have no test
- No unit test pins the guards (SalesPersistenceModelTests has the house pattern "…its down refuses with 51xxx first" for every
  earlier migration; the diff only adds the two names to the migration order list).
- There is also no real-SQL Down test, and no write-guard test for the new rows: ContractCommitmentRow/ShipmentRequestLedgerRow
  column lists, and the append-only revision and attempt rows.
- Mutation check: deleting the THROW block or widening the guard list breaks no test.
- Unlike the neighbouring K3 tables (TR_ContractAttempts_Guard and others), the new append-only tables have no SQL guard trigger,
  so append-only rests on the application write guard alone. That is acceptable only if it is deliberate and recorded.

### P2-5 — Mapped endpoints have no DI registration in the production composition (cross-area, for part 2)
- SalesEndpoints.cs maps MapContractCommitmentEndpoints and MapShipmentRequestEndpoints.
- AddSalesContractCommitmentsAndShipmentRequests is called nowhere (grep over src/), so the [FromServices]
  ISalesShipmentRequestService and ISalesContractCommitmentService parameters resolve to nothing. Every such call is a 500, not a
  503 problem.
- C5 (`WithRevisionRequestFit`) is also uncomposed. That is harmless while no requests or allocations can be written, but the
  two must be switched on together, in the same commit.
- Either gate the Map* calls behind the same composition or register in this branch. Add D1 (DI composition) as an executable
  test, not only a scenario row.

### P3
1. SalesStore.ContractCommitments.cs, FindLineDeterminationAsync: a withdrawn or released allocation returns 0, not null.
   - Effect: the line can then take no new shipment request at all (cap 0) until it is re-bound.
   - The R6 doc says "null = not bound". Decide whether a withdrawn determination means "unbound" (null) or "nothing determined"
     (0), and test it.
2. SalesDraftService.RevisionRequestFit.cs:47-56: C5 compares `line.Quantity.Value` with ledger/allocation totals without
   comparing units or product.
   - If a revision can change the order unit or product on the same line id (HoldOf and the withdrawal both check this), the fit
     passes across units, and the allocation keeps the old ProductId (stale "ürün belirleme").
   - Fix: refuse when the unit or product changed and requested/determined > 0.
3. SalesShipmentRequestHoldReadPort.cs:51 catches only SalesDraftStoreException/InvalidOperationException.
   - Any other exception propagates, which contradicts the contract's "never throws for a store problem".
   - It is still closed for the consumer, but the contract text should match, or catch more broadly (excluding cancellation).
4. SalesContractCommitmentService.ReleasesAsync's comment says an order that no longer exists is released to 0, but the code
   `continue`s.
5. Once a commitment holds more than MaximumOrdersChecked active orders, every allocation command returns 503, withdraw included.
6. The increase approve/reject permission is unregistered (503 by design, NEEDS-SINAN). Meanwhile a pending proposal blocks new
   proposals, and nothing withdraws a proposal.
7. After a C9 withdrawal, `RevisionInForce` returns (Revision N, approval of N−1). A later bind's CoveredByOrderRevision = N names a
   revision whose approval facts are N−1's. This is evidence ambiguity in the audit trail.
8. ShipmentRequest Revise downward on a line whose quantity is now below the requested total fails the `> LineQuantity` check even
   though it reduces. Only WithdrawRemainder can repair this. Gate the line check on `Delta > 0`.
9. The ISalesShipmentRequestReadPortV1 items carry no order/line state or hold, and requests of a cancelled order stay open in the
   ledger. A future planning consumer must cross-check. No consumer exists yet.
10. The domain's AboveDetermination refusal is not recorded under the key, while the other 409/422 refusals are. Retries
    re-evaluate. Minor inconsistency.

## Doğrulandı (iyi)
- One save per command (ledger, revisions, attempt, audit).
- Replay comes before any read; same key with another payload → 409; a terminal refusal is replayed.
- The order fence is applied after domain acceptance (R12), so refusals do not touch the order row.
- Version is a concurrency token and RowVersion is set on both ledgers.
- The write guard excludes concurrency tokens and lists only the moving columns.
- Maker≠checker on the increase is enforced in the domain (RequireDecidable) and in SQL (CK_…_MakerChecker, BIN2).
- R8/R18 cover evidence: domain (approver ≠ actor and ≠ submitter) and CHECK (both NOT NULL on Delta > 0, neither on Delta < 0).
  The constant, migration, designers and snapshot are identical.
- Down for both migrations refuses with THROW before any drop while data exists.
- CompanyId: RequireResolvedCompany, tenant rows, RequireCompany on store. Cross-module: Sales writes only Sales tables
  (Drafts.UpdatedAtUtc touch for the fence); Logistics/Inventory are read through ports.
- C9 withdrawal: preparer only, CA-required refused, header/line-set change refused, floors are read inside the store callback
  (fail-closed 503), and the version token decides the race with the approval.
- ReadDeliveriesInBatchesAsync verifies every batch (count, ids, company).

## Karar uyumu
- S15 (remainder approval releases future supply allocation in the same transaction; PhysicalReleaseUnavailable): NOT in this
  range. No remainder-approval/ReduceForAcceptedRevisionAsync change is present (the doc lists it as "R12 madde 6, yazma izni
  yok"). It cannot be judged here and is not implemented at this head.
- S16 (open requests ≤ new share; counter-ledger version condition; line lock; KLN-D65 pattern): NOT implemented. See P2-1. The
  existing order fence does not provide it.
- S24 (R18's 17 SQL samples and S5 as real-SQL facts in tools/relational_inventory/sales.txt): NOT at this head. Only
  Scenarios/R18_ContractAllocationRevisionFacts.sql exists (not run: no Docker), and sales.txt is unchanged. Per the brief this is
  expected on the train, not a finding against this head.
- Orchestration interpretation ("a remainder change approval cannot go below the open requests or the bound share → 409
  sales_revision_conflicts_requests; SAT-D314's allocation refusal must not return"):
  - What C5 does: it refuses an approval when a line's new quantity < requested total or < determined share, and when a removed
    line still carries requests or a share (RevisionRequestFit.cs:47-67), with 409 sales_revision_conflicts_requests. It does not
    reintroduce a physical-allocation refusal; the stock-allocation checks are absent from this path.
  - It applies to the revision approval and customer acceptance (CompletesRevision), not to a separate "remainder change"
    approval, which this range does not touch.
  - Conflict check: consistent with C5 and S16 = b (both forbid going below open requests or the bound share). I see no conflict
    with SAT-D314 in this range.
  - Caveats: the check is off until composed (P2-5); it compares the requested total including shipped parts (stricter than
    "open"); it ignores unit/product changes (P3-2); and it runs outside the decision transaction. The approval-side window is
    acknowledged in R12 and is benign only because changed lines are held by HoldOf.
- AG-110 C2/C3 for Logistics loading/definite shipment: the hold port exists, but there is no Logistics consumer in this range, so
  loading and shipping are not yet held. The scenario doc acknowledges this.
- C4: partial (P2-3). C8: deviates (P2-2).

## Hafıza için not (source: this review only)
- None proposed. The user-memory index was available but no note bore on this review area.
