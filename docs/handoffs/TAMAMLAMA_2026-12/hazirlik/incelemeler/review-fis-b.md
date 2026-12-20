REVIEW claude/ip15-masraf-fis-okuma 5e45c5a04b1e1938d986001d9a8c61f5f249d668 VERDICT: CHANGES

Reviewer: independent K3 reviewer (not the author session). Read only: git, grep, file reads, plus two local hash
recomputations (`guard_fingerprint.py`, `sha256sum`). I ran no dotnet build/test, npm or SQL. I wrote nothing to GitHub.

## Scope
- Range f198a8b5..5e45c5a0: content commit ec63a787 plus merges 6b6be202 and 5e45c5a0 (claude/ip15-masraf-onay, then the S19 head).
- Read in full:
  - `DocumentService.cs`: every public entry point and every owner-check call site.
  - `DocumentService.GeneratedStore.cs`, `DocumentService.RecordEmail.cs`.
  - `DocumentOwnerLinkContractsV1.cs`, `FinanceRecordDocumentOwnerLinkPorts.cs` (base class and expense-claim port).
  - `FinanceExpenseClaimServiceV1.cs`: GetAsync, AuthorityAsync, ViewAsync.
  - `FinanceExpenseClaimServiceV1.Decision.cs`: GetForDecisionAsync, ExcludedDecidersAsync, HoldsRuleRole, ApproverAsync.
  - Every changed test, the frontend diff, the gating in `DocumentsPanel.tsx`, the RK note and the release-knowledge json.
  - The guard pin and the finance relational inventory.
  - Both merges' `--remerge-diff`.
- Verified:
  - The finance.txt guard fingerprint, recomputed with `.claude/skills/architecture-guard-repin/scripts/guard_fingerprint.py`, is ef1f1791…ce92. It equals the pinned value, so the hash was not hand-written.
  - finance.txt is ordinal-sorted (`LC_ALL=C sort -c`) and has no duplicates. The new fact is present.
  - The RK-FINANS-MASRAF-BEYANI.md sha256 is 678154b6…7309 and equals the json entry.
  - Both merges conflicted only in generated or pinned files (release-knowledge json, RK md, guard pin, finance.txt). No src/ conflict.
  - No target-typed `new(` was added in src/backend (`new FinanceContext(...)` is explicit).
  - No permission grant in code. `documents.files.read` is granted only in the test (`run.GrantAsync`).
  - No endpoint or DTO change, so no OpenAPI impact.
- Not verified (I did not count these as checked):
  - The aggregate `source_set_sha256` in `contracts/ai/release-knowledge-v1.json`; I did not run the generator.
  - The recovery-inventory and release-manifest pins (src/backend changed; they are made at the train start under GOV-D8/D9, so not a finding).
  - The Vitest suite.
  - That the tests actually pass (nothing was run).

## Attack answers
1. **Non-approver.** The port's ReadAsync first calls GetAsync (own or manage), then GetForDecisionAsync. That method:
   - measures `finance.expense-claims.approve` fresh at the start and again at the end (ApproverAsync, plus the `Same(context)` re-check);
   - answers Denied without the approve name;
   - maps Denied+Denied to Denied and NotFound+Denied to NotFound, so the answer does not disclose more than before.

   Holds.
2. **Excluded person** (preparer, submitter, any reviser, returner, employee user stored or current, first approver at step 2). GetForDecisionAsync answers NotFound when the actor is in ExcludedDecidersAsync. At step 2 only the rule role passes, and it is re-matched late. An excluded person keeps receipt access only through GetAsync (own or manage), which they had before this change. Holds.
3. **Another company.** The claim row is read through the Finance tenant query filter (`SingleOrDefaultAsync(x => x.Id == claimId)` with no explicit CompanyId), so another company's id answers NotFound. The port's base class re-checks company and actor after the await (IsCurrent, same CompanyId, same UserId). Holds, with a note: see P3-1.
4. **After the claim leaves the waiting state.** GetForDecisionAsync answers NotFound unless the status is Submitted or FirstApproved, so list, download and versions all go to 404. Holds for the direct read. **It does not hold through a link the approver made while the claim was waiting: see P2-1.**
5. **Can the read path write or lock anything?** GetAsync and GetForDecisionAsync use AsNoTracking reads only. The Documents read paths (List, GetContent, GetVersionContent, ListVersions) do not touch the store's write side.

   Every Documents write path now asks CheckWritableAsync:
   - upload: the pre-check, the post-scan check, the store fence and the replay fence;
   - AppendVersion: every link, pre-scan, post-scan and the fence;
   - Link: the target, its replay and its fence;
   - ListLinkCandidates: the target, before and after;
   - the record-email archive, through UploadCoreAsync;
   - the generated store's fence.

   For the expense claim, writable means GetAsync only, so the approver cannot add anything. **One exception: the Link source side, P2-1.**
