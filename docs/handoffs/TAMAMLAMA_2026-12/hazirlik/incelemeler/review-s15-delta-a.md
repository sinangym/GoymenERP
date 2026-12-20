REVIEW claude/kalan-gelecek-tedarik-20261220 dfd849c5cb33533b0ff21614d9de357b72a552ef DELTA VERDICT: CHANGES

## Scope
- Delta f5585e3f..dfd849c5: 1 file, src/backend/GoymenERP.Api/Endpoints/SalesEndpoints.cs (+11/-8). Read only; nothing was built, run or tested.
- To check which codes can actually come back, I traced these files at the head:
  - SalesDraftService.RemainderChange.cs: ApproveRemainder catch blocks :197-210 and ReleaseRemainderDemandAsync :303-
  - InventoryFutureAllocationHostPorts.cs: :215-385, including IsTerminal at :366-369
  - InventoryFutureAllocationPorts.DemandReduction.cs:47
- OpenAPI JSON regeneration is deferred to the train head (GOV-D8/D9). I did not count it as a finding.

## What the delta fixes (verified)
- **Approve route** (`releasesFutureDemand: true`):
  - 409 now lists Version/State/SameKey/Concurrent plus FutureDemandConflictCodes: inventory version_conflict, state_conflict, physical_release_unavailable and concurrent_change, plus the Sales and Purchase line busy codes.
  - 422 now lists validation_failed, ApprovalReasonTooLong and FutureDemandUnprocessableCodes (release_selection_invalid, unit_conversion_unavailable).
  - Every 409/422 code the approve path can raise is covered by these lists:
    - the line and purchase busy codes (host :227, :267)
    - ConcurrentChange (:281)
    - owner terminal codes VersionConflict, StateConflict and ReleaseSelectionInvalid (:313, :366)
    - owner non-terminal 409, such as PhysicalReleaseUnavailable from DemandReduction.cs:47 (host :375)
    - the rule 422s (:358-359)
- The 503 codes (RevisionImpactUnavailable, inventory service_unavailable) fall under ProducesErpServiceUnavailable, the same as the accepted-revision MapStateCommand. Consistent; not a finding.
- **Reject route** (default false): declares only Version/State/SameKey/Concurrent, validation_failed and ApprovalReasonTooLong. Rejection passes `null` as the release callback (RemainderChange.cs:195), so it cannot raise owner codes. Correct.
- **Request route**: `RemainderBlocked` removed from 409. The decision routes no longer declare it either. SalesDraftProblemCodesV1.RemainderBlocked stays only as a constant, which is harmless.
- No other routes or behaviour changed. The new optional parameter defaults to false, so other callers keep their metadata.

## Findings

### P2-1 (remaining part of the earlier P2-1): the approve route's idempotency contract still declares only [200, 409], not 422
- **Where:** SalesEndpoints.cs:663, `.WithIdempotencyContract(SalesDraftApiV1.StateCommandStatus, StatusCodes.Status409Conflict)`. The delta left this line unchanged.
- **Scenario:**
  1. Inventory answers a remainder reduction approval with terminal 422 `inventory_future_allocation_release_selection_invalid` (IsTerminal includes ReleaseSelectionInvalid, host :369).
  2. RemainderChange.cs:199-205 records it as the key's answer with status 422, because `exception.Status is 409 or 422`.
  3. The same key sent again replays 422 with the Idempotency-Replayed and original-correlation headers.
  4. ErpOpenApiContract.cs:1101-1107 adds those replay headers only for statuses in ReplayableStatusCodes. The generated contract therefore says a 422 is never a replay, while the server does replay one.
- **Why it matters:** the brief and review-s15-b P2-1 both asked for this explicitly ("422 in the idempotency contract like the accepted-revision endpoint"). The accepted-revision route does it at SalesEndpoints.cs:2127-2130, and its comment names exactly this reason. The metadata is source code, so regenerating OpenAPI in the train reproduces the gap. Cross-module K3 contract.
- **Fix (one line):**
  ```csharp
  .WithIdempotencyContract(releasesFutureDemand
      ? [SalesDraftApiV1.StateCommandStatus, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity]
      : [SalesDraftApiV1.StateCommandStatus, StatusCodes.Status409Conflict])
  ```
  The reject route records no 422, so it keeps [200, 409].

### P3-1 (pre-existing, outside the delta; noted for the record): PhysicalReleaseUnavailable is not terminal in the host port
- **Where:** InventoryFutureAllocationHostPorts.cs:366-369. IsTerminal covers only VersionConflict, StateConflict and ReleaseSelectionInvalid.
- **What happens:** a physical-release refusal (Inventory DemandReduction.cs:47, 409) goes through the non-terminal path (host :375 → RemainderChange.cs:207-211). The approval returns 409 `inventory_future_allocation_physical_release_unavailable` without recording it.
- **Conflict with the source comments:**
  - The comment at RemainderChange.cs:200-202 says this refusal is "the key's recorded answer".
  - review-s15-a also described it as recorded and replayed.
- **What this does to the contract:** the code is declared in 409 either way, so the contract is not affected.
- **What to do:** align the comment with the behaviour, or the behaviour with the comment. It is the same participant the accepted revision uses, so check that decision (SAT-D315 (5)) before changing anything.
- Not blocking for this delta.

### P3-2 (pattern note): unit_conversion_unavailable is declared as 422 on both routes
- The approve route declares it as 422, and so does the accepted-revision route.
- The remainder non-terminal catch (RemainderChange.cs:207-210) maps any status other than 409/503 to 503.
- I did not trace whether Inventory ever raises it as terminal. Over-declaring it matches the existing pattern. Not a finding for this delta.

## Decisions
- **S15 / SAT-D314:** the allocation refusal (`sales_remainder_blocked`) is no longer advertised on request, approve or reject ✓. The delta adds no new permission or grant ✓.
- **S16 / S24 / orchestration interpretation:** not touched by this delta.

## Verdict
CHANGES. The 409/422 code lists are now correct and complete, and the reject and request routes are right. Only the 422 in the approve route's idempotency contract, which the brief required, is missing.
After a one-line fix at :663 this can be APPROVE, with a delta review of that line.

## Memory
I used no memory notes.
