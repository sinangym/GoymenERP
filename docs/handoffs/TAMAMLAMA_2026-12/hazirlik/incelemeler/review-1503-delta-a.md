REVIEW claude/ip15-masraf-onay f198a8b5c6c844b750828dd60f2d42462e242fc2 DELTA VERDICT: CHANGES

K3 delta review, reviewer A (independent; not the author session). Delta `4c167ae0..f198a8b5`, 16 files, +255/−33, 2 commits
(82680dbe step-2 view/inbox for rule role + explicit types; f198a8b5 S19). Worktree `rv-m3a` at exact head (verified `git rev-parse HEAD`).
Read-only: no build/test/npm/SQL run, no GitHub writes. PR body read via REST GET only.

## Scope / not verified
- Read in full: all 16 delta files; surrounding code in `FinanceExpenseClaimServiceV1.Decision.cs` (DecideCoreAsync, HoldsRuleRole),
  `FinanceWorkInboxRead.ListAsync`, `FinanceWorkInboxFence`, `WorkDecisionHostV1` (snapshot path) and `.ExpenseClaim.cs`, `FinanceBusinessDay`.
- Not verified (counted as unverified): SQL facts and Vitest actually passing (author's local run); architecture group green on CI;
  503 path when Europe/Istanbul is missing (no test can reach it; static `Lazy` zone).

## Prior findings (reviews of 4c167ae0)
| Prior | Status at f198a8b5 |
|---|---|
| A-P1 guard: target-typed `new(` in `FinanceExpenseClaimServiceV1.Decision.cs` | **Fixed.** All 10 returns go through `DecisionRead(...)` → explicit `new FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>(...)`. Regex `(?<![\p{L}\p{Nd}_])(?:return\s+new|new|=>\s*new)\s*\(` now has 0 hits in Decision.cs and in the inbox main file (which names `FinanceDbContext`); the inbox `.Decision.cs` hit (l.36) is in a file that doesn't name a reviewed context type. No pin needed. |
| A-P2 / B-P2-3 step-2 view/inbox open to non-rule role | **Fixed in code** (service view, inbox list, inbox ReadDecision all check the recorded-matrix step-2 rule role; late re-check in the view). SQL fact `A_first_approved_claim_is_viewed_and_offered_only_to_the_rule_role_of_its_recorded_matrix` covers non-role / role / changed matrix / unreadable matrix. **But it introduced two regressions in the inbox, see P2-1 and P2-2.** |
| A-P2 CI note | **Fixed.** PR body: "recovery ve release-manifest pin'leri GOV-D9 gereği tren head'inde üretilir". |
| A-P3 PR body stale | **Fixed** (decision-view, receipt-open on separate branch, history-based exclusion, cross-revision receipt lock, S19, KAPSAM both endpoints). |
| A-P3 Work 422 hint missing "taslağa döndüren" | **Fixed** (`workExpenseClaimDecisionText.ts`). |
| A-P3 / B-P3 MaxExcludedDecidersPerItem 16 | Unchanged; informational, fail-closed. |
| B-P3 same key by another actor fact | **Added**: `A_decision_key_reused_by_another_actor_is_an_idempotency_conflict_and_stores_nothing`. |
| B-P2-2 decision trail | RK and body now cite KARARLAR.md eki ~14.02/~14.20/~15.15/~17.40 (and ~17.47 for S19) on `claude/pano-kararlar-20261219`; I found `## Ek — 20 Aralık 2026 ~17.47 UTC` and the `S19 — a` line in `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md` on that branch. "Onaylayan döndüremez" matches the 17.40 card. |

## Findings

### P2-1: inbox list goes Unavailable, or reports itself complete when it isn't, as soon as one step-2 row is hidden and the company has more pending claims than the page
`src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/WorkInbox/FinanceExpenseClaimWorkInboxSourceV1.cs` `ReadAsync` (~l.54–81)
with `FinanceWorkInboxRead.ListAsync` (l.52–63).
- `ReadAsync` fetches `Take(maxCount + 1)`. It evaluates only `rows.Take(maxCount)` and returns `rows.Where(!hidden)`.
- `ListAsync` then maps `rows.Take(maxCount)` and returns **Unavailable** if any `Item(...)` is null. It also sets `hasMore = rows.Count > maxCount`.
- Scenario (`MaxItemsPerSource` = 50): 51+ pending claims; one FirstApproved claim in the first 50 is hidden for this actor. The filtered list's 50th element is then the overflow row (#51). That row was never evaluated, so it has no `excluded` entry, `Item` returns null, and the whole `finance.expense-claim.v1` source answers Unavailable.
- Who is hit: every approve holder without the step-2 role, i.e. most first-step approvers.
- Variant: many hidden rows in the window and more offered rows beyond it. The list then comes back shorter with `hasMore=false`, which is a silently partial list. The source's own invariant is "unavailable, never a partial list".
- No test covers more than one row against a small `maxCount`.
- Suggested fix: page with a keyset loop until `maxCount` offered rows plus 1 offered overflow row are found, or the rows run out. Evaluate exclusions only for the returned window. Add a SQL fact with `maxCount` 1–2, a hidden FirstApproved row, and more rows after it, asserting Found, the right items and the right `hasMore`.

### P2-2: Onaylarım idempotent retry of a first-step approval now returns 404 while the claim waits for step 2
`FinanceExpenseClaimWorkInboxSourceV1.Decision.cs` l.22–27 together with `WorkDecisionHostV1.cs` l.346–359 and `.ExpenseClaim.cs`.
- Approver A approves step 1 through Work, and the claim becomes FirstApproved. A then retries with the same key: the unknown-outcome case, where the UI text explicitly says "Aynı işlemi yeniden deneyin".
- The host first calls `ReadDecisionAsync`. For a FirstApproved row this now returns null whenever A does not hold a step-2 rule role. A never qualifies, since A is the first approver and is excluded anyway. The host throws 404 before the owner's command can replay its stored answer.
- In `DecideCoreAsync` the prior-key replay comes before every status and role check, so the owner would have replayed 200.
- At 4c167ae0 the snapshot was returned (`Pending` = true) and the replay succeeded. This is a regression in this delta. No money effect, no duplicate write. But the K3 idempotency replay contract is broken on the Work path: the user sees "not found" for a decision that was recorded.
- Suggested fix: in `ReadDecisionAsync`, when the step-2 role check fails, still return a snapshot with `Pending=false` if the actor is the row's `FirstApprovedBy`, i.e. the only possible replayer of a step-1 decision. The owner's command then replays, or refuses with `decider_excluded`/422. Otherwise keep returning null. Add a host or SQL test: step-1 approve via the Work path, then retry with the same key → Replayed=true.

### P3
- P3-1 `SecondStepOfferedAsync` runs once per FirstApproved row, and each call does a Settings matrix read plus `RevalidatePermissionScopeAsync`. That is up to 50× per list. Hoist the actor scope (and ideally the matrix per policy/day) out of the loop.
- P3-2 S19: no test reaches the 503 path when the zone is missing (static `Lazy<TimeZoneInfo?>`). The code is right (`TryToday` false → `Unavailable`, checked before the date comparison), and the pattern matches existing Finance callers. Note only.
- P3-3 S19 is checked only in `LinesRefusalAsync`, which runs on save. A draft saved with today's date is never re-checked on submit. That is correct under S19 (the date only moves further into the past). Note only.
- P3-4 Vitest `expenseClaimSpentOn.test.ts` checks the code constant and `toContain('İstanbul iş günü')`. It would catch removal of the case. Fine, though minimal.

## New content checked: OK
- **S19 backend** (`FinanceExpenseClaimServiceV1.cs` l.394–399):
  - `FinanceBusinessDay.TryToday(clock)` uses Europe/Istanbul with no UTC fallback; if it fails → `Unavailable` (503).
  - `SpentOn > today` → `ValidationFailed` with `finance_expense_claim_spent_on_future` (422).
  - The check runs after the access, version and employee fences and before the catalogue reads. The refusal stores nothing.
- **SQL fact boundaries** (`…AcceptanceTests.SpentOn.cs`), checked by hand:
  - 31 Dec 21:15Z = 1 Jan 00:15 TRT: 1 Jan accepted, 2 Jan refused.
  - 20:45Z = 23:45 TRT on 31 Dec: 1 Jan refused, 31 Dec accepted.
  - Final counts: 2 claims and 2 commands, so refusals leave no row.
  - `RunClock` defaults to the system clock, so existing tests are unaffected. The existing line date is 2026-12-01, in the past.
- **Turkish text:** "Harcama tarihi bugünden (İstanbul iş günü) sonra olamaz." lives in the text source file. The problem constant is mirrored in `expenseClaimContract.ts`.
- **RK note:** S19 sentence; "onaylayan döndüremez" replaces "karar bekliyor"; "ikinci adımda yalnız kuraldaki role açılır" (now true for the view and the inbox). Dayanak updated.
  - `generate_ai_release_knowledge.py --check` → current (8 notes), exit 0.
  - `check_ai_knowledge_coverage.py` → exit 0.
- **Pins and inventory** (`guard_fingerprint.py` re-computed; none hand-made):
  - `finance.txt` = 3ccb5e9a…, equal to the pin.
  - `FinanceExpenseClaimServiceV1.cs` = b97d59fd…, equal to the pin. The construction count is unchanged: no `new(` was added.
  - Decision.cs and the inbox source are not pinned and need no pin (no SqlClient/IgnoreQueryFilters).
  - Inventory: 602 entries, ordinal-sorted, unique. The 3 new facts are each defined exactly once.
- **DI:** the inbox source is `AddScoped<IWorkInboxSourceV1, …>` (type-activated). `ISettingsFinanceApprovalPolicyProviderV1` and `IErpAuthorityRevalidationService` are already registered, so the new constructor parameters resolve.
- **Role comparison:** both paths use Ordinal comparison. The service uses `HoldsRuleRole` (`StringComparer.Ordinal`). The inbox uses `PermissionScope.RoleCodes`, a frozen Ordinal set.
- **`git diff --check 4c167ae0 f198a8b5`** → exit 0.
- **Grants:** no grant in code; `documents.files.read` is untouched.

## Decision compliance
- S19 (a): today or earlier, on the Istanbul business day, with 503 when the zone is missing → implemented.
- Second step, approve and reject only by the rule role; first step needs no role → kept; now also applied to the view and the inbox.
- Returning to draft: owner/manager only; the approver cannot (17.40) → behaviour unchanged (`CanAccessAsync`); RK aligned.
- Approver's read-only view → kept; limited to the rule role at step 2.

Verdict CHANGES on P2-1 and P2-2. Both are in the inbox code this delta added. Once they are fixed and each has a fact, I expect to approve. This review is not a decision or signature on Sinan's behalf.