6. **Fail-closed when the Finance read port is missing.** If `IFinanceExpenseClaimServiceV1` is not registered, `GetRequiredService` throws, the port's catch returns Unavailable, and IsReadableOwner returns 503. If GetForDecisionAsync answers Unavailable, the port answers Unavailable (503) and does not fall back to NotFound. If the whole expense-claim owner port is missing from Documents, CheckOwnerAsync answers NotFound (404). That is pre-existing, fail-closed and non-disclosing, but it is not 503. No test covers the missing-service case: see P3-3.
7. **Idempotency and expected version.** Not relevant to the new read. On the write side, idempotency is unchanged: the replay fences moved from read to write, which is correct because a replay must not answer to an actor who is no longer a writer. Link's ExpectedCurrentVersion and AppendVersion's expected version are unchanged. Nothing is misapplied.
8. **Do the tests fail if the split or the exclusion is removed?**
   - Remove the `ReadForWriteAsync` override: FinanceExpenseClaimHostPortTests theory rows 2 and 3 expect Denied/NotFound for write and would get Readable. The decision-call counts would also change. **Fails.**
   - Remove the decision fallback in ReadAsync: rows 2 and 3 expect Readable. **Fails.**
   - Make DocumentService call the read check for writes: DocumentLinkServiceTests `A_record_readable_but_not_writable_…` expects 404 for upload, append version, link and candidates, and checks WritableCalls > 0. **Fails.**
   - Remove the ListAsync canUpload/canLink narrowing: the same unit test and the SQL test (`canUpload` false) **fail**.
   - Remove the exclusion or status check: nothing in this slice's tests catches it. It is covered only by the existing GetForDecisionAsync tests (the decision-view SQL facts in finance.txt), not end-to-end through the vault. See P3-2.

## Findings

### P2-1: The approver can link a waiting claim's receipt onto a record they can write. That persists access after the decision and is a write involving the claim's document.
- **Where:** `src/backend/Modules/Documents/GoymenERP.Modules.Documents.Application/DocumentService.cs`
  - LinkAsync line 528 (`var source = await RequireReadableLinkAsync(current, …)`, which uses the read answer);
  - the store fence at line 558 (`RequireOwnerStillReadableAsync(scope, Permission, source, …)`);
  - ListLinkCandidatesAsync line 636 (`CheckOwnerAsync(link.OwnerKind, link.OwnerId, …)`, the read answer).
- **Scenario:**
  1. The actor holds `finance.expense-claims.approve`, `documents.files.link` and `documents.files.read`, and can write some record whose kind accepts existing links and standard kinds, for example a finance manual receipt or bank payment. Both are realistic for a finance approver.
  2. While a claim waits, the approver probes candidates by the receipt's sha256 on their own record. The claim's receipt is offered, because the source is readable through the approver view.
  3. The approver links it. Link succeeds: the source is readable and the target is writable.
- **Result:**
  - The receipt document gains a new owner link. After the claim is decided, rejected or returned, the approver and anyone who can read that other record still open the receipt.
  - The new link also changes the claim document's own state. Under B-26, a later AppendVersion by the claim owner must have every link writable, so the owner can be blocked by the approver's record.
  - The 20 December 15.15 decision gives the approver a **read-only** view limited to the waiting claim. Linking out goes past both limits and is not covered by the decision.
- **Test gap:** the unit test makes only the target read-only (`reader.LinkTarget.ReadOnly`, then Link to Order gives 404). It never tries linking a read-only-sourced document onto a writable target.
- **Suggestion:**
  - In LinkAsync, measure the source with the write answer: a `RequireReadableLinkAsync(..., write: true)` variant, also in the fence at line 558.
  - In ListLinkCandidatesAsync, use `CheckOwnerAsync(..., write: true)` for the candidate's links.
  - This keeps behaviour identical for every other owner, because their write answer defaults to the read answer.
  - Add a unit case: source owner read-only, target writable, so Link and candidates give 404 or are withheld and `world.Documents` keeps a single link.
  - Alternatively, if source-side linking by an approver is wanted, that is a policy choice and should go to Issue #1189 as `NEEDS-SINAN`; do not enable it by assumption.

