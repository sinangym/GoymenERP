REVIEW claude/kalan-gelecek-tedarik-20261220 f5585e3fe2cd30ee4b67e78d74f27b97d731c880 VERDICT: CHANGES

## Scope
- Range 507943f12443005ab258921eb249856eb6a6723d..f5585e3f. The two S15 commits are 4c86f7d9d and f5585e3fe. The range also takes in the merge commit 7040b66cf, which brings in main e0917ca4 (#1473, a vite bump in package.json/package-lock.json). That merge is not S15 work and I did not review it.
- Files reviewed: 11 backend/test/inventory files.
  - SalesFutureDemandReductionHostParticipant.cs
  - ISalesOrderDraftStore.cs
  - SalesOrderFutureDemandReductionContractsV1.cs
  - SalesDraftService.RemainderChange.cs
  - SalesStore.cs (ChangeRemainderAsync)
  - SalesFutureDemandReductionHostParticipantTests.cs
  - SalesRemainderChangeSqlServerRelationalAcceptanceTests.DecisionSafety.cs and .FutureRelease.cs
  - SalesDraftServiceTests.RemainderFutureDemand.cs and SalesDraftServiceTests.cs
  - tools/relational_inventory/sales.txt
- Context I also read:
  - SalesStore.RemainderDecisionSafety.cs (the owned Serializable boundary)
  - Inventory InventoryFutureAllocationPorts(.DemandReduction).cs
  - FutureSupplyDemandReduction.cs
  - the accepted-revision caller in SalesDraftService.cs
  - SalesEndpoints.cs (remainder endpoint metadata and FutureDemand* code lists)
  - Program.cs (Inventory migrate at startup)
  - SAT-D314/D315 text in SINAN_KARARLARI_2026-11-12_SATIS_EK60.md
- NOT verified (per brief: no build, no test, no SQL):
  - Whether anything compiles.
  - Whether the 2 new real-SQL facts and the 8 existing DecisionSafety facts (now routed through the real host participant) pass.
  - What SqlClient/EF actually do with a savepoint on a doomed transaction (P3-1 is reasoned from code, not run).
- No pins are expected on this branch (GOV-D8/D9). I found no hand-written hashes.

## What is correct (checked in code)
- **Release in the same transaction.** In production (WithRemainderDecisionSafety) the release runs inside the owned Serializable decision transaction, under the "SalesRemainderRelease" savepoint. It runs after the domain mutation and its consistency check, and before anything is staged.
  - Release succeeds → Inventory writes and the Sales decision commit together.
  - Save fails later → the whole boundary rolls back, Inventory included.
  - Owner refuses terminally → rollback to the savepoint, then RecordRefusalAsync → SaveRemainderDecisionAsync(refusal). The boundary commits only the terminal attempt, because state.Terminal matches the refusal.
  - Non-terminal failure → the boundary rolls back fully and nothing is recorded.
- **The approval does not complete on any release failure.**
  - Participant not composed → 503 RevisionImpactUnavailable, not recorded.
  - Physical allocation → Inventory returns 409 PhysicalReleaseUnavailable. It does so before any write (BaseUnitAllocations check, or excess > future in Plan). It is terminal and recorded.
- **Arithmetic matches the decision.** Open demand = new quantity − shipped, the same as the accepted-revision path and the SAT-D314 measure.
  - 100 kg, 40 shipped, 60 allocated, reduced to 80 → open 40 → 20 kg released.
  - Whole remainder cancelled (quantity = loaded = 40) → open 0 → 60 kg released.
  - Inventory releases the latest supply first (KLN-D30). Physical is never released, which is the S15 interim (PhysicalReleaseUnavailable).
- **Fences and permission.** The envelope permission is sales.orders.approve, which the host accepts. The permission fence is re-checked before and after the owner call and inside the host. No new permission is introduced and no grant is made (S15 human gate respected).
- **Idempotency and the reject path.** A replay is answered before the store runs, so there is no second release. The reject path cannot pass a release callback (the store throws ArgumentException).
- **Concurrency with allocation create.**
  - The host takes the Sales line lock, then the purchase line locks in ascending order.
  - The Sales line update commits in the same transaction before the lock is released. So an allocation create racing the approval either commits before (and is seen and released) or waits and sees the new quantity.
- **Mutation check on the real-SQL facts:**
  - Remove the release call, or restore the old allocation block → fact 1 fails: (4,2) ≠ (6,0), or a 409.
  - Remove the savepoint rollback → fact 2 fails: the boundary commits the terminal attempt, so Inventory's 4/2 write would survive.
  - Compute open from delivered (2.5) instead of shipped (4) → fact 1 fails (0.5 released).
  - Restore the Revision < 1 guard → fact 1 fails with 503 (the order is on revision 0). The host unit test covers this too.
  - Drop the terminal recording → fact 2 fails (AttemptsAsync == 1 and the replay code).
- **Relational inventory.** sales.txt is sorted once comment lines are excluded. The class has 19 facts and all 19 are listed.

## Findings

### P2-1 — The remainder decision endpoint's contract does not declare the new owner answers, and still declares the removed one
- Location: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs:661-677 (MapRemainderDecisionCommand), plus :617-619 for the request endpoint.
- Scenario: approve a remainder reduction while a physical allocation is active, or an Inventory allocation/version conflict occurs, or the line or purchase lock is busy.
  - The service now returns 409 inventory_future_allocation_physical_release_unavailable, inventory version/state/concurrent-change codes, or sales/purchase line busy codes.
  - On a terminal owner 422 (ReleaseSelectionInvalid / UnitConversionUnavailable) it records and replays a 422.
  - The endpoint declares only VersionConflict, StateConflict, RemainderBlocked, SameKeyPayloadMismatch and ConcurrentChange.
  - Its WithIdempotencyContract is [200, 409]. A replayed 422 is not declared, unlike the accepted-revision endpoints, which use `hasFutureDemandReduction` → [200, 409, 422] plus FutureDemandConflictCodes and FutureDemandUnprocessableCodes.
  - sales_remainder_blocked can no longer be produced on request, approve or reject, but is still advertised.
- Effect: regenerating the OpenAPI document at the start of the train reproduces this wrong contract. The generated client and frontend decoder will treat the new codes as undeclared or malformed. This is a cross-module K3 contract.
- Fix: give the approve route the same metadata as the accepted-revision approval:
  - `.. FutureDemandConflictCodes` in the 409 list
  - FutureDemandUnprocessableCodes on 422
  - 422 in the idempotency contract
  - RevisionImpactUnavailable / inventory service-unavailable on 503 if declared codes are wanted there
  
  Also remove RemainderBlocked from the request, approve and reject routes (or keep it only if the frontend must still decode historical replays, and say so).

### P3-1 — A failure that dooms the transaction is replaced by the savepoint rollback's own exception
- Location: SalesStore.cs:2025-2031.
- Scenario: a deadlock (1205) or another transaction-aborting error inside the release. The host wraps it as a non-terminal 503.
  1. SQL Server has already rolled back the whole transaction, so the SqlTransaction is zombied and the savepoint is gone.
  2. `RollbackToSavepointAsync` then throws and replaces the original exception.
  3. RunRemainderDecisionAsync sees no 1205, so the designed LostRace retry is skipped.
  4. Its `RollbackAsync` on the zombied transaction can add a cleanup error, giving an AggregateException (500) instead of 503 or a retry.
- Data stays atomic; only the error classification degrades.
- Fix: skip the savepoint rollback when the transaction is no longer alive (`SqlTransaction { Connection: null }`, as the boundary already checks). Or rethrow the original exception with any rollback failure attached.

### P3-2 — The floor is read before the line lock, so "shipped" can be stale
- Location: SalesDraftService.RemainderChange.cs:188-191 and :330.
- The floor (shipped/loaded) comes from the Logistics read port in beforeWrite, before the host takes the Sales line lock.
- Scenario: a shipment recorded between that read and the release makes open = q − old shipped. Inventory then keeps up to Δ kg too much future allocation until the next reduction.
- This is the same pattern as the accepted-revision path and is conservative (over-reserve, never over-release while shipped only grows). Recording it only.

### P3-3 — Test gaps
- No real-SQL fact for the decision's "cancel the whole remainder → all future released" example; it is covered only by the unit theory over a fake store.
- No real-SQL fact with a real physical allocation (PhysicalReleaseUnavailable from the real Inventory check). Fact 2 injects the refusal after a write, which is good for the savepoint but not this path.
- No concurrency fact (allocation create vs. approval).

### P3-4 — The S15 decision is not recorded in the repository
- Code and comments cite "Sinan, 20 Dec 2026; AG-058-41".
- docs/decisions has no 2026-12-20 file and the string AG-058-41 appears nowhere under docs/.
- The PR acceptance gate needs a decision reference that resolves. Add the SINAN_KARARLARI record (or link the issue comment) before merge.

## Decision alignment
- **S15 = a: implemented, with P2-1 open.**
  - Release happens in the same transaction on approval ✓.
  - 100→80 releases 20, cancelling the remainder releases 60 (the arithmetic matches) ✓.
  - Approval is not completed when the release fails (503 non-terminal / owner terminal) ✓.
  - Physical allocation → PhysicalReleaseUnavailable (terminal, recorded) ✓.
  - No new permission or grant ✓.
  - The SAT-D314 allocation refusal on the request is removed ✓.
- **S16 = b: not in this range.** No share-reduction, open-request, counter-ledger-version or line-lock code was changed here. I did not evaluate it.
- **S24 = a: partly.**
  - The 2 new S15 real-SQL facts are in sales.txt, which is sorted and complete for this class.
  - The R18 17-example set and the S5 scenario are not in this range, so I did not verify them.
- **Orchestration interpretation ("a remainder approval cannot go below open requests + bound share → 409 sales_revision_conflicts_requests").**
  - It is not implemented at this head: no such check exists in the remainder path.
  - It does not directly contradict S15: S15 only forbids refusing because of allocations (SAT-D314's rejected option is "Sales refuses, release manually first"), and a request floor is a different floor.
  - But it is a new refusal policy that neither S15 = a nor S16 = b states explicitly. If "bound share" is a supply reservation, it comes close to bringing back the refusal SAT-D314 removed.
  - Under AGENTS.md (no guessed stock/policy), it should be confirmed by Sinan (NEEDS-SINAN) or recorded as an explicit decision before it is activated. It must not return the allocation refusal (sales_remainder_blocked).
