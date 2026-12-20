REVIEW claude/kalan-gelecek-tedarik-20261220 f5585e3fe2cd30ee4b67e78d74f27b97d731c880 VERDICT: CHANGES

## Scope
- Range: 507943f12443005ab258921eb249856eb6a6723d..f5585e3f, 13 files. The range has 4 commits, not 2. Two of them come from main: the 7040b66c merge and e0917ca4 (#1473, vite 8.3.7). The two S15 commits are 4c86f7d9 and f5585e3f, and they touch 11 files (+469/−40). The frontend package.json and package-lock.json changes come from #1473 on main, not from S15. I did not review them as S15 code.
- Code I read beyond the diff:
  - SalesDraftService.RemainderDecisionSafety.cs: the serializable decision boundary, used in production through WithRemainderDecisionSafety in SalesModuleExtensions.cs:74
  - SalesStore.RemainderDecisionSafety.cs (SaveRemainderDecisionAsync and the boundary's catch/commit logic) and RemainderDecisionReadFenceAsync
  - SalesFutureDemandReductionHostParticipant.cs, in full
  - Inventory: InventoryFutureAllocationPorts.cs (EnlistAsync and the ReleaseAsync session) and InventoryFutureAllocationPorts.DemandReduction.cs (ReduceDemandAsync)
  - FutureSupplyDemandReduction.Plan
  - The accepted-revision caller at SalesDraftService.cs:1110-1160, to compare semantics
  - SalesEndpoints.cs, the remainder endpoint metadata
- Not verified (the brief forbids build, test and SQL runs): whether the code compiles, whether the 2 new SqlServerFacts and 5 new unit tests pass, and whether existing tests still pass. One risk here: the DecisionSafety SQL tests' RemainderScope now composes the real host participant and the DI Inventory release port. Every existing SQL test that approves a reduction therefore reaches the Inventory ReduceDemandAsync path, including the physical/base-unit allocation reads. I read nothing that would break them, but I did not run them.

## Findings

### P2-1: the remainder decision endpoint does not document the problem codes it now returns
- Where: src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs:670-673 (MapRemainderDecisionCommand) and 617-619 (Request).
- Scenario: a reduction approval on a line with a physical allocation now returns 409 `inventory_future_allocation_physical_release_unavailable`. It is recorded and replayed, from SalesDraftService.RemainderChange.cs:199-205. The approval can also now return:
  - 409 `inventory_future_allocation_version_conflict`, `…state_conflict`, `…concurrent_change`, and the Sales/Purchase line busy codes (non-terminal, :207-211)
  - 422 `…release_selection_invalid` and `…unit_conversion_unavailable` (the terminal path keeps 422)
- The endpoint metadata still lists only VersionConflict, StateConflict, RemainderBlocked, SameKeyPayloadMismatch and ConcurrentChange for 409, and validation_failed and ApprovalReasonTooLong for 422.
- Meanwhile `sales_remainder_blocked` is no longer produced by any remainder command (Request, Approve or Reject), but it stays documented.
- Why this is not a pin issue: the metadata is source code. Regenerating OpenAPI at the start of the train will still produce a wrong contract.
- Fix: in the decision mapping (approve; reject asks no owner), add `.. FutureDemandConflictCodes` and `FutureDemandUnprocessableCodes`, following the accepted-revision pattern at :530-534. Remove `RemainderBlocked` from the Request and decision 409 lists. The OpenAPI pins are then regenerated in the train.

### P3-1: rolling back to the savepoint can hide the original error
- Where: SalesStore.cs, the `catch { await boundary.RollbackToSavepointAsync(...); throw; }` around the release.
- Scenario: a deadlock (1205) or another error that aborts the transaction inside Inventory leaves the SqlTransaction finished. RollbackToSavepoint then throws InvalidOperationException, and the original exception is lost.
- Effect: the boundary does not classify it as a deadlock or lost race, so there is no retry. The result is 503 `owner_reference_unavailable`. This fails closed and nothing is written, but the diagnosis is lost.
- Suggestion: check whether the transaction is still alive (for example, a SqlTransaction whose Connection is not null) before rolling back. If the rollback throws, wrap both errors in an AggregateException or log them, and rethrow the original.

### P3-2: the host participant's revision check was loosened for every caller
- Where: SalesFutureDemandReductionHostParticipant.cs:36, `Revision < 1` became `< 0`.
- Effect: the accepted-revision caller always sends ≥ 1, so its guard is now weaker. Inventory never receives the Revision, so this has no functional effect, only less defense in depth.
- Suggestion: make the check depend on the reason text or a call-type flag: revision ≥ 1 for AcceptedRevision, ≥ 0 for RemainderChangeApproved.

### P3-3: the S15 decision is not recorded in the repository
- No file under docs/decisions/ contains AG-058-41 or a 20 December S15 decision, and `git grep` finds none.
- The code cites "S15 (Sinan, 20 Dec 2026; AG-058-41)". The PR acceptance gate requires a decision reference, so the decision file or record should be added in the train or the PR.

### P3-4: the release floor is read before the line locks
- `floor.Shipped` is read in beforeWrite, from the delivery owner and outside the Sales/Purchase line locks. The release runs later.
- If a shipment happens in between, the open quantity is calculated too high, so too little is released (over-reservation; it never releases too much).
- The accepted-revision path reads loading at the start of `within`, so its window is narrower but not zero.
- This is safe-direction drift. Note it; no change required.

### P3-5: count lines with physical allocation are always refused
- Inventory's ReduceDemandAsync refuses with a terminal 409 whenever there is any active BaseUnitAllocation, even if no release is needed.
- So approving a reduction on a count line that has a physical allocation is always refused, and the refusal is recorded under the key.
- This matches the old behaviour (count line + any allocation → blocked) and KLN-D32 (3) fail-closed. It is an Inventory rule, not something S15 introduced. Informational.

## What I checked and found correct
- **Arithmetic:**
  - open = new quantity − shipped, the same formula as the accepted path (SalesDraftService.cs:1150).
  - 100 kg / 40 shipped / 60 allocated: 100 → 80 gives open 40, 20 released. Cancel (quantity = loaded = 40) gives open 0, 60 released.
  - Plan: excess = physical + future − open. Future is released first, latest-arriving first. If future is not enough, the result is PhysicalReleaseUnavailable, with no partial write.
  - The real-SQL example (10 kg, 6 loaded / 4 shipped, 6 allocated, → 8) gives open 4, 2 released, and the assertion (4, 2) is correct.
- **Transaction:**
  - In production the release enlists in the boundary's SERIALIZABLE transaction (the EnlistAsync session does UseTransaction on the same DbTransaction). Inventory's audit and outbox are written in the same transaction.
  - A terminal refusal → rollback to savepoint → TerminalAsync records the terminal row in the same transaction → the boundary commits it because its filter `state.Saved && Terminal matches` holds. Result: no Inventory write remains, and the key replays the same answer.
  - A non-terminal or 403 error → the boundary rolls everything back and records nothing.
  - Before the release, the Sales ChangeTracker holds only the read row and line rows unchanged, with no staging, so the terminal save does not carry the half-done decision.
- **Own-transaction path** (no boundary; tests only): ReadCommitted, release before the save, and the `await using` disposal rolls back. The draft is read before the transaction, but the header version check in the save protects against a race.
- **Locks:** the host takes the Sales line lock first, then the union of purchase line locks in ascending order. Allocation creates share the same Sales line lock (KLN-D65 pattern). This holds no matter which path calls.
- **Permission fence:** the envelope uses bindings.ApprovePermission = OrdersApprove, which the host allows. The host revalidates authority before and after each step. No new permission and no role assignment (the human gate is preserved).
- **Idempotency:** a replay does not reach the owner (unit test: `Assert.Single(participant.Requests)`; real-SQL: one outbox Released event).
- **Problem-code mapping:**
  - terminal 409/422 → recorded, field `futureSupplyAllocations`
  - non-terminal → 409/503, not recorded
  - no owner composed → 503 RevisionImpactUnavailable
- **Turkish text:** the new `RemainderChangeApproved` text is a constant in a contracts file, the same pattern as the existing AcceptedRevision text.
- **Tests and mutation:**
  - If open = quantity (instead of − shipped), the unit theory fails (0.9 vs 1.8).
  - If withinTransaction is not passed, participant.Requests is empty, so it fails.
  - If the savepoint rollback is removed, the real-SQL refused test fails: Inventory's write would be committed with the terminal row, so the assertion (6, 0) and the outbox count of 0 break.
  - If the request path still checked allocations, `An_active_allocation_no_longer_refuses_the_request` fails.
- **Relational inventory:** the 2 new facts are in tools/relational_inventory/sales.txt, in ordinal order (Remainder_pending < S15_an_owned < S15_an_owner < SalesReport…), with ASCII names.
- **No hand-written hashes:** the diff changes no pin, fingerprint or hash files.

## Decision alignment
- **S15 = a: met.**
  - The release happens in the same SQL transaction as the approval.
  - The 100→80 example releases 20 and the cancel example releases 60.
  - A release that cannot be made leaves the approval incomplete: terminal → recorded refusal, non-terminal → 503/409.
  - A physical allocation gives PhysicalReleaseUnavailable.
  - No new permission or role assignment.
  - The allocation refusal (`sales_remainder_blocked`) was removed from the request and the decision, as SAT-D314 says ("not refused because of an allocation").
  - The OpenAPI metadata gap is P2-1.
- **S16 = b: not in this diff.** The share-reduction rule, the counter-ledger version condition and the line lock are not here. Expected in S16.
- **S24 = a: partial.** This diff adds 2 S15 real-SQL facts to sales.txt. The 17 R18 SQL examples and the S5 scenario are not here, which is outside this review's scope.
- **Orchestration interpretation (409 `sales_revision_conflicts_requests`): not implemented in this diff.** The code `sales_revision_conflicts_requests` does not exist in src/.
  - The SAT-D314 allocation refusal does NOT come back: the diff removes it entirely.
  - Does the interpretation conflict with the decisions? SAT-D314/S15 forbid refusing because of an allocation. A floor based on open requests or the linked share uses a different source (procurement request/share, C5 + S16) and does not contradict that text.
  - However, S15's text names only one reason for refusal ("the approval is not completed if the allocation cannot be released"). Adding a new terminal refusal to the remainder approval is a business-policy refusal that is not in Sinan's text. Under AGENTS.md (no silently locking an open policy), it needs either a Sinan answer (NEEDS-SINAN / #1189) or an explicit ASSUMPTION record. It also must not be built on any allocation read.
  - Verdict: no conflict with the decisions, but it is not a decision. It must not ship without its own record.

## Memory note
I used no memory notes for this review.