### P3-1: The owner read's CompanyId comes from the context, not from the row.
- **Where:** `src/backend/GoymenERP.Api/DocumentsRuntime/FinanceRecordDocumentOwnerLinkPorts.cs`, expense-claim ReadAsync and ReadForWriteAsync: `new FinanceOwnerReadV1(..., claim.Id, context.CompanyId)` and `view.Claim.Id, context.CompanyId`.
- **Issue:** The base class's `read.CompanyId == companyId` check is therefore tautological. Company isolation rests entirely on the Finance tenant query filter, which the guard enforces. This is pre-existing (the old ReadAsync did the same), so it is defence-in-depth only.
- **Suggestion:** If the view DTO cannot carry CompanyId, add a comment saying so.

### P3-2: No end-to-end test of exclusion, status or company for the vault read.
- **Issue:** The new SQL fact proves only the positive approver read, the plain-GET 403, upload 404, the draft list 404 and zero documents. It does not prove through `/api/v1/documents`:
  - an excluded approver (for example the submitter holding approve) gets 404;
  - an Approved or Rejected claim gives 404 to the approver;
  - a step-2 non-rule role gets 404;
  - a CompanyB approver gets 404.
- These rest on the GetForDecisionAsync tests.
- **Suggestion:** Add at least the excluded-person and decided-claim cases to the real-host fact. These are cheap and lock in the "who" side of the decision.

### P3-3: No test that a missing `IFinanceExpenseClaimServiceV1` (or a throwing one) maps to Unavailable/503 for both read and write.
- **Issue:** The behaviour is correct by code reading (the catch-all in CheckAsync), but nothing pins it.

### P3-4: The contract says "Never wider than the read answer", but nothing in DocumentService enforces it.
- **Issue:** UploadCoreAsync and Link's target ask only CheckWritableAsync. A future port that answers write wider than read would open writes on unreadable records.
- **Suggestion:** Either AND the two answers in `CheckOwnerAsync(write: true)` (read first, then write), or add a guard test. Today's only override (GetAsync ⊆ ReadAsync) is safe.

### P3-5: The generated store asks the read answer at its first check.
- **Where:** `DocumentService.GeneratedStore.cs` lines 124 and 167; its fence at line 147 now asks write.
- **Issue:** This is inconsistent, but it is harmless today: expense claims do not set AcceptsGeneratedDocuments, and only Sales and Inventory opt in.
- **Suggestion:** Use `write: true` at line 124 for symmetry.

### P3-6: Cost of the owner checks.
- **Issue:** For an approver, ListAsync runs the owner check three times (read, read again, write). Each read is GetAsync plus GetForDecisionAsync: matrix, employee, item catalogue and cost centres. GetContent and ListVersions repeat this per call.
- Performance only. Consider a lighter decision-access probe (status, exclusion and role, without assembling the view).

### P3-7: No Vitest case for the new DocumentsPanel in ExpenseClaimDecisionLines.
- **Issue:** Nothing tests that it is rendered, or that it is not rendered when `namespace === null`.
- The UI is correctly gated by the server's `canUpload`/`canLink` (DocumentsPanel lines 205, 323 and 822), so this is a test gap only.

### P3-8 (nit): Comment placement in finance.txt.
- **Issue:** In `tools/relational_inventory/finance.txt`, the new header comment sits after the "is written `<name>  x<n>`… Read by tools/verify_rcsi_relational_acceptance.py." line. It is the result of a manual merge resolution. Cosmetic only; the fingerprint matches.

## Decision compliance
- 20 Dec 15.15 (the approver sees the waiting claim's lines and receipts read-only): **partly met.**
  - Read: OK.
  - Upload, append version and link onto the claim: refused.
  - Link out from the claim: still allowed (P2-1).
- Second step only for the rule role: inherited from GetForDecisionAsync (role checked early and re-matched late).
- 17.40 "the approver cannot return the claim to draft": no change in this slice. The RK text still says it.
- `documents.files.read` grant is a human gate: no grant in code. The RK note says "if the role lacks it, granting it is a human decision".
- S19: not touched by this slice.
- AGENTS PR gate:
  - No new endpoint, so no new KAPSAM.csv row is needed. The existing decision-view row maps to RK-FINANS-MASRAF-BEYANI, which was updated.
  - Turkish text is in `expenseClaimText.ts`.
- Pins: the guard pin was recomputed and matches. Recovery, release and OpenAPI pins are deferred to the train start (not a finding).
- Module boundaries: Documents does not read Finance persistence. Finance is reached only through `IFinanceExpenseClaimServiceV1`, resolved on use (the existing cycle rule).

APPROVE needs P2-1 to be closed: either source-side write measurement in Link and candidates plus a unit test, or an explicit Sinan decision allowing it.
