# Finance module

## P2-f1d: cross-currency endorsement allocation and the endorsement credit on a balance transfer

SINAN-CEVAP 7578572430 items 1 and 2 (P2-f1c below is the base).

- **Cross-currency endorsement (item 1, "Tahsilat gibi, ciro günü kuru"):** a TRY / foreign pair (a USD cheque to a TRY
  invoice, and the reverse) is allocated like an FX-D cross-currency receipt (`FinanceCrossCurrencyAllocation.PlanAsync`,
  unchanged): the caller names the FOREIGN side's amount and its currency (`amountCurrencyId`, left out of the idempotency
  hash when null, so P2-f1c requests replay as before); the TRY side is that amount at the TCMB forex selling rate of the
  **endorsement day** (the endorsement movement's date — never the allocation's date) rounded to kuruş; a foreign instrument
  closing a TRY item within one hundredth of the currency closes it and the remainder is a rounding exchange difference
  (FNS-D172). The allocation row stores both sides, the rate and the rate day (`ItemCurrencyId`, `ItemAmountText`,
  `ExchangeRateText`, `RateDay`; the receipt allocation's `CK_..._CrossCurrency` and write guard). Two foreign currencies
  stay refused (`finance_allocation_cross_currency_unsupported`).
- **Realized exchange difference (FX-C, source kind 5 `EndorsementAllocation`; 3/4 are FX-F1b's offset legs):** a foreign
  item closed by an endorsement (same currency or cross) records its TL measurement in the allocation's save with the
  endorsement day as the settlement day; a missing settlement rate records a pending fact (`RateUnavailable`) that the
  completion command completes once the rate is in the record (FNS-D170); the report and the invoice candidates name the
  source `Endorsement`. **ASSUMPTION (conservative, reversible):** as for a receipt, a cross pair whose CONVERSION rate is
  missing is refused (`finance_allocation_rate_unavailable`) — its TRY side cannot be known; only the measurement waits for a
  rate (NEEDS-SINAN candidate).
- **Reverse entries:** the explicit release, the dishonour of the endorsed instrument and an invoice cancellation each
  reverse the allocation's exchange-difference fact in their own save (the completing fact when one exists), append-only.
- **Endorsement credit on a balance transfer (item 2, "Tahsilat kredisi gibi aktarılsın"):** the endorsed instrument's
  UNALLOCATED credit is a balance-assignment source (kind 4 `Endorsement`, `CK_PartyBalanceAssignments_Identity`): the
  transfer snapshot lists the endorsed (or settled) instruments of the predecessor account, or whose credit an earlier
  transfer moved to it, and moves the position like a receipt's (`EndorsementCount` in the preview). The instrument itself,
  its documentary risk and its supplier-side effect stay with the account it names. The instrument's allocation state is
  the race fence: the transfer steps it (or creates it), so a concurrent allocation, release or dishonour that read it first
  loses with `concurrent_change`, and the transfer loses to one that committed first. FX-F1's rules are unchanged (a transfer
  refuses an item with a proposed or approved offset).
- **The beneficiary allocates it:** `allocationPartyId` / `allocationAccountId` (both or neither) select the positions of the
  endorsement credit and of the item the allocating account holds (the receipt's `FinanceAllocationPositions` resolver); a
  release returns each side to the account that spent it, never to a newer successor. The dishonour reverses every
  allocation (each back to its beneficiary) and zeroes the endorsement's transferred credit positions (the receivable is
  open again; nothing is deleted).
- **Each amount once, on the right account:** the Sales risk port counts the endorsement's unallocated credit through the
  same assignment path as a transferred receipt (`Share`), so the old account keeps only what was not moved; the owner
  settlement port proves an endorsement-closed invoice on its item side and resolved beneficiary positions; the dated
  open-item read replays the item side and the beneficiary of each endorsement allocation (version arithmetic unchanged:
  one step per allocation, release and transfer).
- **Frontend:** the allocation form offers the customer's open items in any currency and asks the amount's currency for a
  cross pair; the table shows the server's item side and rate as given. The overdue panel clears its bulk result when the
  as-of day changes (#1292 review A P3). The beneficiary allocation has no screen yet (API only).
- Migration `20261210103102_AddEndorsementAllocationFxAndTransfer` (pure DDL Up: the six nullable columns, the two
  allocation checks, the widened source-kind and assignment-kind checks). Down guard **THROW 52574** while a cross-currency
  or beneficiary endorsement allocation, a source-kind-5 fact or a kind-4 assignment exists (forward fix).

## P2-f1c: overdue endorsed instruments and the endorsement as an allocatable source

SINAN-CEVAP 7568133617 items 1 and 2 (the P2-f1a slice below is the base).

- **Overdue list** `GET /api/v1/finance/customer-instruments/overdue-endorsements?asOf=` (`ReadCustomerInstruments`,
  amounts only with `ReadCustomerInstrumentAmount`): the Endorsed (not settled) instruments due before `asOf`, oldest due
  first, optionally of one endorsee account (both ids or neither, a half-named scope is a 400), a bounded window of 200
  with `windowFull`.
- **Bulk "paid"** `POST …/endorsement-settlements` (`SettleFinanceCustomerInstrumentEndorsementsV1`, 1–100 distinct
  instruments, one `occurredOn` and note): the request is only a carrier. Each item is ONE ordinary SettleEndorsement status
  change (`ChangeStatusAsync`: its own fence, expected version, command record, audit and save) under the key
  `settle:<sha256(request key)[..32]>:<instrument>`, so a repeated request replays each item it recorded and a stale item is
  that item's own terminal 409 refusal. No bulk money event exists. **ASSUMPTION (technical, reversible):** outcomes are per
  item, not all-or-nothing — one item's refusal never undoes another's settlement; the 200 answer lists every item's
  outcome (`CustomerInstrumentBulkSettleResult`); `Idempotency-Replayed` is set only when every item replayed the same
  original request. The status change now queues its audit drafts after the last fence (no stray draft in a bulk scope).
- **Endorsement allocation** (`CustomerInstrumentAllocationService`, the F-03 skeleton of `FinanceAllocationService`, behind
  the allocation permissions `finance.allocation.write` / `.read`): `POST …/{id}/allocations`,
  `POST …/allocations/{allocationId}/release`, `GET …/{id}/allocations` (the allocations and the server's unallocated
  figure). An Endorsed or EndorsementSettled instrument's face value is allocated to an open RECEIVABLE item of its own
  customer account, same currency, dated on or after the endorsement, with the receipt allocation's arithmetic, scale rule
  and codes (`FinanceAllocationPolicy.CreateEndorsement` / `ReleaseEndorsement`; P2-f1d above adds the cross-currency pair). Own tables
  `CustomerInstrumentAllocations` and `CustomerInstrumentAllocationStates` (the receipt allocation's keys and foreign keys
  keep their meaning, like the payment allocation's); no money event and no party ledger row — the endorsement stays the
  customer's one credit (P2-f1a), the allocation only says which invoice it closed. A cross-currency pair is refused
  (`finance_allocation_cross_currency_unsupported`): it would need the FX-D realized-exchange measurement with a source
  kind of its own (not in this slice).
- **Reverse entry on dishonour:** the dishonour of an endorsed instrument releases every active allocation of it in the
  same save (Released, `ReleaseKind` Dishonour, the dishonour's date, a fixed reason; the item's outstanding amount returns;
  nothing is deleted). A dishonour dated before an active allocation is refused (`instrument_date_before_allocation`). The
  allocation state row is the race fence: every allocation, release and endorsed dishonour moves it (created by the
  dishonour when the endorsement was never allocated), so a dishonour and a new allocation never both commit. An invoice
  cancellation with `ReleaseActiveAllocations` releases them too (`ReleaseKind` InvoiceCancellation, its cancellation id).
- **Each amount once:** the Sales risk port counts only the endorsement's UNALLOCATED part as customer credit (the allocated
  part already reduced the invoice's outstanding amount); the owner settlement port proves an endorsement-closed invoice
  Settled only while the endorsement stands and its whole aggregate reconciles; the dated open-item read replays endorsement
  allocations and their releases on their own dates; the party ledger is unchanged by an allocation. On the endorsee side
  nothing is allocated, so the closed supplier debt keeps the whole face value; it is read by the account the instrument
  names (instruments are not balance-assignment sources, so the open supplier invoices' `OpenItemsOf` + `Share` path cannot
  apply — pinned by a test).
- **#1292 review fixes:** the allocation and the endorsed dishonour read (and track) the state row FIRST, before the instrument
  / the allocation list, so whatever commits after that read changes the state's version or key and the later save loses
  (`concurrent_change`; a dishonour that finds an allocation committed after its state read answers the same) — proven by
  deterministic real-SQL probes that run the other command inside the read window, both orders. Every amount of the
  allocation read and of the allocation command answers follows `ReadCustomerInstrumentAmount` (masked `AmountView`, decided
  afresh on replay). The bulk settlement records its request (`CustomerInstrumentBulkSettlements`: key hash, actor, hash of
  the whole request) so the same key with another list, date or note is a request-level `IdempotencyConflict`; its items run
  under their own command name `finance.customer-instrument.bulk-settle.item`, never sharing a single status change's key
  space; its request-level conflict is the declared 409 JSON `CustomerInstrumentBulkSettleResult`. An endorsement allocation id
  already used by a receipt or payment allocation is refused (`finance_allocation_id_in_use`), and a receipt allocation id
  already used by an endorsement allocation likewise (payment allocations close payable items only). A cross-table unique
  index is not possible; the check-then-insert race on one item is closed by the open item's version token, which both
  writers bump. An invoice cancellation writes its own date on a released endorsement allocation when it
  is on or after the allocation's; otherwise (a legacy request without a date, or an earlier date) the allocation's own date,
  because a release is never dated before its allocation (CHECK); the dated read refuses both shapes alike, as for receipts.
- #1285 review P3: a missing endorsement date is `endorsedOn` / `instrument_endorsed_on_required`.
- Migration `20261210073605_AddCustomerInstrumentAllocations` (three tables, pure DDL Up). Down guard **THROW 52573** while an
  allocation, a state row or a bulk settlement record exists (forward fix).

## P2-f1a: endorsing a customer instrument to a supplier ("ciro")

SINAN-CEVAP 7555933914 items 1 and 2. `CustomerInstrumentService.EndorseAsync` behind
`POST /api/v1/finance/customer-instruments/{id}/endorse` (`EndorseFinanceCustomerInstrumentV1`); the dishonour and the
settlement after it use the existing `/{id}/status-changes`. New statuses Endorsed (7) and EndorsementSettled (8, final).

- **Endorse** (InPortfolio only) writes the instrument Endorsed with its endorsee and ONE movement that names the endorsee:
  the party ledgers read that movement as the customer's credit (`CustomerInstrumentEndorsement` 18 — the receivable
  closes as if collected) and the supplier's debit (`EndorsedInstrumentToSupplier` 19 — the debt closes, like an own
  cheque given, P2-f1b). No bank movement, no money event, no receipt source. The endorsee must be an active account of
  an active party with the Supplier role (`IFinancePartyAccountPortV2`, `instrument_endorsee_not_supplier`), never the
  instrument's own account (`instrument_endorsee_same_account`, also `CK_CustomerInstruments_Endorsee`); the customer's
  account must still be active; the endorsement date's period must be open. The amount is the face value in the
  instrument's own currency (a party account holds every currency; nothing is converted).
- **Dishonour after an endorsement** (Endorsed → Bounced / Protested) writes the reverse party movement — customer debit
  (`CustomerInstrumentEndorsementReversal` 20, the receivable re-opens) and supplier credit
  (`EndorsedInstrumentToSupplierReversal` 21, the debt re-opens); nothing is deleted; its date's period must be open. The
  instrument keeps its endorsee and continues the ordinary flow (return to the customer).
- **SettleEndorsement** (Endorsed → EndorsementSettled, on or after the due date, `instrument_endorsement_not_due`): no
  party or money effect; it only takes the instrument out of the documentary risk. **Decided (SINAN-CEVAP
  7568133617 item 1):** Finance cannot know that the third party paid the endorsee, so an endorsed instrument stays in the
  documentary risk until a user records the settlement (never automatically at the due date); a
  list of overdue endorsed instruments for bulk marking comes in the next slice.
- Exactly once: the movement is unique per instrument version, plus `UX_CustomerInstrumentMovements_Endorsement`
  (`[ToStatus] = 7`) and `UX_CustomerInstrumentMovements_EndorsedDishonour`; `CK_CustomerInstrumentMovements_Endorsee`
  admits the endorsee only on those two party steps.
- **Sales risk port** (`FinanceSalesPartyRiskReadPortV1`): an Endorsed instrument is in `DocumentaryRisk` but not in the new
  `DocumentaryRiskCovering` (only the instruments whose receivable is still open — in the portfolio, at the bank, bounced,
  protested); its face value is customer credit in the balance deductions (like an unallocated collection), and stays so
  after settlement; a dishonour removes the credit and the instrument covers the re-opened receivable again. Golden:
  endorsed 40, invoice 40, supplier debt 80 → 0 + 40 = 40 (Sales golden 10). The credit panel's documentary risk keeps
  an Endorsed instrument and drops a settled one; the portfolio risk view has the `endorsed` and `endorsementSettled`
  buckets, Endorsed counting as open exposure.
- **Dual-role party (SINAN-CEVAP 7568133617 item 3):** the supplier debt closed by an endorsement to the account (Endorsed
  or EndorsementSettled) or by an own cheque / note given to it (P2-f1b, Issued or Paid) is not open any more, so the risk
  port takes it off the open supplier invoices it deducts (per currency, down to zero — an excess is an advance, SAT-D494).
  A dishonour after the endorsement, or a returned / cancelled own cheque, re-opens it. Golden: receivable 40, supplier
  invoice 80, own cheque 80 to that supplier → the 80 is no longer deducted, risk 40 (endorsement variant the same).
- **Next slice (SINAN-CEVAP 7568133617 items 1 and 2): done in P2-f1c** (see above). The journal is not here.
- Permission (registered, not granted, company-wide, not Critical): `finance.customer-instrument.endorse`; the screen
  offers the action only when the server lists it in `availableActions`.
- Migration `20261209193646_AddCustomerInstrumentEndorsement` (endorsee columns, widened state / movement checks, the two
  unique indexes). Down guard **THROW 52572** while an endorsed instrument or an endorsement step exists (forward fix).

## P2-f1b: given (own) cheques and promissory notes

FNS-D134 and SINAN-CEVAP 7555933914 (items 3 and 8), YOL-D53. `GivenInstrumentService` behind
`/api/v1/finance/given-instruments` (issue, `/{id}/payment`, `/{id}/status-changes`, list, detail). Statuses Issued (1),
Paid (2), Returned (3), Cancelled (4); Paid, Returned and Cancelled are final.

- **Issue** writes the instrument and its version-1 movement: the supplier account's ONE debit (its debt closes). The
  payee must be an active account of an active party with the Supplier role (`IFinancePartyAccountPortV2`,
  `given_instrument_payee_not_supplier`); the own bank account approved, money-movement eligible, with an IBAN and of
  the instrument's currency; the face value exact within the manual bank payment's Settings profile; the issue date's
  period open; no live (issued or paid) instrument with the same bank account, kind and serial
  (`UX_GivenInstruments_LiveSerial`, `given_instrument_serial_clash`). No money event, no bank movement.
- **Pay** (SERIALIZABLE, `FinanceTreasuryTransaction`) writes the version-2 movement to Paid: the bank account's ONE
  outflow, read by `FinanceTreasuryLedger`. FNS-D87 balance guard, the payment date's period and one verified bank
  claim (`FinanceBankSourceV1.GivenInstrumentPayment` = 7). No party effect.
- **Return / Cancel** write the version-2 movement to Returned / Cancelled: the reverse of the issue (party credit, the
  supplier's debt reopens) and the serial is free again. Cancel reverses the debt exactly like Return and deletes
  nothing (SINAN-CEVAP 7561807776, #1189: "İade gibi, borç geri açılsın").
- The party ledger, its all-time summary (and so the balance transfer snapshot) and the period carry read the issue and
  reversal movements (`PartyLedgerEntryKind.GivenInstrumentIssue` 16 debit, `GivenInstrumentReversal` 17 credit).
- **Not here:** distributing a given instrument to supplier payable open items (F-03 payment allocation hangs off a
  recorded manual bank payment), document numbering, a bounced own cheque, bank statement matching candidates, the
  journal. (The sales-risk netting of a dual-role party: SINAN-CEVAP 7568133617 item 3, done in P2-f1a — an issued or paid
  own cheque's closed supplier debt is not deducted from the customer risk.)
- Permissions (registered, not granted, company-wide, not Critical): `finance.given-instrument.read`, `.amount.read`,
  `.issue`, `.pay`, `.status.change`; shell route `finance.given-instruments.list` at `/finans/verilen-cek-senetleri`
  (provider 1.34).
- Migration `20261209154235_AddGivenInstruments` (pure DDL; widens `CK_BankTransactionClaims_Facts` with 7). Down
  guard **THROW 52571** while an instrument, a command receipt or a claimed given-instrument payment exists (forward fix).

## W8 K6 collateral issuer proof

`20261117220054_AddCollateralBankProof` is generated by EF: three nullable columns, one company/identity/source-bound
JSON check, no backfill/default. Down first refuses with **THROW 51808** while explicit bank proof exists; unbound legacy
rows do not prevent the empty-delta rollback. A bank is selected from the published Settings catalog, never inferred from
an account, name or IBAN. Every collateral revision freezes that proof; release and ADR-011 replay keep it. All three
weighted reads use the same exact calculator and actual K6 provider. Missing bank-specific evidence is unavailable;
unbound records use only their real type rate. No MoneyEvent, new grant or net-risk/haircut activation is introduced.

Plan #275 T04 ("Finance banka kaynağı ve kalıcı taslak"); #254 `FINANCE_MANUAL_SOURCE_JIT_SPEC_v1` §2, §4, §5 FS1;
contract `GoymenERP.Modules.Finance.Contracts` (#258, #261). The contract's own notes live in
`examples/README.md`.

## FIN-T04a: persistent manual bank receipt drafts (preparation only)

> **Runtime status: every save is refused and nothing is stored.** On main, the host's adapters are:
> - the permission port is `UnavailableFinancePermissionPort` → `Unavailable` (`finance_permission_mapping_unavailable`);
> - with a permission, the bank account reader is `UnavailableFinanceBankAccountReader` → `bank_account_unavailable`;
> - with a bank account, the Settings money profile provider is unavailable → `settings_provider_unavailable`.
>
> The positive SQL evidence uses **isolated synthetic owner ports only**. This slice is **not a finance
> delivery** and claims **no user outcome**. A draft has **zero money effect**: no source, no bank
> balance, no allocation, no journal.

**What is here** (`GoymenERP.Modules.Finance.Infrastructure`):

| Part | What |
|---|---|
| `FinanceDbContext` | Schema `finance`. `ReceiptDrafts` and `Commands` are tenant tables: filtered by the server-resolved company and write-guarded (no delete, no company change, allowed fields only). Audit's sidecar is written in the same save |
| `ReceiptDraftService` | `IManualReceiptService.DraftSaveAsync`, `ListAuthorizedAsync` (FIN-T04b) and `DetailAuthorizedAsync`. `RecordAsync` since FIN-T05a (below; the period follows `occurredOn`); `Reverse` answers `Unavailable` (FIN-T06) |
| Migration | `20260918200000_InitialFinanceDrafts` (hand-written; a unit test pins snapshot == model) |
| `FinanceModuleExtensions` | DbContext registration and the migrate initializer. The host does not call it yet |
| `FinanceBankAccountService` | FS0: the bank account master (`IFinanceBankAccountMaster`) and its authorized reader (`IFinanceBankAccountReader`); see below |
| Migration | `20260918230000_AddBankAccounts` (FS0; the shared `Commands` record names exactly one target) |
| Migration | `20260919090000_AlignCommandsWithAdr011` (FIN-T04b; the command record keyed as ADR-011, and the list index) |

**Save rules** (the #258 contract, unchanged):
- **Authority.**
  - The server company and actor must equal the request context.
  - The `SaveDraft` action is checked before anything is read and again after every owner await, replay included.
  - The amount is shown only with `ReadAmount`; otherwise it is `Redacted` or `Unavailable`, computed fresh, also on replay.
- **Owners.**
  - Bank account, party account and the Settings money profile go through the reviewed ports and `PreparationValidator`, including the profile's scale via `ExactPositiveDecimalV1`.
  - An unavailable owner fails closed with its own code; nothing is stored.
- **Idempotency (ADR-011, since FIN-T04b).**
  - Key = (company, command name, key hash). The raw key is never stored: the record keeps the trimmed key's upper-case SHA-256 (§2). The key must have no surrounding whitespace.
  - The same key, the same canonical payload (SHA-256 of the contract JSON) and the same actor answer the stored result as a replay, with the first correlation (§4).
  - Another payload or **another actor** gets `IdempotencyConflict`, and nothing of the earlier result is disclosed (§3).
- **Concurrency.** `expectedVersion` against `Version` (a bigint concurrency token, lossless text). A stale version gets `VersionConflict` and nothing changes.
- **Transaction.** One save covers the draft, the command record and the audit event, all or nothing.
- **Amount.** Stored as the exact text that passed the profile's scale (`varchar(max)`). No database decimal, no local digit limit, no rounding.
- **Source number.** No series is decided, so a draft shows its id; no number is invented.
- **Allocation.** A draft has no allocation fact: unknown, never 0.

**Storage limits** (refused with `finance_value_does_not_fit`, never cut; not a business policy):
- bank reference: 128 characters;
- description: 1000 characters;
- idempotency key, actor and correlation id: 128 characters each.

**Needed for a real user outcome** (none of these is OPEN-009; OPEN-009 concerns Record/Reverse authority):
1. **FS0 bank account source (Finance).** Built (see below). With FIN-T04b it is the host's reader once the central writer wires `AddFinanceServices`. Its currency needs Settings' currency candidates (T02-b, #317).
2. **Settings' approved money profile data** for `finance.manual-bank-receipt.v1`. The operation key itself is on main; mapping money operations is the backend owners' technical work (Business #254 / 5654539215). What is missing is Settings' approved profile, which is Settings' work (T02-b, central writer). Until it lands, Finance's money answer stays Unavailable.
3. **Finance permission registration** (central writer) and **the grant** (human).
4. **Host wiring** (central writer): `AddFinancePersistence` (with Audit's interceptor), `AddFinanceServices` and `InitializeFinancePersistenceAsync` in `Program.cs`, the reviewed-inventory registration, and the OpenAPI document. The endpoint code itself is FIN-T04b's (below).
5. **An approved bank account** needs the bank-account master's HTTP and screen: the next card.

## FS0: the Finance bank account master (card #66 5731563923)

> **Runtime status: not registered by the host; every proposal would be refused** because no Settings
> currency source exists (T02-b). The positive SQL evidence uses isolated synthetic permission and
> currency ports. An account holds **no balance** and has **zero money effect**.

- **Fields.** Exactly `BankAccountView`'s: id, company, currency, display name, active, usable for
  receipt, version. Bank name, branch, IBAN, account number, account type, a currency change and
  deactivation or closing are **not decided in any source** and are not built.
- **Lifecycle (Ö4, Sinan #66 5722637822).** `Propose` stores a *Proposed* account: neither active nor
  usable, so a draft against it is refused with `bank_account_ineligible`. One `Approve` by an
  authorized user **other than the proposer** makes it *Approved* (active and usable). There is no
  second approval. The proposer's own approval is refused with `finance_approver_is_proposer`, and
  the database refuses it too (`CK_BankAccounts_Approval`). A routine recorded receipt is outside
  this rule.
- **Currency.** Required, never defaulted. It must be one of Settings' money currency candidates of
  the server-resolved company (`ISettingsMoneyCandidateReader`), checked on propose and again on
  approve. Being listed proves existence only; money validity stays the profile's, at draft save.
  An unavailable Settings source refuses (`settings_provider_unavailable`), and nothing is stored.
- **Authority.** Actions `ProposeBankAccount`, `ApproveBankAccount` and `ReadBankAccounts` go
  through `IFinancePermissionPort`, fresh before anything is read and after every owner await,
  replay included. The technical permission names proposed for central registration (CARİ) are
  `finance.bank-account.read`, `finance.bank-account.propose` and `finance.bank-account.approve`.
  The real grant, and which person holds which, is a human gate.
- **Idempotency.** The shared `Commands` record, keyed as ADR-011 by (company, command name, key
  hash) since FIN-T04b. The payload hash covers the command name and the request JSON. The same
  key, payload and actor replays; another payload or another actor gets `IdempotencyConflict`. The
  same key on another command is that command's own attempt.
- **Concurrency.** Approve names the expected version. Two racing approvals store one; the other
  gets `VersionConflict`.
- **Transaction.** One save covers the account, the command record and the audit event. The
  approval's audit event carries the approval context (proposer and approver).
- **Storage limits** (refused with `finance_value_does_not_fit`, never cut; not a policy): display
  name 200 characters.

## FIN-T04b: the draft over HTTP (card approved on #66)

| Route | Service | Answer |
|---|---|---|
| `POST /api/v1/finance/manual-receipts/drafts` | `DraftSaveAsync` (#258 `DraftSaveRequest`: create with null id and version, update with both, full replacement) | the #258 `CommandResult` for 200 Succeeded, 422 ValidationFailed (its issues), 409 VersionConflict / IdempotencyConflict; Denied and Unavailable are the platform problems 403 `forbidden` and 503 `service_unavailable` |
| `GET /api/v1/finance/manual-receipts?cursor=` | `ListAuthorizedAsync` | `SourcePage`; a malformed or foreign cursor is 400 |
| `GET /api/v1/finance/manual-receipts/{sourceId}` | `DetailAuthorizedAsync` | `SourceDetail`; another company's draft is 404 |
| `GET /api/v1/finance/bank-accounts` | FS0 `ListAuthorizedAsync` | `BankAccountPage` |

- **Company, actor, correlation** come only from the server context (`X-Company-Id` plus access, the authenticated actor, `X-Correlation-Id`).
- **Idempotency-Key** is required on the save: exactly one canonical value of at most 128 characters, otherwise 400. A replay carries `Idempotency-Replayed: true` and `Idempotency-Original-Correlation-Id`. What replays is the stored success and, since FIN-UI-1, the recorded terminal refusals (see below).
- **Enums** travel as their names (`CommandOutcome`, `SourceStage`, `AmountDisclosure`, `AllocationKnowledge` carry a string-enum converter, so the generated OpenAPI says so too).
- **Permission** is not a route policy. The services ask `FinancePermissionPort` afresh at every fence, through `IErpAuthorityRevalidationService` (#276), and only a granted company-wide scope is `Allowed`. A name not yet registered centrally is `Unavailable` (503), not a refusal.

  | Action | Name |
  |---|---|
  | `SaveDraft` | `finance.manual-receipt.draft.save` |
  | `ReadSources` | `finance.manual-receipt.draft.read` |
  | `ReadAmount` | `finance.manual-receipt.amount.read` |
  | `ReadBankAccounts` | `finance.bank-account.read` (FS0) |
  | `ApproveRecordedReceipt` | `finance.manual-receipt.approve` (E-35, cash receipt approve / reject) |

  Record's name is `finance.manual-receipt.record` since FIN-T05a. FIN-T06 uses the separate
  `finance.manual-receipt.reverse.propose` and `finance.manual-receipt.reverse.approve` names; legacy direct Reverse
  remains unavailable. Names are declarations, not grants.

  Registering it was **not behaviour-neutral**, and the change is visible to the caller: Record moved from the port's
  "name unknown → `Unavailable`" branch, which asks the authority nothing and answers 503, to "name known → measured",
  which asks and — for an actor who does not hold the grant — answers `Denied`, so 403. Both refuse and neither stores
  anything; the second is the honest one once the capability exists, because the person simply does not have it. A name
  is still not a grant: nobody holds it until a human assigns it.
- **Settings' `settings_money_profile_not_found`** (the chosen currency has no approved profile) is a 422 validation result of the save (`money.currencyId`), not an outage. The draft-context read keeps it as 503 with its code: there the currency is the bank account's, not the request's.
- **List:** newest created first (`CreatedAtUtc desc, Id desc`, new index), so an edit never moves a draft between pages. The page size is a fixed technical 50, not a policy, and each amount is disclosed only with a fresh `ReadAmount`.
- **Honest runtime:** until T02-b is on main and a real bank account is approved, a save answers 503 or 422 with its owner's code. It is never painted green.

## FIN-UI-1a: the bank-account master over HTTP, terminal replay and the race (card approved on #66)

| Route | Service | Answer |
|---|---|---|
| `POST /api/v1/finance/bank-accounts` | `ProposeAsync` (`BankAccountProposeRequest`) | `BankAccountCommandResult` with the save's mapping (200 / 422 / 409; 403 and 503 as platform problems) |
| `POST /api/v1/finance/bank-accounts/{accountId}/approval` | `ApproveAsync` (body `BankAccountApprovalBody`: `expectedVersion`) | the same; the proposer's own approval is 403 (Ö4) |
| `GET /api/v1/finance/bank-accounts/master` | `ListMasterAsync` (read authority) | `BankAccountMasterPage`: each account with `isOwnProposal`, so F-04 offers the approval only to someone else |
| `GET /api/v1/finance/bank-accounts/currency-candidates` | `CurrencyCandidatesAsync` (propose authority) | Settings' candidates as given; empty means none, an unusable source is 503, never a default |

- **Visibility (least privilege, coordinator's technical default):** a pending proposal is shown only to a caller who may propose or approve (a fresh grant). A read-only caller sees approved accounts only, in `GET /bank-accounts`, in the master list and by id; the draft save treats a hidden proposal as `bank_account_ineligible`. Business may decide otherwise in a later slice.
- **Audit (ADR-009):** a proposal is audited with the roles that granted `finance.bank-account.propose`, an approval with those of `finance.bank-account.approve` (`FinanceBankAccountEnvelopes`).
- **ADR-011 §7:** an authorized terminal refusal is the key's result for good: for the save, `draft_not_found` (422) and a stale `expectedVersion` (409); for the approval, `bank_account_not_found` (422) and a stale version (409). It is recorded alone (no business change, no audit event) and replayed with its first correlation even after the target moved on. A refusal whose target does not exist has none: `CK_Commands_Target` admits a target-less record only when its stored outcome is `ValidationFailed` (migration `RecordTerminalCommandResults`, whose `Down` restores the stricter rule and fails visibly if such a row exists). Refusals on the merits (an owner's answer, a currency outside the candidates) are not terminal and are not recorded.
- **ADR-011 §8:** a save that loses a race (a unique key or the row version) keeps nothing tracked and reads the key afresh: if another caller of the same key won, its record is this answer too, as a replay; only a race that left the key empty is `concurrent_change` (409).
- **Shell (provider 1.1, central authority pending):** `Shell/FinanceShellCapabilityProvider` declares nine published capabilities: six routes plus the F-04 approval, F-02 Record and F-02 reversal-proposal controls. Reversal approval has its own checker route. A declaration grants nothing; each action measures its narrow Finance permission, and Record additionally requires Accounting period read. The shared-shell owner binds the reviewed authority revision and its hashes centrally before the normal host can serve this provider set.

## FIN-T05: Record of a realized manual bank receipt (card #66 5743678389)

> **Which date decides the period: `occurredOn`** — Sinan's K1 (#66 `5748258299`, 20 September 2026, closing
> `5745134466`). `valueOn` is the value date and does not move the period; `recordedAtUtc` is only the server's audit
> moment, so a back-dated event recorded today stays in its own period. A closed period goes to controlled correction:
> no silent date change, no automatic reopening.
>
> The mapping lives in ONE host class (`OccurredOnFinanceRecordPeriodRule`), not in this module and not in Finance's
> shared contract — deliberately, so the decision stays this source's date mapping instead of becoming a rule every
> accounting source inherits. The host also composes `AccountingPeriodStatusPort`, which reads the period covering a
> date under the CALLER's own `accounting.periods.read`. A persona that records definitive entries therefore needs
> that name; who holds it is a human grant decision (#66 `5748296481`).
>
> **Two refusals that must not be collapsed:** a period that is closed, proposed or absent answers 422
> `finance_period_not_open` ("decided, and the answer is no"); a rule that could not decide — none registered, the
> grant missing, or the context changed mid-read — answers 422 `finance_period_rule_unavailable` ("could not decide").
> Both are definite refusals, not an outage 503 that a screen would treat as an unknown outcome to resend, and neither
> is the idempotency key's answer.
>
> **Integration boundary:** provider contract 1.1 declares the Record and FIN-T06 controls, but the authority revision
> is central. Until the shared-shell owner binds the reviewed 1.1 revision, startup remains fail-closed. FIN-T05's
> number format is still unanswered, so the source keeps showing its own labelled reference.

- **Command:** `POST /api/v1/finance/manual-receipts/{sourceId}/record`, body the #258 `RecordRequest` (`draftId` must be
  the route's `sourceId`, else 400), `Idempotency-Key`; answered like the save (200 / 422 / 409; 403 / 503 code-less).
- **Authority (Ö4):** the narrow `Record` name, measured fresh before anything is read, after every owner read, after the
  period rule and right before the one save; no second approval, no amount threshold. The grant is human.
- **At record time** the owners are read again: the bank account (approved, usable, same currency), the party account
  (active) and the Settings money profile (in effect, the same profile, the stored amount within its scale — Ö2, never
  rounded). Any refusal stores nothing.
- **One money event, exactly once:** in ONE save the source turns `Recorded` (its version moves once; who and when are
  kept), ONE `finance.MoneyEvents` row, the ADR-011 command record and the audit event
  (`finance.manual-receipt.recorded.v1`, with the Record name's roles). The event is unique per (company, source, kind),
  append-only, bound to the company's source; its facts keep Ö5's dates apart (`OccurredOn`, `ValueOn`, `RecordedAtUtc`).
  The bank inflow and the customer credit are READS of this one row, never two rows; a distribution is not a money event.
- **ADR-011:** its own command name (`finance.manual-receipt.record`). Terminal (§7): a missing source (422
  `draft_not_found`) and a stale version (409). NOT terminal: a recorded source (`source_not_draft`), owner refusals and
  the period rule, so a corrected retry is measured again. §8: a lost race (version or unique index) reads the key.
- **Unallocated:** a recorded source has no allocation relation yet (FS3), so it is `Known` = the source amount − 0.
- **A recorded source never changes again:** the save refuses it (`source_not_draft`) and the write guard refuses any edit;
  its correction is the reversal (FIN-T06, maker≠checker, Ö4).
- **Migration** `20260920090000_AddMoneyEvents`: the stage and record trace on `ReceiptDrafts` (`CK_ReceiptDrafts_Stage`)
  and `MoneyEvents`. Down refuses with `THROW 51051` (Finance's module number, coordinator-assigned) while any money event
  or recorded source exists: a forward fix.
- **Screen:** the F-02 detail offers Record only when the shell returns `finance.receipts.record`; provider 1.1 declares
  it, while the shared authority binding and grants remain separate gates.
- **Not here:** no allocation, no journal (ACC-V1 takes the recorded source later), no official document (Ö8), no balance
  or statement read (FIN-T05b), no legacy direct reversal, no number series (Q2: the source shows its id). FIN-T06's
  governed proposal/checker flow is separate from direct reversal.

## DEC-FIN-014: customer POS collection (first-release "müşteri POS tahsilatı")

> DEC-FIN-014 (KILITLI, K1): customer POS exists, supplier POS does not; the customer's debt closes at the GROSS
> amount; the bank net and the commission are tracked separately; who bears the commission is decided per transaction.

- **Shape.** A POS collection is the same manual receipt source (F-02), not a new source type: the draft/record
  routes, the ADR-011 command names, the permission names (`finance.manual-receipt.*`, Ö4's one routine recorder)
  and the shell controls are unchanged. `ReceiptPreparation` gains an optional `pos` (`commissionAmount`,
  `commissionBearer` = `Company` | `Customer`); `SourceDetail` gains an optional `pos` (`commissionBearer`,
  `commission`, `bankNet`, both amounts under the gross's own disclosure). Both are omitted from the JSON when null,
  so a bank transfer keeps the exact #258 wire shape and the same payload hash, and every stored command result
  still replays.
- **Money.** `money.amount` is the GROSS and stays the source amount: F-03 distributes from it and the customer's
  open item closes at it. The commission is exact text within the Settings profile's scale (zero allowed, never
  rounded) and strictly below the gross; the bank net is DERIVED by the server (gross − commission) and never
  accepted from the caller. Refusals: `pos_commission_invalid`, `settings_decimal_scale_exceeded`,
  `pos_commission_not_below_gross`, `pos_commission_bearer_invalid` (field `pos.commissionAmount` /
  `pos.commissionBearer`), each a 422 that stores nothing.
- **One money event.** Record copies the three POS facts into the source's ONE `MoneyEvents` row (a customer credit
  read takes `AmountText`; a bank inflow read takes `PosBankNetAmountText`). A reversal copies them to the reversing
  source and event. `CK_ReceiptDrafts_Pos` / `CK_MoneyEvents_Pos`: all three NULL or all three set.
- **Migration** `20260927120000_AddPosCollectionFacts`: nullable columns plus the two checks; no row is rewritten.
  Down refuses with Finance's `THROW 51051` while any POS fact is stored.
- **Detail read (F-03 follow-up).** A recorded source's `unallocated` is now its F-03 allocation state when one
  exists (it used to be the whole source amount even after an allocation).
- **Audit.** The record event names `channel` (`BankTransfer` | `Pos`) and the bearer, never an amount; the source
  channel is the host's (Web over HTTP).
- **Screen.** F-02's draft form has "Tahsilat şekli" (Banka havalesi / EFT | Müşteri POS); POS asks for the
  commission and the bearer and previews the net. The detail shows gross / commission / net / bearer apart.
- **Not here, with the blocker that holds it:**
  - the journal (bank net / commission expense / customer gross): chart of accounts NEEDS-BUSINESS 5740501573 and
    voucher approval 5740501655 (ACC-V1); the detail says so;
  - applying a `Customer` bearer (charging the customer): a charge is an open item, and in the first release open
    items come only from approved official invoice installments (OPEN-016, DEC-FIN-005); recorded, not applied;
  - a cash (kasa) collection: the cash account master (API-30) is a definition only — propose/approve, and
    passivation/reactivation by the same two-person flow — and no cash movement is built (the treasury account
    is the FS0 bank account). A future cash movement must refuse an account that is not active, and must replace
    the zero-answering `IFinanceCashAccountBalanceReader` that guards passivation;
  - a customer-role check on the party: the Finance party port carries no role; POS is structurally incoming-only
    (the outgoing payment contract has no POS member), which is what "tedarikçi POS yoktur" requires;
  - POS terminal, commission rate, settlement batch or bank statement matching: not decided (OPEN-016).

## DEC-FIN-016: customer cheque / promissory note portfolio (first release)

> DEC-FIN-016 (KILITLI, K1): "Çek ve senet durumları portföy, banka, teminat, ciro, tahsil, karşılıksız, iade/protesto ve
> ters akışı kapsar." DEC-FIN-006: a cheque or note is a financial source on the same distribution engine (F-03).

- **Customer credit timing = COLLECTION (user decision 2026-09-27).** The customer's debt closes only when the
  instrument is collected; receiving it closes nothing. The instrument's payment / risk status is tracked SEPARATELY
  (the risk view below), so the exposure a held cheque stands for is visible without being a money event.
- **Shape.** Its own aggregate, `finance.CustomerInstruments` (kind `Cheque` | `PromissoryNote`, party + company
  account, serial, drawer, bank / branch — the bank is required for a cheque —, due date, receipt date, face value as
  exact text within the Settings profile's scale, currency, status) and the append-only
  `finance.CustomerInstrumentMovements` (one row per instrument version). The facts never change after the receipt.
- **Lifecycle (only what the decision names; `CustomerInstrumentRules`).** receive → `InPortfolio`;
  `DepositForCollection` → `AtBankForCollection` (a Finance bank account: approved, usable, same currency);
  `WithdrawFromBank` back to the portfolio (the pre-collection reverse flow); `Dishonour` → `Bounced` (cheque,
  "karşılıksız") | `Protested` (note); `ReturnToCustomer` (from the portfolio or after dishonour); collect →
  `Collected`. `Collected` and `ReturnedToCustomer` are final. The write guard and `CK_CustomerInstruments_State`
  hold the same rule in the model and in the database.
- **Money.** Receiving, depositing, dishonouring and returning have NO money effect: the customer's debt stays open.
  Collection is the ONE money effect: in one save a recorded receipt source (the manual-bank-receipt shape, so F-02
  shows it and F-03 distributes it at the face value) and exactly one money event of its own kind
  (`MoneyEventKinds.CustomerInstrumentCollected` = 3). The instrument names that source once
  (`UX_CustomerInstruments_CollectionSource`), its version is the concurrency token, and ADR-011 replays the key: a
  replay, a stale retry or a race never credits the customer twice. At collection the owners are read again (bank
  account, party account, the Settings profile in effect on the collection date) and the period follows the
  collection date (K1, the host's `occurredOn` rule). The collection's receipt source is created already recorded at
  version `1` (it never passed through a draft), so an F-03 allocation of it names `expectedSourceVersion: "1"`. The
  face value is judged by the approved
  `finance.manual-bank-receipt.v1` profile, because collection records exactly such a receipt.
- **HTTP.** `POST /api/v1/finance/customer-instruments` (receive), `POST …/{id}/status-changes`,
  `POST …/{id}/collection`, `GET …?cursor=` (newest received first), `GET …/{id}` (with the movements and the
  `availableActions` the actor may take now — the state machine intersected with fresh grants). Commands need an
  `Idempotency-Key` and answer 200 / 422 / 409 (403 / 503 code-less); the route id must equal the body's (else 400).
  A missing instrument (422 `instrument_not_found`) and a stale version (409) are the key's terminal answers.
- **Authority.** Own narrow names (`FinancePermissionNames.CustomerInstrument*`): `finance.customer-instrument.read`,
  `.amount.read`, `.receive`, `.status.change`, `.collect`. The central registry must know them; until then the port
  answers `Unavailable` (503). Collection also needs the caller's `finance.bank-account.read` and
  `accounting.periods.read`, and receiving needs Cari's party read (the party port). Every amount — command result,
  replay, list, detail — is disclosed only with a fresh `.amount.read` (#497 P2-1).
- **Audit.** `finance.customer-instrument.received.v1` / `.status-changed.v1` / `.collected.v1` on the instrument, plus
  `finance.manual-receipt.recorded.v1` (channel `CustomerInstrument`) on the collection's source; no amount in audit
  JSON; the source channel is the host's (Web over HTTP).
- **Migration** `20260927180000_AddCustomerInstruments`: the two tables, the command record's sixth target
  (`CustomerInstrumentId`), `CK_MoneyEvents_Kind` widened to `(1, 2, 3)`. Down refuses with `THROW 51051` while any
  instrument, movement, instrument command or collection money event is stored.
- **Screen.** F-02's new-receipt page has "Tahsilat aracı" (bank / POS draft | customer cheque or note); the latter
  receives into the portfolio. The F-02 list shows the portfolio (hidden for an actor without its read grant) and opens
  one instrument (`?cekSenet=<id>`) with its facts, history and the server-offered next steps; a collected instrument
  links to its receipt source. No new route or shell capability.
- **Risk view (user decision 2026-09-27, read-only).** `GET /api/v1/finance/customer-instruments/risk?asOf=YYYY-MM-DD`
  (optionally `&partyId=&companyAccountId=`, both or neither, else 400; `asOf` exact ISO, else 400). It is the picture
  ON `asOf` (point in time, K3 5332370492 P2-1): only instruments received on or before `asOf` count, and each one's
  state is the status of its last movement dated on or before `asOf`. Every movement carries a business date — the
  receipt date, the status change's `occurredOn`, the collection date — so no transition falls back to the recording
  instant; a step recorded later but dated earlier counts from its business date. Per customer account and currency —
  and their total per currency (the company total, or the one customer's) — the count and exact face sum by risk
  state on that day: in portfolio not yet due (due on or after `asOf`) / overdue (due before), at the bank
  for collection, dishonoured (karşılıksız / protestolu), returned, collected, plus the **open exposure** = received and
  neither collected nor returned (portfolio + bank + dishonoured). Currencies are never added. Every sum, an empty
  bucket's zero included, is written at the currency scale (P3-1, e.g. `0.00`): the approved Settings profile's scale
  for the currency on that day, or — when Settings cannot answer for the day — the widest scale of the stored face
  values of that currency; a digit is never cut. Same read grant as the
  portfolio (`finance.customer-instrument.read`, no new name); every amount only with `.amount.read` (counts stay).
  Facts only: no limit, threshold or warning (OPEN-010 stays open); no money effect. Shown on the F-02 list under the
  portfolio (company view with per-customer lines) and on the new-receipt page for the entered customer account
  ("Çek/senet riski"). The query is a company-filtered projection; the bucketing is `CustomerInstrumentRiskPolicy`.
- **Not here, with the blocker that holds it:**
  - ~~"ciro"~~: decided by SINAN-CEVAP 7555933914 and implemented in P2-f1a (see "P2-f1a: endorsing a customer
    instrument to a supplier" at the top);
  - "teminat" (to a bank as collateral): the risk/limit effect needs OPEN-010 (haircut / risk policy) and a credit
    facility master;
  - the reverse flow AFTER collection (a collected cheque coming back): FIN-T06 reverses only an original manual
    receipt, so it refuses the collection source (`finance_reversal_source_not_original_receipt`) until decided;
  - the journal (portfolio / bank / customer accounts): chart of accounts NEEDS-BUSINESS 5740501573 and voucher
    approval 5740501655 (ACC-V1);
  - bank statement matching of the collection: OPEN-016 (no bank integration in the first release);
  - given (outgoing) cheques / notes and DBS (DEC-FIN-008): not part of this contract.

## First-release party ledger (cari hesap ekstresi)

A READ of one party account's recorded Finance facts (`IPartyLedgerService`, `PartyLedgerService`,
`GET /api/v1/finance/party-ledger?partyId&companyAccountId&from&to`, exact ISO dates, inclusive range).

- **Rows (derived only from stored facts, never from drafts):** an admitted open item (debit, dated by the UTC day
  Finance admitted it — the approved official-invoice source carries no document date yet); a recorded receipt's money
  event (credit; a POS receipt at its gross, DEC-FIN-014); a FIN-T06 reversal counter-event (debit, its OWN row, linked
  to the original through the approved proposal); a cheque / note collection's money event (credit, linked to the
  instrument); a recorded payment's outgoing money event (debit). Each is one stored row read once: a replayed command
  stored nothing new, so nothing is counted twice. A money-event kind the ledger does not know fails the read (500)
  rather than hiding a row.
- **Not rows:** drafts (no money event), F-03 allocations (DEC-FIN-006: a distribution is not a second movement; it
  never moves the balance), portfolio receipts and status changes (no money effect, DEC-FIN-016).
- **Balance:** per currency (OPEN-012: never converted or added), starting at ZERO on the range's first day —
  `carryForward = NoneOpen018`: OPEN-018 (devir / carry-forward) is open, so nothing before the range is carried in.
  Debit balance = the party owes. Exact decimal text; every amount of a currency at the widest scale its rows carry.
- **Authority:** `finance.party-ledger.read` measured before the read and again after it; every amount, total and
  balance (and a balance's side) only with a fresh `finance.party-ledger.amount.read`, otherwise `Redacted` /
  `Unavailable`. The names are owner declarations; until the central registry knows them every call is 503, and a
  human grants them. Company fence: the tenant-filtered context; the context must be the request's.
- **Refusals:** 400 for a malformed request (an empty id, `to < from`, a non-ISO date); 422
  `finance_party_ledger_too_many_entries` above `PartyLedgerRules.MaximumEntries` (1000) rows —
  ASSUMPTION-FIN-LEDGER-ROWS, a technical response-size guard, refused rather than cut because a cut ledger shows a
  wrong balance.
- **Screen:** on the F-02 list (no route or capability of its own yet): `/finans/tahsilatlar?ekstreCari&ekstreHesap&
  ekstreBaslangic&ekstreBitis`, opened as "Cari ekstre" from the new-receipt page (the customer context) and from a
  receipt detail. Each row opens its source on the existing screens; an open item has no screen yet.
- **No migration, no index, no write, no raw SQL.** Tests: unit `PartyLedgerServiceTests`; SQL
  `FinancePartyLedgerSqlServerRelationalAcceptanceTests` (service on SQL, HTTP through the real permission port);
  browser fin01 `FIN01-07`.

## Validation

- `tests/GoymenERP.Finance.UnitTests`: contract and adapter tests, plus `FinanceDraftPersistenceModelTests`. The latter checks schema, filters, the idempotency key, snapshot == model, the write guard and the payload hash, all without a database.
- `tests/GoymenERP.Api.IntegrationTests/FinanceDraftSqlServerRelationalAcceptanceTests.cs` runs on real SQL Server with synthetic owner ports:
  - save, reopen, save with a fresh version;
  - stale version, replay and conflict;
  - company isolation;
  - the real Unavailable adapters refuse every save;
  - rollback.
- `tests/GoymenERP.Finance.UnitTests/FinanceBankAccountTests.cs`: the FS0 model, write guard, payload hash and every refusal before any read.
- `tests/GoymenERP.Api.IntegrationTests/FinanceBankAccountSqlServerRelationalAcceptanceTests.cs` runs FS0 on real SQL Server (synthetic permission and currency ports):
  - propose, refusal of self-approval, one approval by another user, then the draft saves against it through the real reader;
  - company isolation;
  - replay and conflict, across commands too;
  - currency outside the candidates, and the real unavailable Settings adapter;
  - racing approvals, and the database's own Ö4 check;
  - rollback.
- `tests/GoymenERP.Api.IntegrationTests/FinanceRecordSqlServerRelationalAcceptanceTests.cs` (FIN-T05a) runs the Record on real
  SQL Server: the product's undecided rule refuses and stores nothing; with a synthetic open-period TEST INPUT (not a
  policy) one money event, every answer of its key, company isolation, a race of two records (one event) and the
  51051 Down refusal.
- DEC-FIN-014: `tests/GoymenERP.Finance.UnitTests/PosCollectionContractTests.cs` (exact net, refusals, wire shape and
  hash, no supplier POS) and `PosCollectionServiceTests.cs` (in memory: save, reopen, record once, replay, stale
  version, company fence, Web audit, allocation at gross closes the open item); SQL:
  `FinanceRecordSqlServerRelationalAcceptanceTests.A_customer_POS_collection_closes_the_debt_at_gross_and_keeps_net_and_commission_in_one_money_event`
  and `…The_POS_migration_rolls_back_only_while_no_POS_fact_is_stored`; HTTP on SQL:
  `FinanceCommandApiSqlServerRelationalAcceptanceTests.A_customer_POS_collection_is_saved_reopened_and_recorded_once_over_HTTP`.
- DEC-FIN-016: `tests/GoymenERP.Finance.UnitTests/CustomerInstrumentContractTests.cs` (the state machine, receive
  checks, wire shape, payload hash, permission names), `CustomerInstrumentServiceTests.cs` (in memory: receive, reopen,
  deposit, collect once, replay / stale / other actor, F-03 closes the open item, FIN-T06 refuses the collection
  source, company fence, Web audit, parsed-JSON redaction) and `CustomerInstrumentPersistenceModelTests.cs` (model and
  write guard), `CustomerInstrumentRiskPolicyTests.cs` (risk states, exact sums, exposure, redaction) and the service's
  risk case; SQL: `FinanceCustomerInstrumentSqlServerRelationalAcceptanceTests` (journey, race, redaction, 51051, the
  risk view) and
  HTTP on SQL: `FinanceCustomerInstrumentApiSqlServerRelationalAcceptanceTests`; browser: fin01 `FIN01-06`.
- None of this is browser evidence (except fin01).

## MOD-01: the Sales customer risk-input port

`FinanceSalesPartyRiskReadPortV1` answers the Sales-declared `ISalesPartyRiskReadPortV1` (registered in
`AddFinanceServices`; Finance.Infrastructure references Sales.Application for the port contract only, the Logistics AT-024
shape). It reads Finance's own company-filtered rows, untracked, and writes nothing; it carries no authority (the Sales risk
read measures `sales.drafts.read` and discloses amounts only with `sales.orders.price.read`).

- **Open receivables:** the outstanding amount of every OPEN open item of the party's company account, summed per currency as
  exact decimal text and handed over as `decimal` only when it round-trips exactly. The admitted items are approved official
  invoice installments, so the figure includes taxes. A row that does not parse, or another source kind, makes the figure
  `Unavailable` — never a partial sum.
- **SAT-D492 (risk port shape, supersedes the per-currency netting below for the Sales risk read):** the port answers the GROSS
  open receivables — plus the part of every recorded outgoing payment to the account not linked to a supplier invoice (a refund,
  SINAN-CEVAP 7545246157; review A P1-1: it reverses customer credit and is netted in TL with every other item, never floored
  per currency) — and a separate `BalanceDeductions` figure (`finance.balance-deductions`): the unallocated payments, received
  opening advances/overpayments plus every OPEN supplier invoice installment of the same account, due or not (`official.incoming-invoice-installment.v1`, `opening.payable-invoice.v1`; SAT-D490). A supplier advance/overpayment we gave
  is neither (SAT-D494); an unknown payable kind or unreadable row makes the figure `Unavailable`. Sales nets the two in TL at the
  check day's TCMB selling rate and floors the balance at zero before the order stages (`SalesCustomerRiskCalculator`). The credit
  panel (`FinancePartyCreditPanelService`) keeps its per-currency view below (`OpenReceivablesAsync(netPayments: true)`).
- **Unallocated payments (SAT-D52):** deducted per currency from the open receivables of the SAME currency, down to zero and
  never below (a larger advance does not reduce other stages or currencies; EK7 open item). A payment is a recorded bank/POS
  receipt (`MoneyEventKinds.ManualBankReceiptRecorded`) or a collected cheque/note (`CustomerInstrumentCollected`); its
  unallocated part is `FinanceSourceAllocationStateRow.UnallocatedAmountText`, or the whole amount without a state row. A payment
  with an APPROVED reversal is excluded (the reversal event itself is not a payment). An uncollected cheque or DBS has no money
  event and never counts (DEC-FIN-008/016). Recorded R47 outgoing payments to the same account (`OutgoingMoneyEventRow`,
  e.g. a refunded advance) are netted off that unallocated credit per currency, down to zero (review A P2-1; a supplier payment
  to a party that is both can only make the deduction smaller). Any payment, state or outgoing row Finance cannot read → the
  receivables are `Unavailable` (no partial deduction). No customer named (empty party or account) → `Unavailable`
  (`finance_customer_unidentified`), never a recorded zero. Allocation (matching) continues separately; this read touches nothing.
- **Credit limit:** read from Finance's own master (API-85a L1 below). The one APPROVED record of the account gives
  `Available` with its single amount and currency (`taxBasis` null); no record, or an approved removal, is `NoSource`
  (`finance_credit_limit_not_set`: "limit yok", never zero or unlimited); two approved records, a record of another party or
  an unreadable amount/currency is `Unavailable` (`finance_credit_limit_unreadable`); an empty party or account is
  `Unavailable` (`finance_customer_unidentified`).
- **Collateral:** Finance owns it (SAT-D51; the Cari card only shows it), but no master exists on main (W4-RISK); it is
  `NoSource`. The collateral haircut is `OPEN-010` (open) and is not applied here: collateral is a net-risk
  input and never enters the gross risk.

## MOD-15: open-item direction (borç / alacak) — FNS-D2, FNS-D7

Plan: `docs/delivery/FINANS_HAZIRLIK_PLANI_v1.md` §3 (F1). Decisions: FNS-D7 ("Evet alacak say, alış ile satış ayrı
olacak biri borç biri alacak sayacak"), ALS-D42 (supplier debt is not netted off sales risk), ALS-D44 (this is the
Finance conversation's work; Purchasing's incoming-invoice finalisation, Purchasing API-54, waits for it).

| Part | What |
|---|---|
| `FinanceOpenItemDirectionV1` | `Receivable` (the party owes the company — a sales invoice installment, THP 120) / `Payable` (the company owes the party — a purchase invoice installment, THP 320). Never caller-chosen: `FinanceOpenItemDirections.FromSourceKind` is the one mapping |
| Source kinds | `official.invoice-installment.v1` → receivable (unchanged); `official.incoming-invoice-installment.v1` → payable; written by the MOD-04 invoice admission port (below) once Purchasing's finalisation (A5) calls it. The CSV import still admits sales installments only |
| Migration `20261102134844_AddOpenItemDirection` | Adds `OpenItems.Direction`, fills 1 on every stored row (FNS-D7), then NOT NULL with no database default; the C# property is `required` too, so no writer can forget it. `CK_OpenItems_Direction`: 1 or 2, and each official kind only with its own direction. `Down` refuses with `THROW 51051` while any payable exists (forward fix) |
| Read (FI04) | `FinanceOpenItemViewV1.Direction` (stored metadata, shown without the amount grant); an unknown stored value fails closed |
| Party ledger | A payable is its own kind `PayableOpenItem` in the **credit** column; a receivable stays `OpenItem` in the debit column. Both rows stay; nothing is netted |
| Sales risk (MOD-01) | Reads only receivables; a payable of the same party is neither added nor makes the figure unavailable |
| Allocation (F-03) | A receipt closes only a receivable: `finance_allocation_direction_mismatch` otherwise. Closing a payable with a receipt is an offset (plan API-07), its own approved operation |

Not in this slice (plan F2/F3): the direction quarantine for direction-less imports (No 22, with a CSV v2), payable
allocation of outgoing payments and the outgoing-payment purpose (TEK-02: the risk read still nets every recorded
outgoing payment to the account as a refund). The balance summary (API-04) and the MOD-04 admission port are the next
sections.

## F1b / API-04: party balance summary (cari bakiye özeti) — FNS-D6, FNS-D10

`GET /api/v1/finance/party-balance?partyId&companyAccountId` → `PartyBalanceView`: per currency, the party ledger's
debit / credit totals and balance over **all** of the account's recorded facts (no range, so no carry-forward question;
an account with more than `PartyBalanceRules.MaximumFacts` facts — ASSUMPTION-FIN-BALANCE-FACTS, a technical memory guard —
is refused 422 `finance_party_balance_too_many_facts`, never summed from a cut set), plus `openReceivable` / `openPayable` — what is still outstanding on OPEN receivable and payable items
(MOD-15). The ledger's two authorities (`finance.party-ledger.read`, `.amount.read`); without the amount grant every
amount and the balance side are withheld. Currencies are never converted or added; nothing is netted for risk
(ALS-D42); nothing is written. A money-event kind the ledger does not know, a reversal whose original is missing, an unknown
direction or an unreadable amount makes the summary — and the ledger itself — 503 rather than a wrong figure. Screen: the card above the party ledger (`PartyLedger.tsx`).

## MOD-04: finalised invoice → open items (F2a) — FNS-D2, FNS-D7, DEC-FIN-005

Plan: `docs/delivery/FINANS_HAZIRLIK_PLANI_v1.md` §5.2 (API-10/11/12). The invoice core (import from Mikro, matching,
finalisation) belongs to Sales and Purchasing (ALS-D44); Finance only admits the finalised result.

| Part | What |
|---|---|
| `IFinanceInvoiceOpenItemAdmissionPortV1` | Synchronous, idempotent in-process port (no HTTP surface). `Producer` fixes the kind and direction: `Sales` → `official.invoice-installment.v1` receivable, `Purchasing` → `official.incoming-invoice-installment.v1` payable. The producer measures its own finalisation grant and Finance fences every admission with its host-owned authority (row below); the caller's company and actor must equal the server context |
| Authority | Every admission is fenced twice (before any read and right before the save) by the host-owned `IFinanceInvoiceOpenItemAdmissionAuthorityV1` (F-03 pattern; no grant named here; an unmapped composition is unavailable). Binding the caller to its `Producer` and the audit permission code are decided when S5/A5 wire the port |
| Installments | One open item per installment, numbered 1…n, positive exact amounts, a due date each (SAT-D86, ALS-D24) |
| Foreign currency | The invoice's one rate (SAT-D172 / ALS-D41) in `ExchangeRateText` and each installment's TL equivalent, computed by the producer's calculator, in `FunctionalAmountText`; both null for a TL invoice. `CK_OpenItems_Exchange` enforces all-or-none with explicit `IS NOT NULL` (a CHECK passes on UNKNOWN). Both columns are immutable after admission |
| Idempotency | One save writes the receipt (`OpenItemSourceBatches`: key hash, payload hash, actor, result), the open items and the audit event `finance.invoice-open-items.admitted.v1`. Same key + payload + actor replays; same key with another payload or actor is `IdempotencyConflict`; the same `AdmissionId` under a new key (a resend by another authorised user, SAT-D208) replays with the same payload and is refused `finance_invoice_admission_identity_conflict` otherwise; the same invoice with the same rows under a new admission is a reuse (no second open item); with other rows it is refused `finance_invoice_already_admitted` — a changed invoice is cancelled and re-issued by its owner (SAT-D96, F2b) |
| Migration `20261102220923_AddOpenItemInvoiceExchange` | Adds the two nullable columns and the constraint. `Down` refuses with `THROW 51051` while any row carries exchange data (forward fix) |

Not registered in the host yet: the producers' finalisation ports (Sales S5, Purchasing A5) wire it when they exist.
Not in this slice: opening balances (API-14), currency revaluation (API-95). Invoice cancellation is F2b (below).

## API-11: invoice cancellation → open-item reversal (F2b) — SAT-D96, FNS-D14

When the producer records that a finalised invoice was cancelled outside the ERP (e-Fatura RED / e-Arşiv iptal), Finance
closes that invoice's open items with a reversal. Nothing is deleted.

| Part | What |
|---|---|
| `IFinanceInvoiceOpenItemCancellationPortV1` | Synchronous, idempotent in-process port (no HTTP surface), like the admission port. `Producer` fixes the source kind; `InvoiceId` + `InvoiceVersion` name the admitted invoice; `Reason` is short canonical text (≤ 512) kept on the receipt and the audit |
| Authority | Fenced twice (before any read and right before the save) by the host-owned `IFinanceInvoiceOpenItemCancellationAuthorityV1`; no grant named here; an unmapped composition is unavailable. The caller's company and actor must equal the server context |
| Effect | Every open item of the invoice keeps its original amount and becomes `Status = 3` (Cancelled) with outstanding `0`, version +1. One `InvoiceCancellationItems` row per item holds the reversed amount; the party ledger shows it as its own row on the UTC day of the cancellation — `OpenItemCancellation` (credit, reverses a receivable) or `PayableOpenItemCancellation` (debit, reverses a payable) — so the account balances back. FI04 shows `Cancelled`; the risk port and allocation already count only `Open` items |
| Refusals | An invoice Finance never admitted (`finance_invoice_not_admitted`), another version (`finance_invoice_version_mismatch`), an invoice already cancelled under another id (`finance_invoice_already_cancelled`), or any item with an active allocation while `ReleaseActiveAllocations` is false, (`finance_invoice_cancellation_has_allocations`), or stored amounts/item state the cancellation cannot read back safely or an outstanding amount that active allocations do not explain (`finance_invoice_cancellation_state_not_understood`; nothing is written). SAT-D96 (8 Kasım 2026): an allocated invoice is not refused for good — the producer shows the warning and calls again with `ReleaseActiveAllocations = true`; Finance then releases every active allocation in the same save (the amount returns to its source's unallocated remainder, so the customer advance stays) and writes no cash or bank movement (DEC-FIN-006) |
| Idempotency | One save writes the receipt (`InvoiceCancellations`: key hash, payload hash, actor, answer), the reversal rows, the item changes and the audit event `finance.invoice-open-items.cancelled.v1`. Same key + payload + actor replays; same key otherwise is `IdempotencyConflict`; the same `CancellationId` under a new key (SAT-D208) replays with the same payload and is refused `finance_invoice_cancellation_identity_conflict` otherwise. One cancellation per invoice and kind (unique index) |
| Migration `20261107131505_AddInvoiceCancellations` | Adds the two tables and widens `CK_OpenItems_Status` to `(1, 2, 3)`. `Down` refuses with `THROW 51051` while any cancellation or cancelled item is stored (forward fix) |

Not registered in the host yet: the producers' cancellation commands (Sales, Purchasing) wire it when they exist.

## API-20: supplier payment → payable allocation (F3a) — DEC-FIN-006

A RECORDED manual bank payment (R47, money out) is applied to one or more open PAYABLE items. Like the receipt
allocation (F-03) it is not a money event and not a ledger row: the payment's one outgoing money event stays the only
fact; the allocation records how much of it settles which supplier item. Party balance "open payable" falls by itself
because it sums the outstanding of open payables.

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/payment-allocations` (`CreateFinancePaymentAllocationV1`), `POST …/{allocationId}/release` (`ReleaseFinancePaymentAllocationV1`, body `ReleaseFinanceAllocationRequest`), `GET` list (window of 50) and detail. Same status codes, idempotency header rule and replay headers as `/api/v1/finance/allocations` |
| Authority | The existing `finance.allocation.write` / `finance.allocation.read` permissions (no new name, no grant). Fenced before the first read and right before the save; context company/actor must match |
| Rules | Payment `Status = Recorded` with its one outgoing money event (same amount, account, currency); same company, `CompanyAccountId` and currency as the item; item `Open` and `Direction = Payable` — a receivable is `finance_allocation_direction_mismatch` (an offset is its own operation, API-07); positive exact decimal text ≤ payment unallocated (`finance_allocation_exceeds_source`) and ≤ item outstanding (`finance_allocation_exceeds_open_item`); expected payment and item versions (`version_conflict`); reason required. Outstanding zero closes the item; release restores the payment balance and reopens the item |
| Persistence | `PaymentAllocations` (company-leading FKs to `ManualBankPayments` and `OpenItems`, `CK_PaymentAllocations_*`, status rule = `CK_Allocations_Status`) and `PaymentAllocationStates` (one concurrency row per payment: original/unallocated amount). Write guard: an allocation changes only by a versioned Active → Released step; a state changes only its unallocated amount and update stamp. The receipt allocation tables are untouched |
| Idempotency | `finance.Commands` rows `finance.payment-allocation.create.v1` / `.release.v1` target the payment (`ManualBankPaymentId`), so the command table's schema and exactly-one-target rule are unchanged; the allocation id is in the stored answer. State refusals are recorded terminal answers that the same key replays. Audit `finance.payment-allocation.created.v1` / `.released.v1` |
| F2b | Invoice cancellation also refuses (`finance_invoice_cancellation_has_allocations`) while a payable has an active payment allocation |
| Migration `20261107154419_AddPaymentAllocations` | Pure DDL up (two tables). `Down` refuses with `THROW 51051` while any payment allocation or payment allocation state is stored (forward fix) |

Not in this slice: the payment allocation screen (the receipt allocation UI is the model), a payment reversal (API-23,
which must refuse while a payment allocation is active) and advances (API-21). Cross-currency allocation (API-22) is FX-D
below; the "same currency as the item" rule above holds when `AmountCurrencyId` is not used.

## FX-D: cross-currency receipt / payment allocation (FNS-D159, FNS-D160, FNS-D164)

| Part | What |
|---|---|
| Request | `AmountCurrencyId` (optional) on both create requests names the foreign side of a TRY / foreign pair; `Amount` is in that currency. The TRY side is the amount at the source day's (`OccurredOn`) TCMB forex selling rate, kuruş, midpoint away from zero (`CrossCurrencySettlementCalculatorV1`); a foreign amount is never rounded |
| Closing rule | SINAN-CEVAP Issue #1189: a foreign source closes a TRY item when the remainder after it is above zero and below 0.01 of the foreign currency at the rate; the remainder is a realized exchange difference row with `State = 4` (rounding) |
| Refusals | `finance_allocation_rate_unavailable` (no rate for the day, or no Settings rate record composed), `finance_allocation_amount_currency_invalid` (the TRY side or nothing named), `finance_allocation_cross_currency_unsupported` (two foreign currencies), `finance_allocation_amount_invalid` (a TRY side finer than the stored balance, FNS-D16). Identity, version, direction and state refusals come first |
| Persistence | `ItemCurrencyId`, `ItemAmountText`, `ExchangeRateText`, `RateDay` on `Allocations` and `PaymentAllocations` (set together, `CK_*_CrossCurrency`; `AmountText`/`CurrencyId` stay the source side); a release never rewrites them |
| Readers | The item side is used by release, invoice cancellation, the dated open-item read, the balance transfer history, the detail reads, the sales invoice settlement proof and the official reversal proof; the realized exchange difference is measured on the item side |
| Ledger | `CurrencyConversionDebit` / `CurrencyConversionCredit` rows derived from the allocation (and the `…Reversal…` pair on release) keep each currency's balance equal to its open items; no money event |
| Migration `20261209190237_AddCrossCurrencyAllocations` | Columns, the two checks, and `CK_RealizedExchangeDifferences_Shape` widened with `State = 4`. `Down` refuses with `THROW 52583` while a cross-currency allocation or a rounding row exists (forward fix) |

## FX-F: approved party offset (cari mahsup) — FNS-D157, FNS-D156, FNS-D144

A party account's receivable open item is closed against the same account's payable open item by an offset that another
authorised user approves. No money event, allocation or second movement is produced; approval lowers both items' stored
outstanding by the offset amount in one save with the receipts and the audit events.

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/party-offsets` (`ProposeFinancePartyOffsetV1`), `POST …/{offsetId}/approval` (`ApproveFinancePartyOffsetV1`), `POST …/{offsetId}/rejection` (`RejectFinancePartyOffsetV1`), `GET …/pending`, `GET …/{offsetId}`. `Idempotency-Key` required; 200 / 403 / 409 (version, not pending, idempotency) / 422 (rule) / 503; replay headers |
| Authority | New names `finance.party-offsets.propose` / `.approve` (registered, company-wide only, not Critical, **not granted** to any role or seed; grant is a human gate), plus `finance.party-ledger.read` and `.amount.read` because the offset shows amounts. No shell capability yet (the screen is FX-F2) |
| Rules | One receivable and one payable item, both `Open`, same party and company account, same currency; the amount is positive and not above either outstanding; the offset day is not before either item's economic date and passes the period rule; expected item versions at proposal and the offset version at decision; one open proposal per item (`finance_party_offset_already_pending`, filtered unique indexes); an item with a balance-transfer position is refused (`finance_party_offset_item_transferred`); the approver is not the proposer (`finance_approver_is_proposer`, also `CK_PartyOffsets_Decision`); a rejection needs a reason and may come from the proposer (withdraw) |
| Currency | FX-F1b (SINAN-CEVAP Issue #1189 7578712468, "Kur farkı kaydedilsin"): a foreign-currency offset records, per leg, the realized exchange difference between the item's invoice rate and the offset day's TCMB forex selling rate in the approval's save (`RealizedExchangeDifferences.SourceKind` 3 = receivable leg, 4 = payable leg, `AllocationId` = the offset id); kuruş rounding per item; it appears in the realized exchange report and invoice candidates as `OffsetReceivable` / `OffsetPayable`. A missing rate records a pending fact the completion command completes later (FNS-D170). A lira offset records none. Without a composed rate source nothing is offset (`finance_party_offset_rate_source_unavailable`) |
| Migration `20261210073544_WidenRealizedExchangeSourcesForOffsets` | Widens `CK_RealizedExchangeDifferences_Shape` to `SourceKind IN (1, 2, 3, 4)`. `Down` refuses with `THROW 52585` while an offset leg fact exists (forward fix) |
| Readers | The dated open-item read (aging, FX valuation, AI due items) and the sales invoice settlement proof count approved offsets dated by their own day; the stored-outstanding readers (party accounts, balance summary, risk) need no change. An invoice with a proposed or approved offset is not cancelled (`finance_open_item_has_party_offset`), and a balance transfer refuses an account whose open item has one (`finance_balance_transfer_item_has_party_offset`); the offset reversal is a later slice. Only Proposed → Approved / Rejected is ever written (write guard) |
| Ledger | No ledger rows: the party's net balance per currency does not change (the receivable and payable item rows are already there) |
| Persistence | `PartyOffsets` (both legs on one row; status Proposed/Approved/Rejected; only the decision columns are ever updated; never deleted) and `PartyOffsetCommands` (immutable receipts, key per command name) |
| Migration `20261209235741_AddPartyOffsets` | Two tables, checks and indexes. `Down` refuses with `THROW 52584` while any offset or receipt is stored (forward fix) |
| Reversal (FX-F3) | `POST …/{offsetId}/reversals` (`ProposeFinancePartyOffsetReversalV1`: reversal id, the offset's expected version, occurred-on day, reason), `POST …/{offsetId}/reversals/{reversalId}/approval` / `rejection`, `GET …/reversals/pending`; `GET …/{offsetId}` also lists the offset's reversals. Maker-checker under the same two names (**ASSUMPTION, reversible**: no separate reversal permission; NEEDS-SINAN). Only an approved offset; at most one proposed or approved reversal per offset (`UX_PartyOffsetReversals_Live`); dated on or after the offset and in an open period. Approval restores both items' stored outstanding by the offset amount (`Open`, one version step each) and reverses each foreign leg's exchange-difference fact on the reversal day (append-only, the completing fact when one exists); the offset row never changes; no money event. The dated read restores the amount from the reversal day; the settlement proof no longer counts a reversed offset. The transfer and invoice cancellation still refuse an item with any non-rejected offset, reversed or not (conservative) |
| Migration `20261212131622_AddPartyOffsetReversals` | `PartyOffsetReversals` (decision checks shared with `PartyOffsets`, FK to the offset, live-reversal index). `Down` refuses with `THROW 52586` while any reversal is stored (forward fix) |

## FNS-D201 / E-41: DBS line tracking (DBS-1) — FNS-D3, DEC-FIN-008

A DBS line is a bank's DBS limit, in one direction: collection (a customer pays us through its bank; the line names the
customer account) or payment (our bank pays a supplier for us; the line may name one supplier account). No money moves:
a line and its assignments only track limit, usage and due dates.

| Part | What |
|---|---|
| HTTP | `GET /api/v1/finance/dbs` (lines with usage + pending proposals), `GET …/dbs/lines/{lineId}` (line, assignments, proposals), `POST …/dbs/proposals` (`ProposeFinanceDbsLineV1`: Open / ChangeLimit / Close), `POST …/proposals/{id}/approval` / `rejection`, `POST …/dbs/assignments` (`AssignFinanceDbsV1`), `POST …/assignments/{id}/settlement` / `cancellation`. Idempotency key, expected versions, 409/422 bodies |
| Authority | New names `finance.dbs.read` / `.propose` / `.approve` (company-wide, not Critical, **not granted**; role rows are ÖNERİ drafts). Every command also needs the party ledger reads (the screens show party item amounts). The proposer never approves (service and `CK_DbsProposals_Decision`) |
| Lines | Opened, re-limited and closed only by an approved proposal (maker-checker; SINAN-CEVAP Issue #1189 7872288211 item 2). The limit is the bank's figure; no rate, haircut or risk weight (OPEN-010). Currency: a Settings money currency candidate of the bank credit plan operation. One active line per bank account, direction, counterparty and currency (`UX_DbsLines_Active`); a line with open assignments does not close |
| Assignments | An open item (collection → receivable of the line's customer, payment → payable of the named supplier, if any), same currency, amount ≤ outstanding, due date ≥ the item's economic date; one open assignment per item (`UX_DbsAssignments_OpenItem`). Usage = sum of open assignments; remaining = limit − usage. Above the limit the assignment is recorded and the answer and audit say so (SINAN-CEVAP Issue #1189 7872288211 item 1: warn, never block) |
| Settlement | DEC-FIN-008: the bank's payment is recorded by the existing receipt or bank payment command and allocated; only that active allocation on the same item for the same amount, made after the assignment and from a bank receipt or bank payment (never cash), settles the assignment (one allocation settles one assignment). If that allocation is released later, the assignment uses the limit again, the line does not close and the item is not assigned twice; a new bank allocation re-settles it or it is cancelled with a reason. Known limit: the allocation's bank account is not matched to the line's bank (the line names the bank's party account, the treasury names our bank account; no mapping yet). A rejected or withdrawn DBS invoice is cancelled with a reason; usage returns |
| Not in DBS-1 | Net risk (DBS-secured vs. unsecured split in the party risk port, DEC-FIN-008) — the risk engine is OPEN-010; the screens are DBS-2 |
| Persistence | `DbsLines`, `DbsProposals`, `DbsAssignments`, `DbsCommands`; CompanyId filter on all; only limit/status, a single decision and a single closure are ever updated; never deleted |
| Migration `20261219173401_AddDbsLines` | Four tables, checks and filtered unique indexes. `Down` refuses with `THROW 52591` while any row exists (forward fix) |

## KK-1a: company credit card (şirket kredi kartı) — FNS-D201 (E-42), FNS-D9, DEC-FIN-015

| Part | What |
|---|---|
| HTTP | `GET /api/v1/finance/company-cards` (cards with usage + pending proposals), `GET …/company-cards/{cardId}` (card, proposals, spends, statements with their payment links), `POST …/proposals` (`ProposeFinanceCompanyCardV1`: Open / ChangeLimit / Close), `POST …/proposals/{id}/approval` / `rejection`, `POST …/spends` / `…/spends/{id}/cancellation`, `POST …/statements`, `POST …/statement-payments`. Idempotency key, expected versions, 409/422 bodies |
| Authority | New names `finance.company-cards.read` / `.propose` / `.approve` / `.record` (company-wide, not Critical, **not granted**; role rows are ÖNERİ drafts). The proposer never approves (service and the proposal decision check) |
| Cards | Opened, re-limited and closed only by an approved proposal (maker-checker; SINAN-CEVAP Issue #1189 7872683579 item 1). Bank party and its company account, the payment bank account (our approved, money-movement-eligible treasury bank account in the card's currency, which the bank debits), a label, only the last four digits of the card (never the full number; a free text holding a Luhn-valid 15-19 digit number is refused), a Settings money currency candidate and the bank's limit. A card with off-statement spends or an unpaid statement does not close |
| Spends | Each slip: date, amount, document reference, spender, Settings expense type, optional description. A slip is never dated in the future. Usage = recorded spends − effective statement payments; remaining = limit − usage; above the limit the spend is recorded with the warning (as DBS). An off-statement spend is cancelled with a reason; a spend on a statement never changes |
| Statements | Created with the statement date, due date and the bank's reference (one statement per card and statement date); every recorded off-statement spend up to the statement date joins and the total is summed. Cut-off day, due-day rule and late payment stay NEEDS-SINAN (dates are typed per statement) |
| Payment | DEC-FIN-015 / FNS-D9: no new money movement. The recorded **bank** expense payment (the existing expense payment flow) is linked: recorded (with its record time; a record-first payment only once its record approval is given), of the one Settings expense type marked as the card statement payment (SINAN-CEVAP Issue #1189 7874145060, option A: the expense stays on the slips, accounting counts this item as the card debt closing), bank source, from the card's payment bank account, not rejected, same currency, recorded after the statement was created, not linked before, amount ≤ open. A payment rejected later no longer counts and the open amount returns |
| Accounting gate | When account mapping opens: an expense payment of the marked item that is not linked to a statement is neither an expense nor a card debt closing, so it needs a warning there; a malformed Settings answer (an unknown purpose, two marks) makes the whole expense catalog Unavailable, fail-closed |
| KK-1b: supplier invoice paid by card | `POST …/company-cards/payable-spends` (`RecordFinanceCompanyCardPayableSpendV1`, SINAN-CEVAP Issue #1189 7872683579 item 2): a spend that names the supplier's payable open item (at its expected version, open, card currency, amount ≤ outstanding, day ≥ the item's economic day and in an open record period; not transferred, no open DBS assignment) closes it by the amount in the same save (outstanding down, version +1, as an approved offset) — no money event; the debt becomes card debt and joins the statement like a slip (the expense stays on the invoice). Cancelling it before a statement returns the amount on the cancellation day (`CancelledOn`, version +1). The dated read replays both; the party ledger writes `CompanyCardPayment` (debit) and `CompanyCardPaymentCancellation` (credit) rows; an invoice cancellation or a balance transfer refuses an item a card payment touched (`finance_open_item_has_card_payment`), even after the card payment was cancelled (as for an offset: the correction is a return invoice). KK-1c (SINAN-CEVAP Issue #1189 7876968218 item 2): a foreign payable closes by a card in its currency; its realized exchange difference is recorded in the same save as source kind 6 (`CompanyCardPayable`, AllocationId = spend id) at the spend day's TCMB rate by the offset rule (`FinanceRealizedExchangeDifferences`), reversed on cancellation, completable like the others; without the Settings rate source it is refused (`finance_company_card_rate_source_unavailable`). The card debt stays in the foreign currency; its own exchange difference between the spend day and the statement payment day is not measured here (a separate item, #1496 review B P3-2). A legacy foreign payable without a booking rate records a `BaseUnknown` fact when the rate source exists; a host without the rate source closes only payables that carry no booking rate (#1496 review A P3). The ledger reads payment rows and cancellation rows separately, each up to the cap. `CancelledOn` is the UTC business day of the cancellation (as the other UTC-day stamps here). KK-1c (7876968218 item 1, option B): closing a supplier payable by card needs `finance.company-cards.record` **and** `finance.company-cards.approve` (one person enters it; no four-eyes). Migration `20261219214918_AddCompanyCardPayableSpends` (`PayableOpenItemId`, `CancelledOn`, `ExpenseItemId` nullable, exactly-one check); `Down` refuses with `THROW 52594` while such a spend exists. Migration `20261220011929_AddCompanyCardPayableExchangeDifferences` widens `CK_RealizedExchangeDifferences_Shape` to source kind 6; `Down` refuses with `THROW 52595` while such a fact exists |
| Not in KK-1a | KK-1b: a card-paid supplier invoice closing the payable as card debt (SINAN-CEVAP 7872683579 item 2). Screens are KK-2 |
| Persistence | `CompanyCards`, `CompanyCardProposals`, `CompanyCardSpends`, `CompanyCardStatements`, `CompanyCardStatementPayments` (one row per expense payment, FK to `ExpensePayments.Id`), `CompanyCardCommands`; CompanyId filter on all; only limit/status, a single decision, a single statement join or cancellation and the statement's payment stamp are ever updated; never deleted |
| Migration `20261219194744_AddCompanyCards` | Six tables, checks and filtered unique indexes. `Down` refuses with `THROW 52592` while any row exists (forward fix) |

## Manual bank payment: send for approval (SINAN-CEVAP Issue #1189 7884498226, option A; direct decisions R16-R18: 2, 10, 11, 13)

| Item | Behaviour |
|---|---|
| Flow | Draft save → **submit** ("Kontrol ettim ve onaya gönder") → approve (Onaylarım or the payment screen) → record. A saved draft is not in Onaylarım and is not approved; only a `Submitted` payment is |
| HTTP | `POST /api/v1/finance/manual-bank-payments/{paymentId}/submission` (`SubmitFinanceManualBankPaymentV1`, `SubmitManualBankPaymentRequest`: id, expected version). Same status codes, `Idempotency-Key` rule and replay headers as the approval. Command `finance.manual-bank-payment.submit`, audit `finance.manual-bank-payment.submitted.v1` |
| Authority | The draft save permission (`finance.manual-bank-payment.draft.save`) **and** being the payment's first preparer (decision 13, bank and cash alike; R8 / ADR-PRT-002 for the bank): another holder of the permission, a reviser included, is refused with `payment_submitter_not_preparer` (422, terminal, nothing changes). No new permission, role or grant. Decision 10: an earlier submitter of an older version is not excluded by history; the preparer, every reviser and the last submitter are. The submitter is on the preparer side (FNS-D118 as updated by this decision): the approve command refuses the preparer, every reviser and the submitter (`payment_approval_invalid`, 422); the Work source lists the submitter among the excluded deciders |
| Edit | Editing a submitted draft returns it to `Draft` and clears the submission fields; it must be sent again |
| Status | `ManualBankPaymentStatus.Submitted = 3`; the view carries `submittedBy` / `submittedAtUtc` (omitted until sent and on payments approved before this step). Existing drafts are not marked retroactively; they are sent with the same command |
| Persistence | `ManualBankPayments.SubmittedBy` / `SubmittedAtUtc`; `CK_ManualBankPayments_Status` admits 3 (undecided); `CK_ManualBankPayments_Submission` (draft: none; submitted: both; approved/recorded: none or both with approver ≠ submitter). The write guard admits Draft → Submitted, Submitted → Draft (edit) and Submitted → Approved; Draft → Approved is gone |
| Money | None. The money event is still written once at record |
| Record confirmation (decision 11) | The record asks for "Banka sonucu gerçekleşti" on a bank payment and "Kasa çıkışı gerçekleşti" on a cash payment; unchecked at first, never carried to another payment or version; the server keeps requiring `BankResultConfirmed` |
| Scope (decision 2) | Old and new bank drafts and cash payments all need the explicit submission; approved and recorded history is kept |
| List (R21, AG-058-54) | `GET …/manual-bank-payments` takes optional `mine=true` (the caller's own prepared payments) and `status=Draft|Submitted|Approved|Recorded` (exact; anything else 400), on the server with the company filter and the read permission checked before and after the read. Pages are newest-first by preparation time and id (stable on equal instants) with the opaque `nextCursor`; the screen loads the next page with it and keeps each row once. A cash row names its cash account from the cash account read |
| Outbox | No event is written here; the durable submission event for the receipt print (B lane) is not on the train |
| Migration `20261220095747_AddManualBankPaymentSubmission` | Columns and checks (DDL Up). `Down` refuses with `THROW 52598` while a submitted row or a submission field exists (forward fix) |

## API-23: manual bank payment reversal (maker-checker) — DEC-FIN-006, FNS-D14

A RECORDED manual bank payment is reversed only through a proposal that another authorised user approves (the same
maker-checker shape as the receipt reversal, FIN-T06). Approval writes one counter fact against the payment's one
outgoing money event; the original payment and its money event are never edited or deleted.

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/manual-bank-payments/{paymentId}/reversal-proposals` (`ProposeFinanceManualBankPaymentReversalV1`), `POST /api/v1/finance/manual-bank-payments/reversal-proposals/{proposalId}/approval` (`ApproveFinanceManualBankPaymentReversalV1`), `POST …/{proposalId}/rejection` (`RejectFinanceManualBankPaymentReversalV1`), `GET …/pending` and `GET …/{proposalId}`. Same status codes, `Idempotency-Key` rule and replay headers as the receipt reversal proposals |
| Authority | New names `finance.manual-bank-payment.reverse.propose` / `.reverse.approve` (registered, company-wide only, not Critical, **not granted** to any role or seed; grant is a human gate). Shell controls `finance.manual-bank-payments.reverse.propose` / `.reverse.approve` on the payment detail route |
| Rules | Payment `Recorded` with its one outgoing money event; expected payment / proposal version; reason required; one pending proposal per payment (`finance_reversal_proposal_already_pending`), one approved reversal per payment (`finance_source_already_reversed`); the approver is not the proposer (`finance_approver_is_proposer`, ordinal comparison); refused while a payment allocation is active (`finance_reversal_has_allocations`, release first, API-20); the reversal date passes the period rule (`finance_period_rule_unavailable` / period codes); the reversal date is not before the payment date (`finance_reversal_before_payment`, checked at proposal **and** again at approval; a pre-dated proposal can still be rejected). Date rule source: #66 round 20, coordinator `DELEGE` under Sinan's delegation (GECICI_VARSAYIM, not KILITLI; Sinan can revoke it on #66) |
| Receipt reversal (FIN-T06) | The same date rule now also holds for the receipt reversal: a reversal dated before the original receipt is refused with `finance_reversal_before_receipt` (422, `occurredOn`) at proposal and at approval; the refusal stores nothing and the proposal stays pending until a checker rejects it. Same #66 round 20 `DELEGE` source |
| Persistence | `PaymentReversalProposals` (status Pending/Approved/Rejected, filtered unique indexes `UX_PaymentReversalProposals_PendingPayment` / `_ApprovedPayment`) and `OutgoingMoneyEventReversals` (company-leading FKs to the payment, its original outgoing money event and the proposal; one reversal per original event). New alternate key `AK_OutgoingMoneyEvents_CompanyId_Id` |
| Idempotency / audit | `finance.Commands` rows `finance.payment-reversal.propose` / `.approve` / `.reject` target the payment; state refusals are recorded terminal answers the same key replays. Audit `finance.payment-reversal.proposed.v1` / `.approved.v1` / `.rejected.v1` |
| Party ledger | New entry kind `ManualBankPaymentReversal = 9`, side Credit (it cancels the payment's Debit), `sourceId` = proposal id, `reversesSourceId` = the reversed payment id. Balance and risk ports read it the same way |
| UI | Payment detail page: "Ödeme ters kaydı" panel (propose form; pending proposal with approve/reject for another authorised user; unknown outcome resends with the same key). Ledger row links to the reversed payment |
| Migration `20261111184316_AddPaymentReversals` | Two tables, indexes and the alternate key. `Down` refuses with `THROW 51051` while any payment reversal proposal or recorded payment reversal is stored (forward fix) |

## API-30: cash account master (kasa) — FNS-D24

A cash account is a definition only: no balance, no opening balance (API-14), no money movement. It follows the bank
account master (FS0): one actor proposes, a DIFFERENT actor approves or rejects (maker≠checker, in the service and in
the database). Decisions: Issue #66, 13 November 2026 — comment 6856195059 (Critical; every Settings currency; the
opening assumptions stay; the permission-loss test) and comments 6857132760 / 6857269313 (passivation and
reactivation, four rules below).

| Part | What |
|---|---|
| HTTP | `/api/v1/finance/cash-accounts`: `POST` propose (`ProposeFinanceCashAccountV1`), `POST …/{accountId}/approval` (`ApproveFinanceCashAccountV1`), `POST …/{accountId}/rejection` (`RejectFinanceCashAccountV1`), `GET` list (`GetFinanceCashAccountsV1`) and detail (`GetFinanceCashAccountV1`), `GET …/currency-candidates` (`GetFinanceCashAccountCurrencyCandidatesV1`). Passivation: `POST …/{accountId}/passivation`, `…/passivation/approval`, `…/passivation/rejection` (`ProposeFinanceCashAccountPassivationV1`, `ApproveFinanceCashAccountPassivationV1`, `RejectFinanceCashAccountPassivationV1`); reactivation the same under `…/reactivation` (`…ReactivationV1`). Every command takes the `Idempotency-Key` header (surrounding whitespace refused), a strict JSON body with `expectedVersion` (a rejection adds `reason`) and answers `CashAccountCommandResult`: 200, 422, 409; 401/403/404/503 code-less; the replay headers on a replay |
| Authority | Opening: `finance.cash-account.read`, `finance.cash-account.propose`, `finance.cash-account.approve` (a rejection runs under approve, ASSUMPTION-API30-2). Changes: `finance.cash-account.passivation.propose` / `.approve` and `finance.cash-account.reactivation.propose` / `.approve` (one pair per kind, ASSUMPTION-API30-4; a change rejection runs under the kind's approve, ASSUMPTION-API30-5). All company-wide; every propose/approve name is Critical; none is granted to any role or seed. Fenced before the first read, after every owner await, on replay and right before the save |
| Opening rules | Display name (canonical, ≤ 200) and a currency among Settings' money currency candidates (every Settings currency, checked on propose and again on approve; an unavailable source refuses). A proposed, approved or passive name is unique per company (`UX_CashAccounts_LiveName`, ASSUMPTION-API30-1, passive since ASSUMPTION-API30-6); a rejection frees it. Codes: `display_name_invalid`, `finance_value_does_not_fit`, `currency_not_a_candidate`, `cash_account_name_taken`, `cash_account_not_proposed`, `reason_invalid`; terminal and replayed: `cash_account_not_found`, `version_conflict`; the proposer's own decision is 403 (`finance_approver_is_proposer`) |
| Passivation / reactivation | Rules 1 and 4: the same two-person flow — a proposal under the kind's propose authority, then an approval or a rejection (with a reason) by a different actor under its approve authority; every step takes the account's expected version and moves it; the account changes state only on approval. Only an approved account is passivated (`cash_account_not_active`), only a passive one reactivated (`cash_account_not_passive`); one change at a time (`cash_account_change_pending`, ASSUMPTION-API30-7); a decision needs a pending change of its kind (`cash_account_change_not_pending`). Rule 2: a passivation is refused, on proposal (ASSUMPTION-API30-8) and again on approval, unless the balance reads zero — `cash_account_balance_not_zero` (422); a balance that cannot be read answers 503 (`cash_account_balance_unavailable` in the service result). Rule 3: a passive account is not active (`CashAccountView.IsActive` is true only for `Approved`) and a future cash movement command must refuse every account that is not active; it stays in the list and by id, to a read-only caller too |
| Shell (Finance 1.35, E-18) | Route `finance.cash-accounts.list` at `/finans/kasa-hesaplari` (screen `F-30-CASH-ACCOUNTS`) under `finance.cash-account.read`; three controls of it: `finance.cash-accounts.propose` (+ `finance.cash-account.propose`), `finance.cash-accounts.passivation.propose` (+ `finance.cash-account.passivation.propose`) and `finance.cash-accounts.reactivation.propose` (+ `finance.cash-account.reactivation.propose`). No new name; the decisions stay the Work inbox routes `/onaylarim/finance.cash-account*.v1/:approvalId`; no role or user receives any name here |
| Treasury desk (Finance 1.36, H-2; FNS-D204) | `GET /api/v1/finance/treasury-balances/{bank|cash}/{accountId}?throughDate=yyyy-MM-dd` (`GetFinanceTreasuryBalanceV1`, `FinanceTreasuryBalanceResponseV1`) wraps the AI-D43 read `IFinanceTreasuryBalanceReadV1` under the existing `finance.treasury-balance.read` (measured before and after the ledger read; registered, ungranted). Any other kind, an unknown or foreign account is a code-less 404; a date that is not one exact ISO day is 400; Denied 403; a ledger the owner cannot tell is 503, never a zero. The balance is exact signed text in the account's own currency, never summed or converted (FNS-D6). Shell route `finance.treasury-desk.view` at `/finans/hazine-masasi` (screen `F-05-TREASURY-DESK`) under the same name; the bank and cash lists stay under their own read names |
| Balance seam | `IFinanceCashAccountBalanceReader.ReadAsync(companyId, cashAccountId)` → `Zero` / `NotZero` / `Unavailable`; no amount crosses it. No cash movement exists, so the only registration (`NoCashMovementBalanceReader`, `TryAddScoped`) answers `Zero` for every account. The cash movement slice (API-31) replaces it with the real reading; nothing else in the master changes |
| Visibility | Proposals and rejections only to a caller who may propose or approve; a read-only caller sees approved and passive accounts (ASSUMPTION-API30-3); a hidden or foreign account is 404. `PendingChange` names a pending passivation or reactivation to every reader; `IsOwnProposal` / `IsOwnPendingChange` let a screen offer a decision only to someone else (ASSUMPTION-API30-9; the change rejection reason is kept in the row and the audit, not in the view) |
| Persistence | `finance.CashAccounts` (company query filter; status 1 proposed, 2 approved, 3 rejected, 4 passive; the latest change in `ChangeKind`, `ChangeStatus`, `ChangeProposedBy`, `ChangeProposedAtUtc`, `ChangeDecidedBy`, `ChangeDecidedAtUtc`, `ChangeRejectionReason` — earlier changes live in the command records and the audit). `CK_CashAccounts_Decision` keeps the opening decider ≠ proposer (binary collation) for approved and passive accounts; `CK_CashAccounts_StateChange` keeps a change consistent with the status and its decider ≠ its proposer (binary collation, explicit `IS NOT NULL`: a CHECK passes on UNKNOWN). The write guard allows only the reviewed opening and change transitions, each exactly one version step |
| Idempotency and audit | `finance.CashAccountCommands` keyed by (company, command, key hash) with the actor and the payload hash. Commands `finance.cash-account.propose` / `.approve` / `.reject`, `finance.cash-account.passivation.propose` / `.approve` / `.reject`, `finance.cash-account.reactivation.propose` / `.approve` / `.reject`. Terminal refusals (not found, stale version) are recorded and replay; the loser of a same-key race answers the winner's record. Audit `finance.cash-account.proposed.v1` / `.approved.v1` / `.rejected.v1`, `finance.cash-account.passivation-proposed.v1` / `-approved.v1` / `-rejected.v1`, and the same three for `reactivation` |
| Migration `20261112070144_AddCashAccounts` | The two tables. `Down` refuses with `THROW 51051` while any cash account or command is stored (forward fix) |
| Migration `20261113161917_AddCashAccountStateChanges` | Pure DDL up: the seven nullable change columns, `CK_CashAccounts_StateChange`, and the decision check and live-name filter widened to the passive status. `Down` refuses with `THROW 51051` while any account is passive or carries a change (forward fix); a store whose accounts never left their opening decision rolls back |

Not decided, so not built (NEEDS-SINAN): whether movements are held while a passivation is pending; whether a
reactivation re-checks the account's currency against today's Settings candidates. Not in this slice: cash movements
(API-31), transfers (API-32). The master screen (UI-05) came with E-18 (Finance shell 1.35, above).

## FIN-S15 / API-25: payment not tied to a party (masraf ödemesi) — FNS-D25

A bank or cash payment that is not tied to a party: one expense item kept **by identity** (never a free-text label)
and a mandatory description. It follows the manual bank payment flow: draft → approval by a different actor →
record. The recorded row itself is the money fact; no second movement row (no `OutgoingMoneyEvent`, no open item) is
written.

| Part | What |
|---|---|
| HTTP | `/api/v1/finance/expense-payments`: `POST` save draft (`SaveFinanceExpensePaymentDraftV1`), `POST …/{paymentId}/approval` (`ApproveFinanceExpensePaymentV1`), `POST …/{paymentId}/record` (`RecordFinanceExpensePaymentV1`), `GET` list (`GetFinanceExpensePaymentsV1`) and detail (`GetFinanceExpensePaymentV1`), `GET …/expense-items` (`GetFinanceExpenseItemsV1`), `GET …/draft-context` (`GetFinanceExpensePaymentDraftContextV1`). Commands take the `Idempotency-Key` header (surrounding whitespace refused) and a strict JSON body; 401/403/404/503 code-less; replay headers on a replay |
| Authority | `finance.expense-payment.draft.save`, `.draft.read`, `.approve`, `.record`: registered and company-wide, granted to no role or seed (a human gate). Fenced before the first read, on replay and right before the save |
| Rules | Source `Bank` (an approved, money-movement-eligible bank account) or `Cash` (an approved cash account; a passive one is refused); the amount is checked against Settings' approved money profile. Description required (trimmed, ≤ 1000): `expense_payment_description_required`, `expense_payment_description_too_long`. Expense item required and known: `expense_item_required`, `expense_item_unknown`. Approval by the preparer is refused (`payment_approval_invalid`, also `CK_ExpensePayments_Status`). Record needs `paymentConfirmed` (`expense_payment_not_confirmed`) and an approved payment (`expense_payment_not_approved`) |
| Expense item | FNS-D51/KIM-D49: current active `ExpenseType` entries from the existing Settings read port; empty without seed. The screen uses the owner name and retains the item id. Draft/Record recheck the latest list and Finance authority; historical reads and original-key replay retain their stored identity/result. Account mapping remains a separate gate. |
| Balance (FNS-D11/D22) | `IFinanceTreasuryBalanceGuard` answers sufficient / insufficient / unavailable; insufficient is a 422 (`finance_treasury_balance_insufficient`), never clipped. No treasury balance source exists yet, so the only registration (`UnavailableTreasuryBalanceGuard`) answers unavailable and a record returns 503 (fail-closed) |
| Cash passivation | Once a cash account has a recorded expense payment, `ExpensePaymentAwareCashAccountBalanceReader` stops answering `Zero` for it, so its passivation is refused until a real balance reading exists |
| Money operation | Temporarily the manual bank payment profile (`finance.manual-bank-payment.v1`) through `ExpensePaymentBinding`; a dedicated key is asked of the Settings owner (NEEDS-SINAN). Stored rows carry the profile id and version |
| Persistence | `finance.ExpensePayments` (company query filter; status 0 draft, 1 approved, 2 recorded; `CK_ExpensePayments_Status` keeps approver ≠ preparer in binary collation) and `finance.ExpensePaymentCommands` keyed by (company, command, key hash). Terminal refusals (not found, stale version) are recorded and replay. Audit `finance.expense-payment.created.v1` / `.updated.v1` / `.approved.v1` / `.recorded.v1` |
| Migration `20261115000505_AddExpensePayments` | Pure DDL up (two tables). `Down` refuses with `THROW 51296` while any expense payment or command is stored (forward fix) |

Not decided, so not built (NEEDS-SINAN): the treasury balance source and opening balances for the record-time check;
whether a cash account with a pending passivation may pay; a dedicated money operation key.

## FIN-S8 / API-32/34: transfer and currency exchange in one record (virman / döviz bozdurma) — FNS-D24

One committed record carries both legs (bank ↔ bank, bank ↔ cash, cash ↔ cash) of a money move; no second movement
is produced for either leg.

| Part | Behaviour |
|---|---|
| HTTP | `/api/v1/finance/cash-transfers`: `POST …/preview` (`PreviewFinanceCashTransferV1`, writes nothing), `POST` commit (`CommitFinanceCashTransferV1`), `GET` list (`GetFinanceCashTransfersV1`) and detail (`GetFinanceCashTransferV1`), `GET …/account-context` (`GetFinanceCashTransferAccountContextV1`). The commit takes the `Idempotency-Key` header (surrounding whitespace refused) and a strict JSON body; 401/403/404/503 code-less; replay headers on a replay |
| Authority | `finance.cash-transfers.read`, `finance.cash-transfers.commit`: registered and company-wide, granted to no role or seed (a human gate). Fenced before the first read, on replay and right before the save |
| Kinds | `SameCurrency`: one currency, the same amount text on both legs, no rate. `CurrencyExchange`: two currencies and the transaction rate (target units per one source unit; ≤ 18 integer and ≤ 10 decimal digits) on the same record. Both legs are checked against Settings' approved money profile of their currency |
| Rate check | `IFinanceCurrencyExchangeRateRule` answers consistent / inconsistent / unavailable. Rounding, quote direction and rate source are not decided, so the only registration (`UnavailableCurrencyExchangeRateRule`) answers unavailable and an exchange returns 503 `finance_exchange_rate_rule_unavailable` (fail-closed); an inconsistent rate is 422 `finance_exchange_rate_inconsistent` |
| Balance (FNS-D11/D22) | `IFinanceTreasuryBalanceGuard` on the source leg; insufficient is 422 `finance_treasury_balance_insufficient`, unavailable is 503. The default guard answers unavailable (no treasury balance source yet) |
| Rules | Accounts must be approved (a bank account also money-movement eligible with an IBAN); the same account on both legs is refused (`cash_transfer_same_account`); the period of `occurredOn` must be open; `transferConfirmed` is required (`cash_transfer_not_confirmed`) |
| Cash passivation | Once a cash account is named on either leg of a transfer, `TreasuryMovementAwareCashAccountBalanceReader` stops answering `Zero` for it |
| Money operation | Temporarily the manual bank payment profile (`finance.manual-bank-payment.v1`); a dedicated key is asked of the Settings owner (NEEDS-SINAN) |
| Persistence | `finance.CashTransfers` (company query filter; append-only; `CK_CashTransfers_Kind`, `_DistinctAccounts`, `_Confirmed`, `_Version`) and `finance.CashTransferCommands` keyed by (company, command, key hash). Only a successful commit is stored; a refusal writes nothing. Audit `finance.cash-transfer.recorded.v1` |
| Migration `20261115145712_AddCashTransfers` | Pure DDL up (two tables). `Down` refuses with `THROW 51458` while any transfer or command is stored (forward fix) |

Not decided, so not built (NEEDS-SINAN): the exchange rate consistency rule (rounding, rate source, quote direction),
a second-person approval for transfers, the treasury balance source, a dedicated money operation key, and the
exchange difference / accounting counterpart.

## F-005 D1: official sales invoice record — FNS-D17…FNS-D21, FNS-D26

Finance owns the official sales invoice (e-Fatura / e-Arşiv) that was issued outside the ERP. One person records it
by hand with its PDF, a different person approves it. Only an `Approved` record is the official fact; the Sales read
port (`ISalesOfficialInvoiceReadPortV1`, D3) will read approved records only. No edit, cancel or withdraw in D1.

**One "Kaydet" step: reserve → upload → record (#66 6860586175, FNS-D17 unchanged, PDF first).** The client first
reserves a server-generated record id (`POST …/reservations`, no body fields), then uploads the PDF to Documents with
the owner (`finance.official-sales-invoice`, that id), then records with the same id and the uploaded document. Each
step is resumable with its own `Idempotency-Key`. A reservation has no money effect, no expiry and is never deleted;
a PDF whose reservation is never recorded stays in the vault under Documents' own retention (nothing is deleted
here).

| Permission | Scope | Critical | Granted |
|---|---|---|---|
| `finance.official-sales-invoices.record` | Company-wide | No | Nobody (registered only) |
| `finance.official-sales-invoices.approve` | Company-wide | No | Nobody (registered only) |
| `finance.official-sales-invoices.withdraw` | Company-wide | No | Nobody (registered only) |

FNS-D26: the Finance and Accounting roles may later receive both permissions; the grant is a human gate and no role or
seed receives either here. Reading is not a third permission: a holder of either may read. FNS-D39: rejecting a
pending record is answered with the approve permission; withdrawing one's own pending record needs the withdraw
permission (registered here, granted to nobody; who receives it is a human gate) and the service also requires the
actor to be the recorder.

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/official-sales-invoices/reservations` (`ReserveFinanceOfficialSalesInvoiceV1`, needs the record permission), `POST /api/v1/finance/official-sales-invoices` (`RecordFinanceOfficialSalesInvoiceV1`), `POST …/{invoiceId}/approval` (`ApproveFinanceOfficialSalesInvoiceV1`, body carries the expected version), `POST …/{invoiceId}/rejection` (`RejectFinanceOfficialSalesInvoiceV1`, expected version and reason), `POST …/{invoiceId}/withdrawal` (`WithdrawFinanceOfficialSalesInvoiceV1`, expected version), `GET` list (window of 50, `pendingOnly=true` lists records waiting for approval) and `GET …/{invoiceId}` detail. Commands need the `Idempotency-Key` header; a replay answers the stored result with its first correlation (reservation and record: 200; approval, rejection and withdrawal: 200 or a recorded terminal 409 / 422) |
| Reservation | `finance.OfficialSalesInvoiceReservations` keeps the id, company, reserving actor and time. Only the reserving actor consumes it, once, in the same company: another actor, another company or an unknown id answers `reservation_not_found` (422, `invoiceId`) before the PDF is asked; a second record on a consumed id answers `invoice_already_exists` (409). The record's key references its reservation (`FK_OfficialSalesInvoices_OfficialSalesInvoiceReservations_CompanyId_Id`, restrict), so the database keeps every record on its own company's reservation |
| Documents owner kind | `finance.official-sales-invoice` (`FinanceDocumentOwnerLinkPort`, registered with the other owner kinds) answers through Finance's owner read (`IFinanceOfficialSalesInvoiceOwnerReadV1`): readable only for a reservation of the context company while the actor holds the record or the approve permission company-wide; another company or an unknown id is NotFound, no permission is Denied, a store fault is Unavailable. No new permission name |
| Record | Customer party, ETTN, official number, currency and the exact decimal text amounts (DEC-FIN-014): payable in the invoice currency, then payable, **tax base (`taxBaseFunctionalAmount`, required, FNS-D21)**, VAT and withholding in TL (functional). Amounts are validated as exact decimal text; the tax base, like VAT, must be non-negative. It is stored and shown only: no comparison with the Sales draft and no tolerance (FNS-D21). The validated, normalised text is stored (no leading zeros, the scale kept). The currency must be one of Settings' money candidates now, exactly as for a bank account (#66 6860586175): outside them `currency_not_a_candidate` (422), an unusable source 503 with the Settings code, a forbidden one 403; nothing is defaulted. Approval checks the currency again |
| PDF (FNS-D18) | `IFinanceOfficialSalesInvoiceDocumentPortV1` asks Documents with the actor's own read authority. The version must be a clean, downloadable `application/pdf` in the same company, owned by (`finance.official-sales-invoice`, the record id) — a PDF owned by anything else answers `document_owner_mismatch`. The SHA-256 comes only from the vault's metadata; the checked version and SHA-256 are kept, and approval re-checks the same owner and version (`document_changed` otherwise). Any failure fails closed |
| Approval (FNS-D21, FNS-D26) | The approver must differ from the recorder (`approver_must_differ_from_recorder`), checked per person in the service and again by `CK_OfficialSalesInvoices_Approval` in the database |
| Reject / withdraw (FNS-D39) | Only a pending record. The approver (approve permission, not the recorder: `approver_must_differ_from_recorder`) rejects with a written reason (`reason_required` when empty or padded, `finance_value_does_not_fit` above 1000 characters); the recorder withdraws their own record (`withdrawer_must_be_recorder` for anyone else). These rule refusals are 422 and not recorded. An approved, rejected or withdrawn record, or a stale expected version, answers the recorded terminal `version_conflict` (409); an unknown record `invoice_not_found` (422). The row stays with its trail (`RejectedBy`/`RejectedAtUtc`/`RejectionReason` or `WithdrawnBy`/`WithdrawnAtUtc`), version 2, and one audit event (`finance.official-sales-invoice.rejected.v1` / `.withdrawn.v1`). `CK_OfficialSalesInvoices_Approval` covers every state, the rejecter differing from the recorder and the withdrawer being the recorder. FNS-D20 is unchanged: an approved record never changes |
| Uniqueness | One record per company and ETTN (`ettn_already_recorded`), per company and official number (`official_no_already_recorded`) and per company and PDF content (`UX_OfficialSalesInvoices_PdfSha256` on CompanyId + PdfSha256, #66 6860586175): the same PDF content in a second record answers `pdf_already_recorded` (422, `pdfDocumentId`) with `existingOfficialNo`, the first record's official number, both on the check and when two records race at the save. Not recorded, so it is answered again under the same key. FNS-D39: the three unique indexes are filtered to live records (`[Status] IN (1, 2)`, pending and approved), so a rejected or withdrawn record frees its number, ETTN and PDF content while two live records still collide |
| Idempotency / audit | `finance.OfficialSalesInvoiceCommands` holds key hash, payload hash, actor and answer in the same save as the row and the audit event (`Finance.OfficialSalesInvoice`; a reservation: `Finance.OfficialSalesInvoiceReservation`, `finance.official-sales-invoice.reserved.v1`). ADR-011 §7: an authorized terminal refusal of the approval, `invoice_not_found` (422, another company's record included) or a stale version (409), is recorded alone (no business change, no audit event) and replayed with its first correlation. Refusals on the merits (a missing field, a duplicate, the recorder's own approval, a currency outside the candidates, a PDF answer) are not terminal and are not recorded. §8: a save that loses a race answers the winner's record for the same key, else `concurrent_change` (409) |
| Migration `20261111233047_AddOfficialSalesInvoices` | Pure DDL up (three tables: reservations, invoices, commands). `Down` refuses with `THROW 51051` while any reservation, official sales invoice or command is stored (forward fix): a reservation alone may already own an uploaded PDF |
| Migration `20261114073527_AddOfficialSalesInvoiceRejectionAndWithdrawal` | Pure DDL up: five nullable trail columns, the three unique indexes filtered to live records and the approval check widened to the rejected and withdrawn states. `Down` refuses with `THROW 51273` while any rejected or withdrawn record is stored (forward fix): the unfiltered indexes could not hold reused numbers; with only pending and approved records it rolls back |

Not in this slice: the single "Kaydet" screen (reserve → upload → record, resumable with the same keys), correcting or
cancelling an approved record (FNS-D20), reservation expiry and PDF retention. The Sales read port (D3) is FIN-S6 below.

## API-85a L1: party credit limit master (kredi limiti) — FNS-D27/D27a/D46/D56/D57(3), F018 §L1

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/credit-limits` (set or change, one step), `POST …/credit-limits/removals` (remove, one step), `POST …/credit-limits/proposals` (propose a set, a change or a removal), `POST …/credit-limits/proposals/{proposalId}/approval`, `POST …/credit-limits/proposals/{proposalId}/rejection` (written reason), `GET …/credit-limits`, `GET …/credit-limits/accounts/{companyAccountId}`, `GET …/credit-limits/accounts/{companyAccountId}/history`, `GET …/credit-limits/currency-candidates`. Company only from the server context (`X-Company-Id`), never from the body |
| Permissions | `finance.credit-limits.read`, `finance.credit-limits.propose`, `finance.credit-limits.approve`: registered, company-wide, **not granted**. Only `approve` is Critical (FNS-D46, Sinan's classification); read and propose are not; granting any of them to a role stays a human step. FNS-D27 / FNS-D56 / FNS-D57(3): the holder of `approve` sets, changes or removes a limit directly in one audited save (a direct record, decided by its own author), with no amount threshold and no second approval. FNS-D27a: the holder of `propose` proposes, and a different approver decides; the proposer's own decision is refused (`finance_approver_is_proposer`, checked by the service and by `CK_PartyCreditLimits_Decision`, binary collation). A direct change supersedes a pending proposal |
| Record | Per company account: kind `Set` (positive exact decimal text amount + currency) or `Remove`; status Proposed / Approved / Rejected / Superseded. At most one live (Proposed or Approved) record per account and status (`UX_PartyCreditLimits_Live`); every approval moves the account revision by one (`UX_PartyCreditLimits_Revision`), the previous approved record becomes Superseded. Commands carry `expectedRevision` (account) or `expectedVersion` (proposal) |
| Idempotency / audit | `finance.PartyCreditLimitCommands` holds key hash, payload hash, actor and answer in the same save as the record and the audit event; the same key replays the first answer with its original correlation id; a stale revision is a recorded `VersionConflict` |
| Sales port | `FinanceSalesPartyRiskReadPortV1` reads the approved record (MOD-01 above), direct or approved from a proposal; the port name and shape are unchanged |
| Migration `20261114200445_AddPartyCreditLimits` | Pure DDL up (records and commands). `Down` refuses with `THROW 51322` while any credit limit record or recorded attempt exists (forward fix): it is the history of who set which limit; an empty store rolls back |
| Migration `20261115121907_RequirePartyCreditLimitSecondPerson` | FIN-S1 (FNS-D45, not applied since FNS-D57(3)); kept in the chain unchanged (forward fix). It narrowed `CK_PartyCreditLimits_Decision` to `IsDirect = 0` and decider ≠ proposer; its `Up` refuses with `THROW 51362` while a stored direct record exists; its `Down` only widens the check again |
| Migration `20261115163811_RestorePartyCreditLimitOneStep` | FNS-D56/FNS-D57(3): pure DDL up; puts `CK_PartyCreditLimits_Decision` back exactly as `AddPartyCreditLimits` created it (the direct record decided by its author, the proposal by another actor). `Down` first refuses with `THROW 51563` while a stored direct record exists (it is neither rewritten nor deleted, forward fix), then puts the second-person check back |
| Shell (provider 1.10) | Route `finance.credit-limits.list` at `/finans/kredi-limitleri` (screen `F-18-CREDIT-LIMITS`) under `finance.credit-limits.read`; controls `finance.credit-limits.propose` (read + propose) and `finance.credit-limits.approve` (read + approve, set and remove in one step) of that route. The screen draws the one-step set/remove form and the decision buttons only from the approve control and the proposal form only from the propose control; the server checks every command on its own |

Not in this slice: an amount threshold or a second approval (FNS-D56/FNS-D57(4): a later, separate decision; the amount/role/currency matrix
of OPEN-009 stays open), the Cari-side ownership check of party/account (F018 N-2), and the processed-invoice set on the Sales risk port
(SAT-D311 / FNS-D53, opened by Sales and filled later by Finance).

## API-85b L2: customer collateral master (müşteri teminatı) — FNS-D57, FNS-D31, FNS-D58, F018 §L2

| Part | What |
|---|---|
| HTTP | `POST /api/v1/finance/collaterals` (record), `POST …/collaterals/{collateralId}/changes` (change, `expectedRevision`), `POST …/collaterals/{collateralId}/release` (release, written reason, `expectedRevision`), `GET …/collaterals/accounts/{companyAccountId}` (held collaterals + weighted collateral + documentary risk), `GET …/collaterals/accounts/{companyAccountId}/history`, `GET …/collaterals/type-candidates`, `GET …/collaterals/currency-candidates`. Company only from the server context (`X-Company-Id`), never from the body |
| Permissions | `finance.collaterals.read`, `finance.collaterals.record`: registered, company-wide, **not Critical, not granted** (FNS-D57). Granting them to a role or persona stays a human step (FNS-D68 persona distribution) |
| One step (FNS-D57) | Recording, changing and releasing each take effect in one save, with no proposer/approver and no amount threshold. Every change writes the old and the new values to the audit (`finance.collateral.recorded.v1` / `changed.v1` / `released.v1`, approval context `FNS-D57`, direct). A release is a reverse record carrying its reason; nothing is deleted |
| Record | `finance.PartyCollaterals`: per collateral a revision chain (record = 1, each change or release the next); status Effective / Superseded; kind Record / Change / Release. Direction is `Received` (customer collateral); exact decimal text amount (`CK_PartyCollaterals_Payload`: positive), currency, Settings type id, validity dates. At most one effective revision per collateral (`UX_PartyCollaterals_Live`, filtered) and one row per revision (`UX_PartyCollaterals_Revision`) |
| Types and rates (FNS-D31) | Settings owns the collateral types and their rates (0–100, exact decimal). Finance reads them through `IFinanceCollateralTypeCatalogReader`; the default `UnavailableFinanceCollateralTypeCatalogReader` answers Unavailable, so until Settings registers its adapter recording refuses (`collateral_type_catalog_unavailable`) and a held collateral's weighted figure is Unavailable. A cheque or promissory-note class is never a collateral type: the server refuses it (`collateral_type_is_instrument`). The rate is read at READ time, never copied into the record |
| Weighted collateral | `FinancePartyCollateralFigures` (one calculator for the account view and the Sales port): amount x rate / 100, exact, per currency, never converted; anything Finance cannot read exactly makes the whole figure Unavailable (never a partial sum, never an assumed rate). The collateral haircut is OPEN-010 (open): none is applied. The read date is the company business day (FNS-D75, Europe/Istanbul; no UTC fallback — without it the read fails closed with `finance_business_day_unavailable`) |
| Documentary risk (FNS-D58) | Customer instruments of the account whose status is neither Collected nor ReturnedToCustomer, per currency; an unknown status is Unavailable; shown separately, **never added to gross risk**. Withheld without `finance.customer-instrument.read` and `finance.customer-instrument.amount.read` |
| Idempotency / audit | `finance.PartyCollateralCommands` holds key hash, payload hash, actor and answer in the same save as the record and the audit event; the same key replays the first answer with its original correlation id; another payload under the same key is an `IdempotencyConflict`; a stale revision is a recorded `VersionConflict` |
| Sales port | `FinanceSalesPartyRiskReadPortV1` now answers the collateral figure from this master (weighted, per currency) instead of `NoSource`; a catalog that cannot answer is `Unavailable`. The port shape is unchanged; the documentary risk is not part of it (an L3 field is a Sales contract decision) |
| Migration `20261115184536_AddPartyCollaterals` | Pure DDL up (records and commands). `Down` refuses with `THROW 51585` while any collateral record or recorded attempt exists (forward fix); an empty store rolls back |
| Shell (provider 1.12) | Route `finance.collaterals.list` at `/finans/teminatlar` (screen `F-18-COLLATERALS`) under `finance.collaterals.read`; control `finance.collaterals.record` (read + record) of that route draws the record/change/release forms. The server checks every command on its own |

Not in this slice: the Settings collateral type catalog adapter (so FIN-S2 is partial until it exists), persona grants, a haircut
(OPEN-010 stays open), the Cari-side ownership check of party/account (F018 N-2), and a documentary-risk field on the Sales port.

## FIN-SC33: collateral currency, business-day read date, official invoice sources — FNS-D74, FNS-D75, FNS-D76

| Part | What |
|---|---|
| Same currency (FNS-D74) | `FinancePartyCollateralFigures.Utilization` takes per currency the smaller of the open receivables and the weighted collateral of that same currency. Collateral in another currency is zero cover, never converted at a rate; the utilization stays Available (a recorded zero), never "hesaplanamadı". The Cari panel shows every currency on its own line and says so |
| Business day (FNS-D75) | `FinanceBusinessDay` dates the collateral validity, the credit panel `AsOf` and the Sales risk port on the company business day (Europe/Istanbul). If the time zone cannot be resolved the read fails closed (`finance_business_day_unavailable`); there is no UTC fallback |
| Two sources (FNS-D76) | `FinanceOfficialInvoiceSourceComparison` compares an approved manual record with the imported document of the same invoice; the approved manual record wins (KLN-D104) and the admission writes the differing fields as a warning to the audit trail; neither record is changed |

Not in this slice: the import answer to the Sales read port with the TL field (FNS-D89), the pending-manual-record note and
the difference warning on invoice detail and at manual approval (FNS-D90, KLN-D104) — FIN-SC36; the cost conversion at the
order rate (FNS-D73) is the Production/Stock cost calculator's, not Finance's.

## F-019 / API-11 v2: customer return acceptance (müşteri iadesi kabulü)

| Part | What |
|---|---|
| Port | `IFinanceInvoiceAcceptancePortV2` (`FinanceInvoiceAcceptanceV2`), kind `CustomerReturn`, Sales producer only; the v1 admission and cancellation ports are unchanged. In-process, no HTTP endpoint |
| Host | `FinanceInvoiceAcceptanceHost` re-measures `sales.returns.finalize` company-wide before the reads and before the save; no grant, role or Critical is added |
| Rows | `CustomerReturnCredits`, `CustomerReturnCreditItems` (append-only) and `CustomerReturnInvoiceStates` (one concurrency row per original invoice) |
| Behaviour | Original invoice link mandatory and admitted (SAT-D288); a separate reversing credit, open items keep their identity (SAT-D291); open items reduced first, the excess stays on the credit as an advance (SAT-D294). A partial return reduces the installments the user selected (FNS-D44, `Allocations`): every part ≤ its item's open amount, total = return amount exactly, never replaced by the prefill; without a selection the nearest due open installment first (FNS-D54). Refusals: `finance_customer_return_allocation_invalid`, `_item_unknown`, `_exceeds_open_amount`, `_total_mismatch`, `_not_applicable` (whole return) |
| Prefill read (FIN-S10) | `IFinanceCustomerReturnInstallmentReadPortV2`: outstanding installments nearest due first with the prefill part, from the same `FinanceCustomerReturnInstallmentCalculator`; same fence, writes nothing, no new permission, no migration |
| Migration `20261114231451_AddCustomerReturnCredits` | Pure DDL up. `Down` refuses with `THROW 51320` while any credit or return state is stored (forward fix) |

Not in this slice: the Sales-side adapter (SAT-S2), the party ledger / risk read of the credit and advance, and consuming
the advance in allocation.

## FIN-S5 / BS-4: official sales invoice file import, CSV v2 — FNS-D28, FNS-D19 (D5), FNS-D17

The controlled file import (FIN-F03) is the primary path for official sales invoices. CSV v1
(`finance-official-invoice-installment-csv.v1`) is unchanged (FNS-D28 (2)). CSV v2
(`finance-official-invoice-installment-csv.v2`) is the v1 header followed by
`officialNo,ettn,taxBaseFunctionalAmount,vatFunctionalAmount,withholdingFunctionalAmount`; the exact header selects the
template, and the same preview / upload / maker≠checker approval / apply endpoints serve both (no DTO change).

| Part | What |
|---|---|
| Parser | `FinanceOfficialInvoiceImportParserV1` detects v1 or v2. v2 columns repeat on every installment row of a `sourceDocumentId` and must be identical there (`official_document_inconsistent`). Official number required, untrimmed text refused, ≤ 64 (`official_no_required`, `official_no_invalid`); ETTN a "D" GUID, stored lowercase (`ettn_required`, `ettn_invalid`); the three TL amounts exact non-negative decimals (`functional_amount_required`, `functional_amount_invalid`). Two documents of one file may not share a number or ETTN (`official_no_duplicate_in_file`, `ettn_duplicate_in_file`) |
| Admission (D5) | `FinanceOpenItemSourceAdmissionService` re-parses the approved v2 file from its immutable bytes and claims each document's number and ETTN (`FinanceOfficialInvoiceIdentityClaimPolicy`). A claim held by another acceptance whose items are not all cancelled refuses the whole batch (`finance_official_no_already_open`, `finance_ettn_already_open` on `rows[i].officialNo` / `rows[i].ettn`), even when the item is fully collected (D5's safe reading). Installments of one document share one claim. A file whose stored bytes no longer yield the approved documents answers 503-class `finance_official_documents_unavailable`. v1 files claim nothing |
| Persistence | `finance.OfficialInvoiceIdentityClaims`: append-only (write guard), company query filter, unique (company, kind, value, generation) so two concurrent acceptances of the same identity collide; the holder batch is a FK to the uploaded file |
| Migration `20261115122126_AddOfficialInvoiceIdentityClaims` | Pure DDL up (one table). `Down` refuses with `THROW 51372` while any claim is stored (forward fix) |

Not decided, so not built (NEEDS-SINAN): the tax base + VAT − withholding = payable consistency check (FNS-D17
Sınırlar); whether a zero or missing tax amount is allowed; whether an approved D1 manual record blocks a file import
of the same number/ETTN; an upload-time duplicate warning. The Sales finalization side of D5 waits for #1103
(FNS-D28 (3)).

## FIN-S6 / F-005 D3: official sales invoice read port (Satış eşleşmesi) — FNS-D17, FNS-D21, FNS-D39, SAT-D89

FNS-D35…FNS-D39 (PDF owner, same PDF, currency candidates, reserve → upload → record, reject / withdraw) are delivered by
the F-005 D1 section above. This slice adds the read Sales' API-35 match uses. No endpoint, no table, no migration.

| Part | What |
|---|---|
| Finance port | `IFinanceOfficialSalesInvoiceReadPortV1.LookupAsync(companyId, officialNo, ettn)` (Contracts), answered by `FinanceOfficialSalesInvoiceReadPortV1` over `finance.OfficialSalesInvoices`, untracked. The key is the official number and the ETTN together, exact (ordinal, also after a case-insensitive collation); the ETTN is compared in its stored lowercase "D" form. Finance records hold no Sales invoice id, so the key is not a `SalesInvoiceId` |
| Outcomes | `Approved` with the stored facts (invoice id, company, number, ETTN, customer, currency, the five exact decimal texts, the PDF document / version / SHA-256, version, approval time); `PendingApproval` without facts; `NotFound` for none, a rejected or withdrawn record (FNS-D39: only live records, the unique-index filter), or a number / ETTN Finance could never have stored (blank, padded, longer than 64, not a "D" GUID); `Unavailable` for another company named under the resolved one, no resolved company, two live rows on one key, a stored approved row Finance cannot read back exactly (an amount that is not its normalised exact text with the record's sign rule, a missing approval time, an empty identity), or a store fault |
| Sales adapter | `FinanceSalesOfficialInvoiceReadPortV1` answers the Sales-declared `ISalesOfficialInvoiceReadPortV1` (API-35) from the Finance port. Only an approved record is the official fact (F-005 D1): `Approved` → `Found`; `PendingApproval` / `NotFound` → `NotFound` (the match answers `official_document_not_found`); anything else, a fault, a foreign-company answer or an amount `System.Decimal` cannot hold exactly → `Unavailable` (the match fails closed with 503), never a rounded amount. The tax base is not passed (FNS-D21) |
| Registration | Both ports are scoped in `AddFinanceServices` beside the MOD-01 risk port. Neither carries authority (the Sales match measures its own) and neither writes (no attempt, audit or version effect) |

Not decided, so not built (NEEDS-SINAN): whether a document claimed by an approved CSV v2 file import (FIN-S5,
`finance.OfficialInvoiceIdentityClaims`) also answers the Sales read port, and which source wins when a D1 record and a
file import name the same number / ETTN. The port answers approved D1 records only.

## FIN-S9 / API-14: opening balance entry (açılış bakiyesi) — FNS-D23

| Part | What |
|---|---|
| HTTP | `GET /api/v1/finance/opening-balances/period` (period state), `GET …/opening-balances` (list, only while the period is open; closed answers 404), `GET …/opening-balances/currency-candidates`, `POST …/opening-balances` (propose), `POST …/opening-balances/{openingBalanceId}/approve` and `…/reject` (`expectedVersion`; reject with a written reason), `POST …/opening-balances/{openingBalanceId}/reversal` (propose the reversal of an approved opening with a reason; the opening's `expectedVersion`), `…/reversal/approve` and `…/reversal/reject` (the reversal's `expectedVersion`). Company only from the server context (`X-Company-Id`), never from the body |
| Permissions | `finance.opening-balances.read`, `finance.opening-balances.propose`, `finance.opening-balances.approve`: registered, company-wide, **not Critical, not granted**. Approve does not imply propose or read. Granting them to a role or persona stays a human step |
| Opening period (FNS-D23) | Owned by Settings. Finance reads it through `IFinanceOpeningPeriodReader`; the default `UnavailableFinanceOpeningPeriodReader` answers Unavailable, so until the Settings adapter (KIM-S19) is registered every proposal and decision refuses (`opening_period_unavailable`) and the list answers 503. A closed period refuses commands (`opening_period_closed`) and the screen shows only the notice. The period version is stored on the proposal (and on a reversal proposal) and written to every decision's audit. FNS-D86: a decision refuses with `opening_period_version_changed` when the current period version differs from the proposal's |
| As-of date (FNS-D86) | A Europe/Istanbul business date (`FinanceBusinessDay`); a date after today's Istanbul business day refuses (`opening_as_of_date_in_future`, ASSUMPTION-FIN-S9-ASOF; today is accepted) |
| Two people (FNS-D23) | A specialist proposes, a manager approves or rejects; never the proposer (`finance_approver_is_proposer`), checked in the service and in `CK_OpeningBalances_Decision` (BIN2 comparison). A reversal follows the same rule (`CK_OpeningBalanceReversals_Decision`) under the same propose / approve permissions (NEEDS-SINAN: a separate reversal authority) |
| Record | `finance.OpeningBalances`: target kind CashAccount / BankAccount / PartyAccount (a NEW PartyAccount proposal is refused with 422 `opening_balance_party_target_closed` after the authority gate and replay lookup, SINAN-CEVAP 7560779188: a party opening is made only with open items, YOL-D52 / P2-e; a party proposal stored before the decision still replays and can be approved, rejected or reversed), target id, party and direction only for a party opening, currency (the cash/bank account's own currency; a Settings money candidate for a party), exact positive decimal text amount, as-of date, status Proposed / Approved / Rejected / Reversed. At most one live (proposed or approved) opening per (target, currency) (`UX_OpeningBalances_Live`, filtered); a reversed opening frees the slot for the corrected proposal |
| Movement (FNS-D84) | The approval writes exactly one opening movement (`finance.OpeningBalanceMovements`, kind 1) in the same save; a rejection writes none. The opening's target, party, currency, direction, exact amount and as-of date are copied. (company, opening, kind) is unique (`UX_OpeningBalanceMovements_Kind`), so an approval or a replay never writes it twice. Append-only. It is not a treasury or open-item posting (NEEDS-SINAN) |
| Correction (FNS-D85) | `finance.OpeningBalanceReversals`: one live (proposed or approved) reversal per opening (`UX_OpeningBalanceReversals_Live`). Its approval writes the reversal movement (kind 2) and marks the opening Reversed (the original decision is kept); a rejection names its reason, writes no movement and frees the slot. The correction is a new opening proposal. Codes: `opening_balance_not_approved`, `opening_balance_reversal_exists`, `opening_balance_reversal_not_proposed` |
| Idempotency / audit | `finance.OpeningBalanceCommands` holds key hash, payload hash, actor and answer in the same save as the record and the audit event (`finance.opening-balance.proposed.v1` / `approved.v1` / `rejected.v1` / `reversal-proposed.v1` / `reversal-approved.v1` / `reversal-rejected.v1`, approval context `FNS-D23` / `FNS-D85`); the same key replays the first answer with its original correlation id; another payload is an `IdempotencyConflict`; a stale version is a recorded `VersionConflict` |
| Migration `20261116080924_AddOpeningBalances` | Pure DDL up (records and commands). `Down` refuses with `THROW 51809` while any opening balance or recorded attempt exists (forward fix); an empty store rolls back |
| Migration `20261116104128_AddOpeningBalanceReversalsAndMovements` | Pure DDL up (reversals, movements, the widened `CK_OpeningBalances_Decision` for Reversed). `Down` refuses with `THROW 51841` while any reversal, movement or reversed opening exists (forward fix) |
| Shell (provider 1.13) | Route `finance.opening-balances.list` at `/finans/acilis-bakiyeleri` (screen `F-23-OPENING-BALANCES`) under `finance.opening-balances.read`; controls `finance.opening-balances.propose` (read + propose) and `finance.opening-balances.approve` (read + approve). The server checks every command on its own |

Not in this slice (NEEDS-SINAN, not enabled by assumption): the treasury (cash/bank balance) and open-item effect of an
approved opening (the movement is recorded, nothing is posted), a separate reversal authority, a negative bank opening
(overdraft; refused), and whether a future as-of date must be refused (ASSUMPTION-FIN-S9-ASOF refuses it today). The
Settings opening period adapter is KIM-S19.

## FIN-SC47: credit accounts and the bank repayment plan (krediler) — FNS-D87, FNS-D88, FNS-D93, FNS-D94

| Part | What |
|---|---|
| HTTP | `GET /api/v1/finance/credit-accounts` (list), `GET …/credit-accounts/currency-candidates`, `GET …/credit-accounts/{creditAccountId}`, `POST …/credit-accounts/plan-validation` (side-effect free), `POST …/credit-accounts` (propose), `POST …/credit-accounts/{creditAccountId}/approve`, `POST …/credit-accounts/{creditAccountId}/reject` (written reason) |
| Permissions | `finance.credits.read`, `finance.credits.propose`, `finance.credits.approve`: registered, company-wide, not granted. FNS-D109 makes approve Critical; propose is not Critical. Approve does not imply propose. Granting them to a role or persona stays a human step |
| Groups (FNS-D87) | Cash, NonCash, InstrumentAndFactoring and Leasing carry mutually exclusive, source-backed typed profiles. Noncash retains its beneficiary/indefinite-or-expiry data without fictional installments; factoring carries explicit recourse and receivable references. No profile writes a cash movement, removes instrument risk or measures a TFRS 16 asset |
| Plan (FNS-D93, FNS-D94, FNS-D99 and subsequent user replies, FNS-D116) | Original decimal texts remain unchanged. The installment sum includes only source-declared included charges; separate collections stay separate. Each line uses one smallest unit from its actual Settings money profile; principal total remains exact. No currency conversion, source rounding, interest or tax calculation. Missing profile refuses; approval re-checks the frozen profile version |
| Two people (FNS-D88) | The holder of `propose` proposes, a different holder of `approve` approves or rejects; never the proposer (`finance_approver_is_proposer`), checked in the service, the save guard and `CK_CreditAccounts_Decision` (BIN2 collation). One live (proposed or approved) account per lender and contract reference (`UX_CreditAccounts_Live`) |
| Idempotency / audit | `finance.CreditAccountCommands` holds key hash, payload hash, actor and answer in the same save as the record and the audit event (`finance.credit-account.proposed.v1` / `approved.v1` / `rejected.v1`). An approval moves no money and writes no voucher |
| Migration `20261116111738_AddCreditAccounts` | Pure DDL up (accounts, installments, commands). `Down` refuses with `THROW 51861` while any credit account or recorded attempt exists (forward fix); an empty store rolls back |
| Migration `20261116233417_AddCreditSourceProfiles` | EF-generated nullable source/lender/profile columns, source-charge JSON, identity index and completeness checks. First Down operation refuses with `THROW 51961` while any source proof or source charge exists; historical rows without these fields can roll back. No data backfill or guessed identity |

New proposals select actual Counterparty `PartyId` + `CompanyPartyAccountId`; its authorized owner read checks
company, activity and versions. The host registers `AddFinanceCreditLenderOwnerRead`. Display name never supplies
identity. The new identity-backed live-contract index coexists with the historical text-backed index for legacy rows.
`finance.credit-plan` must resolve an actual Settings currency profile. A missing foreign-currency profile remains
unavailable, not a default 0.01 success. New optional source fields are omitted from old hashes when null.

W8 checkpoint still PARTIAL: actual usage/repayment/accrual and voucher proposals, per-lender/type warning,
closed-period correction and the user-completable screens remain to be integrated. Mapping absence remains visible;
neither a source profile nor a mock provider establishes usable delivery. Finance STOP and production are unchanged.

## FNS-SC32: explicit party balance transfer (KLN-D38/D71/D72/D76/D77)

`POST /api/v1/finance/party-balance-transfers` records one authorized immutable voucher for the complete existing
currency balances. Its preview pins the actual Counterparty succession/duplicate-merge versions, exact Finance
source versions and allocation positions. The command also requires a pinned clean Documents version/hash,
an explicitly selected open-period date, reason, idempotency key and audit. There is no automatic grant or second
approval; `finance.party-balance-transfers.record` is only registered by the central permission owner.

Historical invoices, receipts and payments keep their original party/account. A transferred available amount is
represented by a bounded allocation position, not a second money event. Receipt and payment allocations consume
that selected position; release restores the allocation's captured beneficiary. Subsequent original-document
differences stay on the original account and require another authorized explicit transfer. No successor-wide alias,
FX conversion or rounding is introduced. The voucher contributes its two existing-currency party-ledger sides once.

The host composes `AddFinancePartyBalanceTransfersV1()` and `MapFinancePartyBalanceTransfersV1()`. The transfer
screen and the recorded payment's allocation panel consume actual owner/Finance APIs, retaining the same request
and key after an unknown response. Central shell/capability registration, runtime acceptance and activation are
separate. Source tests include real-SQL fact definitions but those facts have not been run in this checkpoint.

EF-generated migration `20261117093515_AddFinancePartyBalanceTransfers` adds three company-scoped stores and
nullable beneficiary pairs to receipt/payment allocations; existing rows and money facts are not rewritten.
Down first refuses with `THROW 51984` while any voucher, position, command receipt or allocation beneficiary
would be lost. Empty new stores with legacy null beneficiary columns can roll back. Database apply is NOT_RUN.

## FIN-S17: immutable period carry (FNS-D42)

Finance snapshots actual existing bank, cash and party balances by source currency at the closing boundary,
retaining source period/version, target period, actor, exact line text and a source hash. Its borrowed Serializable
session owns only Finance records and writes audit through the Audit owner. A carry is a representation of existing
balances, never a second MoneyEvent, opening movement, invoice or allocation. Approved reopening adds an immutable
counter-record. No currency conversion or new rounding is performed. Missing, malformed or incomplete balance
sources refuse the whole close; the existing party-ledger size guard is not silently truncated.

EF-generated `20261117154319_AddPeriodCarryVouchers` adds company-scoped vouchers and counter-records with
restricted references and exact source proof. Up is DDL only. Down first refuses with **THROW 51921** while either
store has rows; an empty store may roll back. The credit-bank source's transaction-date/accounting-date boundary
decision is pending, so dated carry with that source is unavailable. The date-range party ledger now reads an actual
unreversed carry as an opening balance, advances it only by actual intervening facts, and discloses it under the same
fresh amount authority as all other balances. It is not a movement or part of the range debit/credit totals, and the
all-time summary never adds carry again. The owner boundary read uses the established complete-summary 20000-fact
cap; the public 1000-row range cap remains. Excess is refused, not truncated. Initial opening and opening-reversal
approval lock/read the Finance carry range in their existing Serializable transaction and refuse dates captured by
an active carry. A first setup without a carry is not required to invent an Accounting period.
Temporal fences for other historical source writers and the later-closed-period reopening chain remain follow-up
work in this FIN-S17 slice; this checkpoint alone is not complete delivery. Runtime SQL/CI and activation are NOT_RUN.

## FIN-S14: FNS-D59/D62 exchange quote evidence

The actual source/target amounts determine the server quote; TCMB forex selling is separate comparison evidence,
never a realized exchange gain/loss. The host adapter is `AddFinanceCashExchangeSources()`. It rechecks current
company/actor/transfer permission around actual Settings profile and rate reads. The independent
`finance.cash-transfer.v1` profile is an empty authorized authoring target, not a seed or activation; absence refuses.

EF-generated `20261117175952_AddCashTransferExchangeSnapshots` adds nullable immutable quote/profile/TCMB-source
JSON only. Legacy records and idempotency request hashes are not rewritten. Down first refuses with **THROW 51933**
while any snapshot exists; legacy null evidence does not prevent rollback. SQL test sources cover the guard,
source/target internal ledger effects, replay/company scope and rollback after an actual SQL insert. Runtime,
database apply and external TCMB acceptance remain NOT_RUN. Financial TL valuation and FNS-D63 posting policy
are separate pending human decisions; the quote difference does not select either one.

### Actual-record receipt and voucher numbers — KIM-D53 / Q7

Actual manual receipt recording and customer instrument collection share the explicitly configured annual receipt
series; manual bank payment, expense payment and cash transfer recording share the voucher series. Draft, approval,
portfolio entry and the bank's external reference are separate. The Settings reservation, Audit, original command
receipt and one economic record commit/roll back in the same SERIALIZABLE transaction. Replay returns the frozen
number/format version even after a format change; missing configuration refuses the record without creating a seed.

EF-generated `20261117200743_AddFinanceRecordedDocumentNumbers` adds eight nullable legacy-safe proof columns, four
filtered company/number unique indexes and four pair/record-state CHECKs. It performs no backfill. The first Down
operation refuses with **THROW 51911** while any of the four source tables carries number/version proof; unnumbered
legacy rows remain eligible for rollback. Credit money-event numbering is not inferred from this bounded decision.
SQL/Unit/HTTP/UI acceptance sources are written; runtime remains **NOT_RUN**.

### FIN-S14: document-backed source book value — FNS-D63 / Q10 / 6960684942 (GOV-D16)

The TCMB leg references remain comparison evidence. An authorized Accounting preparer may separately attest the
actual source-leg TL carrying value with a readable, pinned Documents version/hash; a different Accounting
approver decides it. These commands use the existing normal-journal prepare/approve permissions, not treasury
read grants. The original transfer and two money legs never change. A separate approved-proof event supplies
the Accounting owner; it is not an automatic journal or a valuation method. A foreign target's TL value is not
inferred from its TCMB reference.

EF-generated `20261117212319_AddCashExchangeBookValues` adds immutable proposal, separate decision and original
command-receipt stores. Their triggers refuse UPDATE/DELETE with **51912**, **51913** and **51914**. The first Down
operation refuses with **51915** while any store contains evidence. A company/transfer filtered unique approved
index and an exact maker foreign key protect one economic approval and a distinct checker. The own Serializable
transaction includes Finance evidence, original receipt, approved outbox and the Audit owner's enlisted append;
late authority loss or Audit failure rolls all of it back. No table in another module is written directly.
Migration SQL, new entity construction and the owner Audit binding remain in the K3 review scope. Model/SQL/HTTP
and UI test sources are written; runtime, DB apply, browser and CI remain **NOT_RUN**.

## WP12 / DALGA_PLANI_v2 1.13: bank statement import and matching (FNS-D13, FNS-D52, FNS-D113, FNS-D114, FNS-D119, FNS-D120, FNS-D121, FNS-D122) — Finance K3

> **Two independent exact-head reviews (K3):** DB migrations/constraints, permission registration, cross-module contracts
> (vault owner kind, Settings mapping port, cari IBAN port) and money-adjacent matching. Code complete, **activation is a
> human gate**: the three permissions are registered and granted to nobody.

**Flow.** `POST /api/v1/finance/bank-statement-imports` reserves an import (client-chosen `importId`, an **approved**
Finance bank account; `Csv` with the Settings bank key, `Mt940`/`Xlsx` without one). The client uploads the file to the
vault on owner kind `finance.bank-statement-import` (the only owner that accepts the FNS-D52 kinds; B-26 allowlist, content
check and malware scan stay the vault's). `POST …/{importId}/parse` reads that exact vault version once. `GET …` lists the
latest 100 imports (optional `bankAccountId`); `GET …/{importId}` returns the lines with fresh suggestions and active
matches. `POST …/{importId}/matches` confirms a match; `POST /api/v1/finance/bank-statement-matches/{matchId}/reverse`
reverses one.

**Parse rules.** CSV uses the bank's active `ISettingsBankCsvMappingProviderV1` mapping exactly; no fallback, no guessed
column. MT940: `:25:` account (refused when it is a valid IBAN other than the account's approved IBAN), `:60F/M:` currency,
`:61:` line (entry date = transaction date, else value date; `RC`/`RD` keep the direction they produce), `:86:` description.
XLSX: only the known headers of `FinanceBankStatementXlsxHeadersV1` (Turkish case-insensitive); the header row is the
first row with a known date header; amounts as numeric cells either from one signed `Tutar` column (FNS-D120: minus is
an outflow, plus an inflow, zero refused) or from the explicit inflow/outflow pair — a file carrying both forms is refused
(`xlsx_amount_columns_conflict`); formulas, macros, external links and the 1904 date system are refused. Any issue
refuses the whole file; nothing is stored. Text cells starting with `= + - @` are stored with a `'` prefix.

**Duplicate protection.** Each line's SHA-256 fingerprint (dates, direction, exact amount without trailing fraction
zeros, balance, currency, reference, description) plus its occurrence ordinal in the file is unique per bank account; an
overlapping later file stores only its new lines; the same file (SHA-256) twice for the account is refused.

**Suggestions (FNS-D113, a read).** No tolerance: a candidate is an unmatched recorded movement of the same bank account
with the same direction, exactly the same amount and the line's transaction date (receipts at bank net for POS, party
payments, recorded expense payments, transfer legs). The line's single IBAN (FNS-D122: any registered country, ISO 13616
through `IbanRegistryV1`; TR keeps TR + 24 digits) is compared where a source exists
(FNS-D114): the **cari IBAN list** through `IFinancePartyIbanReadPortV1` for a party record, the other own account's
approved IBAN for a transfer. A Mismatch removes the candidate; a Verified one wins over NotAvailable ones; exactly one
remaining candidate (not pointed at by another line) is Suggested with its `CounterpartyCheck`; everything else is Manual.
An IBAN is never learned from a statement or written to a cari card.

**Cari IBAN list (FNS-D114, FNS-D121).** The Counterparty owner keeps the list (`counterparty.PartyIbans`, see the
Counterparty README); the host registers `CounterpartyFinancePartyIbanReadPortV1`, which asks only the active entries of the
same company. A source failure answers Unavailable (party IBAN check `NotAvailable`, never a guess).

**Confirmation (FNS-D113).** A match is final only when a person confirms it: the record must be a recorded movement of the
line's bank account with the same direction and exactly the same amount (the date is the person's decision); a proven
counterparty Mismatch is refused; neither the line nor the record may hold another active match (filtered unique indexes).
A confirmed match is immutable; it is undone only by a reversal record (`BankStatementMatchReversals`, mandatory reason)
which links to the match once (version 1 → 2); nothing is deleted. FNS-D119: the person who confirmed may also reverse
(the single `.match` permission covers both; the reason is mandatory and audited). No movement, allocation or journal is created.

| Part | What |
|---|---|
| Permissions | `finance.bank-statements.import`, `.read`, `.match` (company-wide, not Critical, no grant) |
| Migrations | `20261122201621_AddBankStatementImports` (Down **THROW 52250**); `20261122220335_AddBankStatementMatches` (Down **THROW 52251**); both refuse while rows exist (forward fix) |
| Command skeleton | Fence before/after each await, Idempotency-Key replay (same actor + payload) before validation, expected version (Parse, Reverse), one Serializable save of rows + command record + audit (`finance.bank-statement-import.reserved/parsed.v1`, `finance.bank-statement-match.confirmed/reversed.v1`) |
| Write guard | An import changes once (Reserved → Parsed); a match changes once (its reversal link); lines, reversals and command records are append-only |

**Screen.** `/finans/banka-ekstresi` (`F-13-BANK-STATEMENT`, Finance shell 1.18): route `finance.bank-statements.read`,
controls `finance.bank-statements.import` and `.match` inside it; declarations grant nothing. Pins (OpenAPI, guard fingerprints, relational fingerprint, recovery, release manifest)
are produced at the tren-2 head. Real SQL facts are written and **NOT_RUN** locally.

## FNS-D124–D127 kredi alan listesi bağlantısı

Host, v1.2 onaylı dört grubun alan kapısını kullanır. Bir izin/grant, muhasebe eşlemesi veya canlı aktivasyon eklenmez.
FNS-D127 leasing planında kaynaktaki KDV ayrı nullable `VatText` alanıdır; eski BSMV/KKDF dönüştürülmez. Leasing'de bu iki
vergi yerine belgede verilen KDV girilir; hesaplayıcı yalnız tam tutarları toplar. Hareketin `vat` bileşeni mevcut muhasebe
kaynağına geçer; `credit.component.vat` için onaylı eşleme yoksa mevcut fiş kaynağı hazır olmaz. Hesap/oran seçilmez.
`20261126181654_AddLeasingInstallmentVat` EF üretimidir; Down KDV kaynağı varken `THROW 52360` ile durur (forward fix).
SQL/pin/tam CI/K3 ve grup alanlarının bütünleşik işletme kabulü tren kapanışında bekler.

FNS-D129: gayrinakdi tazmin/bağlı gerçek geri ödeme mevcut CreditMovements sahibi ve exact tutar çekirdeğini kullanır; facility onayı para hareketi oluşturmaz. EF migration 20261128150123_AddNonCashCreditActuals yalnız tür/banka check'lerini ve şirket genelindeki yeni kaynak tekilliğini genişletir. Down, herhangi bir yeni tazmin/geri ödeme kaynağı varken ilk işlemde THROW 52362 ile durur (forward fix); geçmiş kaydı dönüştürmez. GerçekSQL/Work-tarayıcı/CI/ikiK3 kabulü ayrıca zorunludur.


## FNS-D130 doğrulanmış ortak banka hareketi kimliği

Altı mevcut sahip yol (tahsilat, manuel ödeme, banka masrafı, çek/senet tahsilatı, virmanın banka bacakları ve kredi)
aynı `IFinanceBankTransactionEvidenceV1` sözleşmesini kullanır. Serbest referans, ekstre fingerprint'i veya tarih/tutar
eşleşmesi doğrulanmış banka kimliği değildir. Üretimde kanıt sağlayıcı adapter'ı henüz yapılandırılmamıştır; bilinmeyen
kanıt yeni banka etkisini kesinleştirmez. Taslak/hazırlık ve özgün komut replay'i korunur. Kasa işlemleri bağımsızdır;
POS'ta mevcut net banka tutarı ile müşterinin brüt alacağı ayrı kalır.

`BankTransactionClaims`, yeni mali defter veya ikinci para hareketi değildir: şirket + gerçek banka hesabı + doğrulanmış
kimlik hash'i kalıcı olarak tekildir. Claim native etki, komut ve audit/outbox ile aynı SERIALIZABLE işlemde yazılır.
İptal/ters kayıt claim'i serbest bırakmaz; tarihî kayıtlar dönüştürülmez.
`20261128175517_AddVerifiedBankTransactionClaims` EF üretimidir; Down, herhangi bir claim varken ilk adımda
`THROW 52363` ile durur (forward fix). Sentetik sağlayıcı yalnız test fixture'larında kullanılır.
Kaynak/model/rollback/HTTP bilinmeyen kanıt ve eşzamanlılık testleri vardır; gerçek SQL, tarayıcı, tam CI ve iki bağımsız
exact-head K3 kabulü ayrıca gereklidir.

## Ekstre para birimi ve kayıtlı uluslararası IBAN bütünlüğü

Ekstrede açık para birimi varsa mevcut Settings para birimi sahibinin kodu, onaylı banka hesabıyla tekrar doğrulanır;
uyuşmayan veya doğrulanamayan satır öneri/kesin eşleme üretmez. Kur dönüşümü yapılmaz. Para birimi belirtilmeyen
CSV/XLSX satırlarının mevcut onaylı hesap bağlamı korunur.

`20261129132840_AddBankStatementRegisteredCounterpartyIbans`, mevcut IBAN sicilinin ülke/uzunluk kurallarını ekstre
satırına taşır; sütun üst sınırı aynı sicilin 34 karakteridir. Eski migration ve kayıtlar değiştirilmez. Down'ın ilk
işlemi, eski 26 karakter kuralına sığmayan kayıt varken `THROW 52421` ile durur (forward fix). SQL, tam CI ve bağımsız
K3 kabulü ayrıca zorunludur.

## İki banka hesaplı virman mutabakatı

Mevcut Transfer sözleşmesindeki her hesap bacağı aynı kaynak virman kimliğiyle ayrı eşlenir. Diğer hareketlerde şirket/işlem tekilliği korunur; aynı hesap bacağı tekrar eşlenemez. Yeni para hareketi oluşturulmaz.
20261129143902_ScopeBankStatementTransferMatchesToAccountLegs EF üretimidir. Down, iki bacağın aktif eşlemelerini eski tek kayıt kısıtına sığdıramıyorsa ilk işlemde THROW 52491 ile durur; geçmiş eşlemeler değiştirilmez. Gerçek SQL ve bağımsız K3 kabulü bekler.

## İşlenmiş ekstrede zorunlu belge kanıtı

`20261129170457_RequireParsedBankStatementEvidence`, SQL CHECK'in NULL/UNKNOWN boşluğunu beş mevcut zorunlu alan için kapatır. Up önce eksik geçmiş kanıtı `THROW 52493` ile reddeder; geçmişi doldurmaz veya değiştirmez. Down, işlenmiş ekstre varken belge güvencesini zayıflatmamak için `THROW 52494` ile durur. Boş veya yalnız rezerve kayıtlar geri alınabilir. Mevcut SQL fact'ı beş NULL reddini, eski eksik kanıtın ön kontrolünü ve rollback ile geçmişin korunmasını kapsar; gerçek SQL kabulü ayrıca gerekir.

## YOL-D45 geçmiş tarihli yaşlandırma

`20261129213530_RetainInvoiceEconomicDates`, sahip faturanın doğrulanmış ekonomik tarihini nullable `OpenItems.EconomicDate` alanında korur; geçmiş bilinmeyen tarihleri doldurmaz. Vade yaşlandırma, kayıt zamanı denetim amacıyla korunur. Down ilk adımda doğrulanmış tarih varsa `THROW 52450` ile durur (forward fix). Tarihli fatura ve iade payları mevcut Finance okuma portundan WP14'e bağlanır. Ekonomik tarihi kanıtlanamayan mahsup/ters işlem geçmişi tahmin edilmez ve sonuç açıkça `Unavailable` kalır. Gerçek SQL, tam CI ve bağımsız K3 kabulü bekler.

`20261129220448_RetainAllocationEconomicDates`, tahsilat/ödeme mahsuplarının oluşturma ve bırakma ekonomik tarihlerini ayrı nullable alanlarda korur. Eski tarihsiz kayıtlar değiştirilmez; istemciler tarih tahmin etmez. Down doğrulanmış tarihli kayıt varsa ilk adımda `THROW 52453` ile durur. Tarihsiz veya doğrulanamayan ters işlem geçmişi geçmiş tarihli raporda açıkça `Unavailable` kalır. Migration ve tarih sözleşmesi dar Finance koşusunda 68 testle geçti; gerçek SQL ve tam kabul bekler.

### YOL-D76 müşteri kredi limiti açılış partisi

`20261206192433_AddCreditLimitOpeningBatches`, `CreditLimitOpeningBatches`, `CreditLimitOpeningBatchLines` ve
`CreditLimitOpeningBatchCommands` tablolarını ekler. Down, saklanmış parti varken ilk adımda `THROW 52549` ile durur
(forward fix: parti, açılış limitlerinin hazırlayan/onaylayan/dosya izidir); boş depo serbestçe geri alınır. Dosya türü
`customer-credit-limits` (7 kolon, Sinan 6 Aralık 2026); hazırlayan `finance.credit-limits.propose`, onaylayan
`finance.credit-limits.approve` (hazırlayan onaylayamaz, YOL-D51). Onay her satır için tek adım onaylı limit kaydı yazar
(FNS-D27, FNS-D56); 0 satırı "limit tanımsız" sayılır, partide görünür, kayıt yazmaz.

### P2-e açık kalem açılış partisi (alacak ve borç)

`20261206221031_AddOpenItemOpeningBatches`, `OpenItemOpeningBatches`, `OpenItemOpeningBatchLines` ve
`OpenItemOpeningBatchCommands` tablolarını ekler ve `CK_OpenItems_Direction` kısıtını altı açılış kalem türünün sabit
yönüyle genişletir. Down, saklanmış parti veya `opening.` türlü açık kalem varken ilk adımda `THROW 52548` ile durur
(forward fix); boş depo serbestçe geri alınır. Dosya türleri `receivables` ve `payables` (P2-e2a ile 12 kolon, `kalemTuru` =
`Fatura|Avans|FazlaOdeme`, YOL-D81); hazırlayan `finance.opening-balances.propose`, onaylayan
`finance.opening-balances.approve` (hazırlayan onaylayamaz, YOL-D51), Settings açılış dönemi açık olmalıdır (FNS-D23).
Onay tek bir açık kalem kabul makbuzu yazar; her satır kendi para biriminde (Sinan 6 Aralık 2026, kur yok) bir açık kalem
olur: başlangıç ve açık tutar açılıştaki açık tutardır, belge tutarı parti satırında ve denetim olayında kalır; ekonomik
tarih belge tarihidir, vade korunur. Fatura belgenin yönünü taşır; avans ve fazla ödeme ters yöndedir (alınan avans 340 →
borç, verilen avans 159 → alacak). Bir cari hesabın bir para birimindeki açılışı bir kez yazılır: ya tek tutarlı cari
açılışı ya açık kalemler (FNS-D23, YOL-D52). Aynı cari ve para biriminde önerilmiş/onaylı tek tutarlı cari açılışı varken
satır reddedilir (`party_opening_balance_exists`); ters yönde, canlı (serbest bırakılmamış) parti satırı veya kayıtlı açılış
açık kalemi varken tek tutarlı cari açılışının onayı 422 `opening_open_items_exist` ile reddedilir (yeni öneri zaten
`opening_balance_party_target_closed` ile kapalıdır, SINAN-CEVAP 7560779188; kural karar öncesi önerilerin onayında sürer). İki yol
arasında kilit gerekmez: parti satırı gönderimden serbest bırakılana kadar, cari açılışı da onaydan önce (öneri olarak)
kalıcıdır; son yazan taraf (onay SERIALIZABLE işlemde, satır kaydı kendi işleminde) öbürünün önceki kaydını görür.
Satış riski açılış alacak faturalarını açık risk sayar; açılıştaki müşteri avansı/fazla ödemesi eşleşmemiş ödeme gibi
riskin bakiye bileşeninden düşülür. P2-e2b'den itibaren (SAT-D492) bakiye bileşeni bütün açık alacaklar − alınan avans/fazla
ödeme/eşleşmemiş tahsilat − açık tedarikçi faturalarıdır; hepsi günün TCMB döviz satış kuruyla TL'ye çevrilip netlenir, eksiyse 0
alınır (para birimi başına sıfırda durma ve "fazlası yok sayılır" hükmü SAT-D492 ile değişti). Verilen avans/fazla ödeme
müşteri riskini etkilemez (SAT-D494). Kredi paneli para birimi başına eski görünümü sürdürür. Açılış avansı eşleşmemiş
ödeme havuzuna girdiği için aynı cariye yapılan giden ödemenin netleştirmesi bu havuzu da azaltır; sapma riski artıran
(temkinli) yöndedir. Açılış kaleminin başlangıç tutarı açılıştaki açık tutar olduğundan, açılış tarihinden önceki bir güne
as-of okuma kalemi açılıştaki açık tutarla gösterir. Avans mahsubu bu dilimde yoktur (FNS-D155: canlının ilk haftası, ayrı dilim; müşteri avansı mahsubu tedarikçiyle aynı, FNS-D156).

`20261209063140_AddOpenItemOpeningLineExchange` (P2-e2a) iki şablona `outstandingAmount`'tan hemen sonra `faturaKuru` ve
`tlKarsiligi` kolonlarını ekler (12 kolon). Dövizli kalem kendi fatura kurunu taşır (YOL-D103); TL karşılığını ERP hesaplar:
açık tutar × fatura kuru, her kalem ayrı, kuruşa yarım yukarı (`,005` ve üstü yukarı; YOL-D105, FNS-D164). Hesap tek backend
hesaplayıcısındadır (`FinanceFunctionalAmountCalculator`, tam sayı aritmetiği, tek son yuvarlama). Dosyadaki Mikro TL değeri
yalnız karşılaştırılır; ERP hesabından farklıysa satır engellenmez, `functional_amount_differs` uyarısı verilir ve ERP değeri
kaydedilir. Dövizli kalemde iki kolon zorunludur (`required`), TL kalemde (Settings TL kimliği) boş kalır
(`lira_value_not_allowed`). Parti satırı kuru, ERP TL değerini ve Mikro TL değerini birlikte tutar
(`CK_OpenItemOpeningBatchLines_Exchange`: üçü birlikte var ya da yok); onayla yazılan açık kalem kuru ve ERP TL değerini
`ExchangeRateText`/`FunctionalAmountText` alanlarına yazar (`CK_OpenItems_Exchange`). Down, kur taşıyan parti satırı
varken ilk adımda `THROW 52551` ile durur (forward fix). Bu migration'dan önce gönderilmiş dövizli satırların kur alanları
boştur. Kur türü ve dövizli faturanın KDV'si gibi sonraki FX dilimleri (FNS-D158/159/161/162) bu dilimde yoktur.

### P2-e3 karşılıksız evrak açık kalemi (`KarsiliksizEvrak`, YOL-D115)

SINAN-CEVAP 7654029844: açılışta elde bulunan karşılıksız çekin / protestolu senedin alacağı açık alacak dosyasına (`receivables`)
`kalemTuru = KarsiliksizEvrak` ile girer: `documentNumber` çek/senet numarasıdır, `dueOn` zorunludur ve karşılıksız/protesto
günüdür; para birimi, kur ve TL karşılığı kuralları faturayla aynıdır. Kalem türü yalnız alacak dosyasındadır (borç dosyasında
`item_kind_not_in_template`). Onay `opening.dishonoured-instrument-receivable.v1` türlü, yönü alacak bir açık kalem yazar; tahsilat
bu kaleme dağıtılabilir, cari ekstresi açık kalemi diğer açılış alacakları gibi bir kez okur. Açılıştaki karşılıksız/protestolu evrak
satırı cari satırı yazmaz (yalnız evraklı risk); risk portunda bu kalem açık alacaktır, evrak ise evraklı riskte ve karşılanan
kısımda durur — normal karşılıksız çekle aynı biçimde tutar bir kez sayılır.

SINAN-CEVAP 7655514554:
- **Madde 1 (tahsilatla risk düşer):** dosya çözümlenirken satır, aynı cari hesabın aynı numaralı, aynı para birimli ve tutarı satırın
  belge tutarına (`originalAmount`) eşit tek açılış Bounced/Protested evrakına bir kez bağlanır
  (`OpenItemOpeningBatchLines.LinkedInstrumentId`, canlı satırda evrak başına tek bağ — `UX_OpenItemOpeningBatchLines_LinkedInstrument`);
  sonradan numara ile yeniden eşleştirme yapılmaz. SINAN-CEVAP 7657376509 kart 1 madde 1: canlı öncesi kısmen ödenmiş evrak da
  bağlanır (karşılaştırma açık tutarla değil belge tutarıyla). Bağlı evrakın evraklı riski (ve karşılanan kısmı) tutarından tahsil
  edilen kadar düşer — canlı öncesi ödenen kısım (belge tutarı − kalemin yüklemedeki tutarı) ve kalemde sonradan tahsil edilen
  (kalemin ilk tutarı − açık tutarı), yani riskte yalnız kalemin açık tutarı durur; sıfırın altına inmez
  (`FinanceDishonouredInstrumentLink`; risk portu ve kredi paneli aynı hesabı kullanır).
  Kalemin açık tutarı sıfıra inince evrak, aynı kayıtta, bir sonraki sürümüne kayıtlı bir adımla `DishonouredSettled` (10)
  durumuna geçer ve riskten çıkar; dağıtım geri alınıp tutar yeniden açılınca açılış durumuna (4/5) geri döner. Adımı kullanıcı
  komutu değil, kalemin açık tutarını değiştiren her yazım (dağıtım, geri alma, mahsup, mahsup ters kaydı) `FinanceDbContext`
  kayıt adımında yapar; sürüm çitleri (kalem + evrak, `CustomerInstrumentMovements` sürüm tekilliği) yarışı belirler, aynı
  durumdaki evrak için adım yazılmaz (idempotent). Hareketin `CorrelationId`'si kalemin kimliği ve sürümüdür
  (`open-item:<id>:v<n>`), tarihi kaydın İstanbul iş günüdür. Bağsız (eşleşmeyen) satırda evrak bütün riskiyle kalır.
  Adım, kayıt adımında isteğin denetim toplayıcısına (`FinanceDbContext`'in kapsamlı `IAuditEventCollector`'ı) kendi denetim olayını
  ekler (`finance.customer-instrument.dishonoured-settled.v1` / `-reopened.v1`, aktör `System`
  `finance.dishonoured-instrument-link`, tetikleyen kullanıcı ve kalem sürümü onay bağlamında); hareketin ve olayın
  `CorrelationId`'si aynı kayıttaki komut/olgu satırlarının (ör. dağıtımın komut kaydı) taşıdığı tetikleyen isteğin kimliğidir —
  yoksa ya da birden çoksa kalemin kimliği ve sürümü (`open-item:<id>:v<n>`). Write guard 4/5 ↔ 10 adımını yalnız bu kayıt adımı
  kalemin açık tutarını okuyup yetkilendirdiyse kabul eder; bağlı evrak aynı kayıtta başka bir yoldan da değişiyorsa kayıt
  reddedilir (sessizce atlanmaz). Senkron `SaveChanges` adımı async'i bekleyerek çalıştırır (host'ta senkronizasyon bağlamı yok).
  DEC-FIN-016 çek/senet risk görünümü (`RiskAuthorizedAsync`) bağlı evrakı görünümün gününde tahsil edilmemiş tutarıyla gösterir:
  her dağıtım / mahsup ekonomik tarihinden (tarihsiz eski dağıtım kayıt iş gününden), geri alma ve ters kayıt kendi tarihinden
  itibaren sayılır; canlı öncesi ödenen kısmın kendi dağıtımı olmadığından evrakın açılış gününden itibaren sayılır; tarihsiz
  dağıtım/mahsup toplamı kalemin ilk tutarı − açık tutarına eşit değilse görünüm `Unavailable` döner. O gün tamamen
  tahsil edilmiş ya da `DishonouredSettled` evrak "Tahsil edildi" kovasında, açık riskin dışında görünür.
  **Yükleme sırası (SINAN-CEVAP 7657376509 kart 1 madde 3):** önce çek/senet (`Cek_Senet`), sonra açık alacak (`Acik_Alacak`)
  dosyası yüklenir. Bağ yalnız açık alacak dosyası çözümlenirken kurulur; sonradan bağlama kodu yazılmaz. Ters sırada yüklenen
  satır `opening_instrument_not_found` uyarısı verir ve bağsız kalır (evrak bütün riskiyle). Aynı nedenle açılış evrakı yanlış
  yüklenip ters kaydedilir (`OpeningReversed`) ve doğrusu yeniden yüklenirse eski satır ters kaydedilmiş evraka bağlı kalır, aynı
  belge no ile yeni satır yüklenemez; yeni evrak tahsilattan bağımsız olarak tüm riskiyle kalır (temkinli taraf, #1325 review B P3-1).
  **P2-e3c (SINAN-CEVAP 7696971544 madde 1, "Evet, aynı kural"):** açılışta alacağı kapanmış (portföy, banka veya ciro) ve
  canlıda karşılıksız/protestolu olan evrakın kendi açık kalemi (`opening.instrument-reopened-receivable.v1`, `SourceId` = evrak)
  aynı kuralla bağdır: kaleme dağıtılan tahsilat kadar evrakın evraklı riski ve karşılığı düşer, kalem tamamen tahsil edilince
  evrak `DishonouredSettled` (10) olur, tahsilat geri alınınca kapanış hareketinin bıraktığı duruma (4/5) döner; geçmiş tarihli
  risk görünümü tahsilatı ekonomik tarihinden düşer. İade edilmiş evrak (`ReturnedToCustomer`) zaten riskte değildir, adım almaz.
  **Bağsız karşılıksız evrak (SINAN-CEVAP 7697199223 madde 3, "Açık alacakla sınırla"):** kendi açık kalemi olmayan canlı
  karşılıksız/protestolu evrak (açılış durumu yok: normal canlı çek, cirodan dönen canlı çek) satış riskinde en çok carinin aynı dövizdeki açık alacağı kadar
  sayılır: havuz, açık alacak toplamından bağlı evrakların kalemleri düşülerek bulunur ve en eski karşılıksızdan (karşılıksız günü,
  vade, kimlik) başlayarak min(evrak, kalan havuz) dağıtılır; evraklı risk ile karşılığı aynı tutardır, durum adımı yoktur.
  Bağlanmamış açılış karşılıksız evrakı yukarıdaki kuralla bütün riskiyle kalır (sınır uygulanmaz).
  **SINAN-CEVAP 7704604342 madde 1 (7699654748'i genişletir):** havuzdan, aynı carinin aynı dövizdeki portföyde veya
  bankada olup henüz tahsil edilmemiş evraklarının karşıladığı alacak da düşülür (evraklı riskin karşılık kümesindeki
  portföy/banka evrakı: ciro edilmiş evrak ve alacağı açılışta kapanmış portföy/banka evrakı hariç), en az sıfır, en eskiden
  dağıtımdan önce. Altın örnek: fatura 100, karşılıksız çek 100, portföy çeki 100 → evraklı risk 100 (önceden 200). Çift
  düşme yoktur: satış riski = max(0, bakiye − karşılık) + evraklı; karşılıksız çekin sınırlı tutarı ikisinde de aynıdır ve
  portföy çeklerinin bıraktığı alacağı geçmez.
  **SINAN-CEVAP 7708109041 ("Açılış ve canlı aynı davranır"):** bağlı karşılıksız evrak (açılış `KarsiliksizEvrak` bağı ve
  #1365'in yeniden açılan kalemi) de aynı havuzdan pay alır. Havuz (döviz başına, en az 0) = bağsız açık kalemler (bu hesabın
  payıyla) + her bağlı evrakın havuz payı s − karşılık kümesindeki portföy/banka yüzleri. s = min(r, kalemin bu hesaptaki devir
  payı); r = evrakın kalanı (yüz − tahsil). Dağıtım iki geçiştir, her biri en eskiden: önce bağlı evrak min(s, havuz) + (r − s),
  sonra bağsız canlı evrak min(yüz, havuz). Altın örnek: KarsiliksizEvrak 100 + açılış evrakı 100 + portföy çeki 100 → evraklı
  risk 100 (önceden 200). Havuz durum adımı atmaz: bağlı evrakın 4/5 ↔ 10 adımı yalnız kaleminin kalanına bağlıdır. Bugünkü
  risk görünümü bağlı evrakta da bu tutarı gösterir; geçmiş günün görünümü değişmez.
  **SINAN-CEVAP 7709839625 madde 1 ("Karşılanmasın, risk tam kalsın"):** karşılıksız evrakın alacağı bakiye devriyle başka
  cariye geçmişse, eski hesabın portföy/banka çeki o alacağı karşılamaz ve risk düşmez. Bağlı evrakta kalemin devredilen kısmı
  (r − s) havuz dışında tam sayılır (örnek: yeniden açılan 100'ün tamamı devredilmiş, aynı hesapta portföy 100 → evrak 100,
  evraklı risk 200; 40'ı devredilmiş → evrak 40, risk 140). Bağsız evrakın havuzu zaten yalnız bu hesabın payını içerir:
  devredilen alacak havuzda yoktur, karşılık yalnız bu hesapta kalan alacağı düşürür. Devir yüzünden havuzun küçülmesi
  karşılık değil, SINAN-CEVAP 7697199223 madde 3 sınırıdır.
  **Değişmezlik:** karşılık yoksa her evrakın tutarı öncekiyle birebir aynıdır; bu, bakiye devriyle kalemi başka cariye geçmiş
  bağlı evrak için de geçerlidir (s + (r − s) = r).
  **ASSUMPTION-P2E3E-1, geri alınabilir uygulama ayrıntısı:** "önce bağlı, sonra bağsız" sırası. Tek karışık sırada toplam
  değişmezdi, yalnız evrak başına bölüşüm değişirdi: eski bir bağsız çek, bağlı evrakın kendi kaleminin payını alabilirdi.
  **Teminat hesabı görünümü (#1384 review A P3-1):** aynı hesapta iki carinin (bağlı ya da bağsız) karşılıksız evrakı varsa tek
  havuz kurulamaz; evraklı risk okunamaz (`finance_documentary_risk_unreadable`) döner, tahmin edilmez.
  **SINAN-CEVAP 7699654748:** kredi paneli (ve teminat hesabı görünümü) evraklı riski satış riskiyle aynı kuralla
  (`FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync`, tek yer) gösterir; iki rakam aynıdır. Geçmiş tarihli
  çek/senet risk görünümü (`GET /api/v1/finance/customer-instruments/risk`) bağsız canlı karşılıksız evrakı tam tutarıyla
  gösterir ve böyle bir evrak gösterildiğinde yanıtta `uncappedDishonoured = true` döner; ekran (Çek/senet riski bloğu ve
  ana sayfa risk kartı) "geçmiş tarihte sınır uygulanmaz" notunu yalnız o zaman gösterir. Bugünkü satış riskinde sınır sürer.
  SINAN-CEVAP 7711195449: not bağlı karşılıksız evrakı (`KarsiliksizEvrak` ve yeniden açılan kalem) da kapsar; geçmiş günde
  o günkü kalanıyla, havuz uygulanmadan gösterilen bağlı evrak da bayrağı açar. Yalnız metin değişir, rakamlar aynı kalır.
  **Geri alınabilir uygulama ayrıntıları** (karar değil, değiştirilebilir): "en eski" sırası karşılıksız günü (`StatusChangedOn`),
  sonra vade, sonra kimliktir; bağlanmamış açılış 4/5 evrakı sınırsız ve tam tutarıyla kalır; havuz yalnız açık alacak
  kalemlerinden oluşur (dağıtılmamış tahsilat dağıtılana kadar düşmez); bakiye devriyle bu hesaba gelen ve evrakı başka hesapta
  duran bağlı kalem bu hesabın havuzunda sayılır; müşteriye iade edilmiş (`ReturnedToCustomer`) açılış evrakının hâlâ açık
  yeniden açılan kalemi bir evrakı karşılamadığı için havuzda kalır (bağlı sayılan kalemler yalnız 4/5'teki evrakınkilerdir).
  Tarihli risk görünümünde "bugün" kuralı: istenen gün şirket iş günü bugün veya sonrasıysa sınır uygulanır, öncesiyse
  uygulanmaz (iş günü okunamazsa uygulanmaz ve not çıkar). ASSUMPTION-RISKNOT-1 (#1189 7726879927): bağlanmamış açılış 4/5
  karşılıksız evrakı geçmiş tarihli risk notunu açmaz (satış riskinde zaten tam tutar; sınır uygulanmaz).
- **Madde 2:** yaşlandırma raporu (`party-aging`) bu kalemleri ve #1307'nin yeniden açılan açılış alacağını
  (`opening.instrument-reopened-receivable.v1`, YOL-D116) ayrı satırda `dishonouredInstrument = true` ile gösterir ("Karşılıksız evrak").
  Rapor ve denetçi paketinin `*-aging.csv` düzeni değişti: sonda tek yeni kolon, aynı cari × hesap × para birimi iki satırda
  olabilir (ayrıntı `src/backend/Modules/Reporting/README.md`).
- **Madde 3:** cari için aynı numarada açılış karşılıksız/protestolu evrakı yoksa `opening_instrument_not_found`, varsa ama tutarı
  satırın belge tutarından / para birimi farklıysa (ya da birden çok eşleşme varsa) `opening_instrument_mismatch` uyarısı verilir;
  satır yüklenir, bağlanmaz. Mutabakat raporu provada bu araçla çıkarılır, uygulama içi ekran canlı sonrasına kalır
  (SINAN-CEVAP 7657376509 kart 1 madde 2).
  İki kod sözleşmede (`contracts/migration/opening-templates-v1.json`, `reconciliationExceptions`) açılış mutabakat raporunun
  listelediği istisnalardır: `tools/migration/reconcile_opening_totals.py --exceptions` bu satırları rapordaki `exceptions`
  listesine yazar (çıkış kodunu değiştirmez).

`20261212163346_AddDishonouredInstrumentOpeningItems` `CK_OpenItemOpeningBatchLines_Facts`, `CK_OpenItems_Direction`,
`CK_CustomerInstruments_State` (10) ve `CK_CustomerInstrumentMovements_Status` (yalnız 4/5 → 10 ve 10 → 4/5) kısıtlarını genişletir,
`LinkedInstrumentId` kolonunu, filtreli tekil indeksini ve FK'sını ekler; Down, böyle bir satır, açık kalem, bağ, `DishonouredSettled`
evrak veya bu duruma giren/çıkan hareket varken ilk adımda `THROW 52576` ile durur (forward fix).
`20261214113014_AddReopenedReceivableInstrumentSettlement` (P2-e3c) `CK_CustomerInstruments_State`'e açılış durumu 1, 2 veya 7
olan evrakın `DishonouredSettled` (10) durumunu ekler (cirodan dönen evrak cirantasını korur); Down, böyle bir evrak varken ilk
adımda `THROW 52578` ile durur (forward fix).

### P2-f2 çek/senet açılış partisi (şablon v2, `Cek_Senet`)

`20261212152526_AddInstrumentOpeningBatches`, `InstrumentOpeningBatches`, `InstrumentOpeningBatchLines` ve
`InstrumentOpeningBatchCommands` tablolarını, müşteri çekine `OpeningOn`/`OpeningStatus`, verilen çeke `OpeningOn` kolonlarını
ve `OpeningReversed` durumlarını (müşteri 9, verilen 5) ekler. Down, saklanmış parti veya açılış çek/senedi varken ilk adımda
`THROW 52575` ile durur (forward fix). Dosya 20 kolondur (`FinanceInstrumentOpeningBatchFormatV1.Columns`); yol
`/api/v1/finance/instrument-opening-batches`, P2-e ile aynı biçimde önizle → gönder → onayla/reddet → engelli satırı çıkar,
ayrıca ters kayıt (`/reversals`). Yetkiler `finance.opening-balances.propose` / `.approve` (yeni yetki yok); hazırlayan onaylayamaz
ve ters kayıt yapamaz, Settings açılış dönemi açık olmalıdır.

Kural (SINAN-CEVAP 7555933914 madde 4–8, 7545199574 madde 1): açılış cari bakiyeyi Mikro'ya göre değiştirmez. Portföydeki veya
bankadaki müşteri çeki cari defterine `OpeningInstrumentReceivable` (borç) ve `OpeningInstrumentClosure` (alacak) çifti yazar;
tahsili yalnız banka girişidir (tahsil kaynağı ve para olayı yok), karşılıksız/iade `OpeningInstrumentReopened` ile alacağı yeniden
açar. SINAN-CEVAP 7591553851 madde 2: aynı adım (portföy/bankadan karşılıksız, protesto veya iade; açılışta ya da sonradan ciro
edilmişse cirodan karşılıksız/protesto) yeniden açılan alacağı bir açık kalem olarak da yazar
(`opening.instrument-reopened-receivable.v1`, yön alacak; `CK_OpenItems_Direction` genişler): başlangıç ve açık tutar evrakın
tutarı, ekonomik tarih ve vade adımın (karşılıksız/iade) tarihidir (SINAN-CEVAP 7652346901: yaşlandırma çekin döndüğü günden
başlar). Normal (açılış dışı) karşılıksız çek yeni açık kalem yazmaz — müşterinin faturası kendi vadesiyle açık kalır — bu yüzden
uyulacak ayrı bir vade kuralı yoktur. Dövizli evrakta açılış satırının kuru ve ERP TL karşılığı açık kaleme yazılır. Kalemin makbuzu ve kimliği hareketten
türetilir, adım tekrarında ikinci kalem yazılmaz; açılış dönemi kapalıysa adım reddedilir. Tahsilat bu kaleme dağıtılır, geçmiş
tarihli okuma ve yaşlandırma onu karşılıksız tarihinden görür, satış riski açık tutarını bir kez sayar (ayrı ekleme kaldırıldı).
Cari defter bu açık kalemi okumaz: borç satırı hareketin kendi satırıdır, aynı tutar ikinci kez yazılmaz. Açılıştan sonraki ciro yalnız tedarikçi borcunu yazar; bu çekle ciro dağıtımı
reddedilir (`finance_allocation_source_opening_instrument`). Ciro edilmiş açılış evrakı satır yazmaz (takip ve evraklı risk),
karşılıksız/protestolu açılış evrakı da satır yazmaz (alacak P2-e açık kalemiyle taşınır, evraklı risk sayılır). Verilen açılış
çeki `GivenInstrumentIssue` (borç) ve `OpeningGivenInstrumentDebt` (alacak) yazar. Alınan çekte çekin bankası ve şubesi (`bankName`, `branchName`) ile tahsile
verildiği kendi banka hesabımız (`collectionBankAccountCode`, yalnız AtBank) ayrı ayrı saklanır (SINAN-CEVAP 7591553851 madde 5);
banka hesabı kolonları (`collectionBankAccountCode`, `ownBankAccountCode`) hesabın kısa **kodudur**, adı değil (YOL-D118, aşağıda);
verilen evrakta banka adı ve şube boş kalır (dolu satır `field_not_allowed`). Bir dosyada tek kesim tarihi vardır: ilk satırın `asOfDate`'inden farklı tarihli
satır `as_of_date_mismatch` ile durur. Seri anahtarı yaygın farklarda veritabanının kimlik indeksleri gibi karşılaştırılır (büyük/küçük harf ve
sondaki boşluk farkı yok sayılır), böylece "AKBANK"/"Akbank " çakışması önizlemede yakalanır. Yalnız collation'ın bildiği eşitlikler
(ß/SS, bağlı harfler, genişlik ya da üretimde Turkish_CI_AS gibi başka bir collation) önizlemede değil, evrak yazılırken kimlik indeksinde
yakalanır (`serial_in_use`, onay `apply_refused` döner; kapalı kalır, yalnız daha geç).

Bilinen ve temkinli asimetri (#1307 review B P3): açılış verilen çeki iade/iptal olunca yeniden açılan tedarikçi borcu açık kalem
değildir, yalnız cari defter satırıdır (`GivenInstrumentReversal`); çift rollü firmanın müşteri riskinden düşülmez (risk olduğundan
fazla görünür). Cari devri: karşılıksız devirden önceyse yeniden açılan alacak açık kalem olarak devirle halefe geçer; devirden
sonraysa alacak açılışta eski hesapta kapandığı için eski hesapta açılır (SINAN-CEVAP 7587202918 madde 3'teki tahsilat kuralı). Devir ile açılış çekinin karşılıksızı aynı anda
işlenirse işlem sırasına göre biri önce gelir ve sonuç yukarıdaki iki sıradan biridir; tutar yine bir kez sayılır. P2-e3c ile
(#1307 review B P3-4 takibi kapandı) kısmen tahsil edilmiş yeniden açılan açılış alacağında evraklı risk ve karşılığı kalan açık
tutarı kullanır. Kapanmış tedarikçi borcu, dağıtılmamış ciro
kredisi ve devir kaynakları açılış evrakını saymaz. Ters kayıt yalnız açılıştan beri hareket görmemiş evrakta yapılır, satır
silinmez; satır serbest kalır ve aynı seri yeniden yüklenebilir. Seri çakışması dosyada ve sistemde SHA-256 seri anahtarıyla
(alınan: tür|no|keşideci|banka; verilen: banka hesabı|tür|no) reddedilir.

### YOL-D118 banka hesabı kodu

SINAN-CEVAP #1189 7657376509 madde 4: açılış çek/senet dosyasındaki `collectionBankAccountCode` ve `ownBankAccountCode`
kolonlarına banka hesabının sistemdeki kısa kodu yazılır; eski görünen ad eşleşmesinin yerine geçer.
`20261212183211_AddBankAccountCode`, `BankAccounts` tablosuna boş geçilebilir `Code` (`varchar(32)`) kolonunu,
şirket içinde tekil filtreli indeksi (`UX_BankAccounts_CompanyId_Code`, `[Code] IS NOT NULL`; önerilmiş ve onaylı bütün hesaplar)
ve `CK_BankAccounts_Code` kontrolünü (boş/boşluklu kod yok) ekler. Eski satırlar NULL kalır, kod uydurulmaz. Down, kodu dolu bir hesap
varken ilk adımda `THROW 52577` ile durur (forward fix); kodsuz depo geri alınır.

Kod kuralı (`FinanceBankAccountCode`, Settings indirim grubu kodu kuralıyla aynı): kırpılır ve büyük harfe çevrilir (invariant),
sonra 1–32 karakter A–Z, 0–9, `_` veya `-`, harf ya da rakamla başlar. Kod öneri anında (`BankAccountProposeRequest.code`,
isteğe bağlı) verilir; geçersizse `bank_account_code_invalid`, şirkette başka hesapta varsa `bank_account_code_taken` döner,
yarışta indeks reddeder (`concurrent_change`). Kod verilmeyen öneri eski idempotency özetiyle aynı kalır (null özete girmez).
Kart (`BankAccountCard.code`) ve F-04 listesi kodu gösterir. Açılış dosyasında kod aynı biçimde normalize edilip onaylı hesabın
koduyla karşılaştırılır (büyük/küçük harf farkı yok); bulunamazsa `bank_account_unknown`. Onay öncesi yeniden denetim hesabı
satırda saklanan kimlikle okur.

**Sonradan kod verme / değiştirme (SINAN-CEVAP #1189 7660186861 madde 3, "Tek adımda"; NEEDS-SINAN 7658138992'nin cevabı):**
`POST /api/v1/finance/bank-accounts/{accountId}/code` (`SetFinanceBankAccountCodeV1`, gövde `{ expectedVersion, code }`,
`Idempotency-Key` zorunlu). Banka hesabı önerme yetkisi (`finance.bank-account.propose`, `FinanceAction.SetBankAccountCode`)
olan kişi kodsuz hesaba kod verir ya da mevcut kodu değiştirir; Ö4 (öneren ≠ onaylayan) adımı yoktur, yeni yetki adı yoktur.
Komut adı `finance.bank-account.code.set`; idempotency kaydı öneri ve IBAN değişikliğinden ayrıdır, aynı anahtar ve gövde
ilk cevabı ilk korelasyonla tekrar eder. Sıra: yetki → anahtar → kimlik/sürüm metni → kod (boş: `bank_account_code_required`,
kural dışı: `bank_account_code_invalid`; ikisi de hiçbir okuma yapılmadan) → replay → hesap (yoksa veya başka şirketinse
`bank_account_not_found`, kalıcı kayıtlı ret) → beklenen sürüm (`version_conflict`, kalıcı kayıtlı ret) → aynı kod
(`bank_account_code_unchanged`) → tekillik (`bank_account_code_taken`; okumayı geçen yarışta indeks reddeder ve
`concurrent_change` döner) → hesap, komut kaydı ve audit tek kayıtta. Audit olayı `finance.bank-account.code-set.v1`,
önceki ve sonraki kod `BeforeJson`/`AfterJson` içinde, izin adı `finance.bank-account.propose`.

Komut **önerilmiş ve onaylı** hesapların ikisinde de çalışır. Kod, açılış dosyasının hesabı bulduğu addır; Ö4'ün onayladığı
bir banka verisi değildir ve üzerinde para hareket etmez. Bu yüzden onaysız kartta atlanan bir onaylı değer yoktur; YOL-D118
öncesindeki bütün hesaplar da (onaylı ya da değil) kodsuzdur. Onay durumu, IBAN, bekleyen IBAN değişikliği ve para hareketi
beyanı değişmez. Sürüm bir artar; eski sürümle hazırlanmış bir onay `version_conflict` alır ve yeniden okunur. Açılış
dosyasında hazırlanmış satırlar hesabı kimlikle sakladığı için kod değişikliğinden etkilenmez. Kodu **kaldırmak** kararın
kapsamında değildir ("kod verme veya değiştirme") ve sunulmaz. F-04 listesinde öneren yetkisi olan kişiye her satırda
"Kodu ver/değiştir" kontrolü gösterilir; sunucunun kod retleri alanın yanında gösterilir.

## E-35: cash payment and cash receipt (kasa tediye / kasa tahsilat) — FNS-D206, FNS-D207, FNS-D209

| Part | What |
|---|---|
| Kind | `ManualBankPayments`, `OutgoingMoneyEvents`, `OutgoingMoneyEventReversals`, `ReceiptDrafts` and `MoneyEvents` carry a required `TreasuryKind` (0 = bank, the default of every older row; 1 = cash), checked to 0/1. A cash row carries no bank reference and no POS fact (`CK_*_TreasuryKind`) |
| Cash payment | The manual payment routes and permissions are reused (FNS-D206): the draft names `treasuryKind: "Cash"` and a cash account (approved, same currency, no pending passivation; `cash_account_ineligible` / `cash_account_passivation_pending`, re-checked at approval); a bank reference is refused (`cash_payment_bank_reference_not_allowed`). Draft → another person's approval → record, as for the bank (FNS-D207). The record checks the CASH book with the fail-closed balance guard (FNS-D11), claims no bank transaction and reserves its number from the cash voucher series (FNS-D209). A bank payment's payload has no `treasuryKind` member, so its hash and answers are unchanged |
| Ledger | The treasury ledger reads each book's own rows only: a bank account never sees a cash movement and a cash account sees its cash receipts, cash payments and their reversals (FNS-D6: no conversion). The bank statement match candidates stay bank-only |
| Migration `20261214203721_AddCashTreasuryMovements` | Columns, the receipt approval columns and checks, `IX_ReceiptDrafts_PendingCashApproval`. Pure DDL up. `Down` refuses with `THROW 52587` while any cash row or receipt approval state exists (forward fix) |
| Cash receipt | The manual receipt routes and permissions are reused for the draft and the record (FNS-D206): the draft names `treasuryKind: "Cash"` and a cash account (the cash payment's eligibility rule); a bank reference or a POS fact is refused. Record writes the money at once into the cash book, claims no bank transaction, reserves its number from the cash receipt series (FNS-D209) and leaves the receipt `Pending` (FNS-D207) |
| Approve / reject | `POST /api/v1/finance/manual-receipts/{sourceId}/cash-approval` (`ApproveCashReceiptRequest`) and `POST .../{sourceId}/cash-rejection` (`RejectCashReceiptRequest`), both under `ApproveRecordedReceipt` → `finance.manual-receipt.approve` (registered, not Critical, no grant). The decider is never the recorder (`finance_approver_is_recorder`, 403). Expected version, `Idempotency-Key` (a missing source and a stale version are recorded terminal answers that replay), one save with the command record and the audit (`finance.cash-receipt.approved.v1` / `.rejected.v1`), and a fence right before the save; the rejection also fences before its Serializable transaction commits, so a permission lost during the save rolls everything back |
| Rejection | FNS-D211/D212/D214: the rejection writes its own reversal (counter-source and counter-event in the cash book) and a `ReceiptRejections` row (recorder ≠ rejecter, append-only). The reversal is dated the company business day of the decision (`FinanceBusinessDay`, Europe/Istanbul of the server clock); the request's `occurredOn` must state that day (`cash_receipt_rejection_not_business_day`, 422; no zone → 503 `finance_business_day_unavailable`), so past days' cash balances and reports never change. FNS-D11 is checked on the cash balance of that day and on the latest balance. A distributed receipt is refused until its distribution is released; allocation after a rejection is refused (`finance_source_already_reversed`). The party ledger, risk port, balance transfer snapshot and list pair the rejected receipt with its reversal so the pair nets to zero once. That a Rejected receipt has its `ReceiptRejections` row, and that a recorded cash original is `Pending`, are kept by the service (one save), not by a database constraint |
| Migration `20261214230133_AddCashReceiptRejections` | `ReceiptRejections` (shape check, recorder ≠ rejecter under BIN2, composite foreign keys to `ReceiptDrafts`, two unique indexes). Pure DDL up. `Down` refuses with `THROW 52589` while any rejection exists (forward fix). E-35 took 52587, 52588 (Settings cash series) and 52589 from the 52580-52589 block first agreed for FX; each is used by no other migration |
| Onaylarım (`finance.cash-receipt.v1`) | `FinanceCashReceiptWorkInboxSourceV1` lists pending cash receipts under `finance.manual-receipt.approve` with the rule `finance.cash-receipt-approval-required` (actual = amount) and the references receipt, party, company account, cash account (labelled with the cash account's name) and currency; approved and rejected receipts stay readable for replay. The Work host approves without a reason and rejects with a required reason and **no date**: `ICashReceiptApprovalService.RejectOnDecisionDayAsync` books the reversal on the Istanbul business day of the decision (FNS-D214). Known limit: the date is part of the rejection's idempotency payload, so a same-key retry after the business day changed answers 409 instead of a replay (no second reversal). No delegation lease is offered for this purpose (503 with a `delegationId`). Shell capability `finance.cash-receipt.work-decision` (Finance shell 1.37) |
| No future date in the cash book (FNS-D216, FNS-D217, 15 December 2026) | Every write to the cash book is dated no later than the company business day (`FinanceBusinessDay`, Europe/Istanbul of the server clock) at the moment it is written (FNS-D217, Sinan: "kasaya yazan her işlem"). The paths: cash receipt draft save and record (`ReceiptDraftService`, the stored date checked again with the record clock); cash payment draft save and record (`ManualBankPaymentService`); cash expense payment draft save and record (`ExpensePaymentService`, `SourceKind` Cash); cash transfer preview and commit when either leg is cash (`CashTransferService`); the reversal of a cash receipt at proposal and at approval, when it is booked (`ReversalProposalService`); the reversal of a cash payment at proposal and at approval (`PaymentReversalProposalService`). A later date is refused with 422 `cash_movement_future_dated` on the date field before anything is written (not terminal: the idempotency key stays free); when the business day cannot be resolved the answer is 503 `finance_business_day_unavailable`. The cash receipt rejection (FNS-D214) is always booked on the decision's business day, and a cash opening balance already refuses an as-of date after today (FNS-D86, `opening_as_of_date_in_future`). Bank receipts, bank payments, bank expense payments, bank-only transfers and bank reversals keep their own date rule. `FinanceCashMovementDate` is the single check; its `Decide` seam pins the 503 branch in unit tests (the zone always resolves on the test hosts, so the `RejectOnDecisionDayAsync` 503 branch is covered by the same `FinanceBusinessDay` answer, not by a separate test) |

## Masraf ödemesi dört göz: önce kayıt, sonra başka kişinin onayı — FNS-D208, FNS-D210, FNS-D213, FNS-D215, FNS-D216, FNS-D217, FNS-D224, FNS-D225, FNS-D228, FNS-D229, FNS-D230, FNS-D231, FNS-D232, FNS-D233, FNS-D234, FNS-D239

| Part | What |
|---|---|
| Order (FNS-D208) | A new expense payment draft is recorded first and approved afterwards by another person. Record (`POST …/expense-payments/{id}/record`) keeps the FNS-D11 balance check on the payment date and writes the money once; the row becomes `Recorded` with `RecordApproval = 1` (Pending). The legacy approval (`…/approval`) refuses such a draft with 422 `expense_payment_records_first` (`ValidationFailed`). FNS-D224, and FNS-D228 for a bank-sourced payment: the accounting event `finance.expense-payment.recorded.v1` is published at the record for cash and bank payments alike, as before (its source carries `recordApproval: Pending` and no approver yet) |
| Approve | `POST /api/v1/finance/expense-payments/{paymentId}/recorded-approval` (`ApproveRecordedExpensePaymentRequest`: payment id, expected version) under the existing `finance.expense-payment.approve` (FNS-D210; no new permission, no grant). FNS-D231: the approver is neither the recorder (`finance_approver_is_recorder`) nor the preparer or a reviser of the draft (`payment_approval_invalid`); both answer 422 (`ValidationFailed`), and `CK_ExpensePayments_Status` refuses an approved record-first row whose `ApprovedBy` equals its own `PreparedBy` or `RecordedBy` (BIN2). Only a pending recorded payment (`expense_payment_not_pending`, 422). The approval sets `RecordApproval = 2`, `ApprovedBy`/`ApprovedAtUtc` and keeps the recorded version; it publishes no new accounting event (FNS-D224) |
| Reject (FNS-D213, FNS-D215) | `POST …/{paymentId}/recorded-rejection` (`RejectRecordedExpensePaymentRequest`: id, expected version, reason ≤ 1000) under the same permission; the rejecter is not the recorder (`finance_approver_is_recorder`, 422) and, per FNS-D233 (FNS-D231's rule on the rejection; FNS-D118 preparer side), not the preparer or a reviser (`payment_approval_invalid`, 422). FNS-D228: a bank-sourced payment is rejected as a cash one (bank reversal, counter event). FNS-D230: a payment whose accounting journal is already approved can still be rejected; the rejection does not consult Accounting. The rejection writes a separate, append-only reversal row (`finance.ExpensePaymentRejections`, unique per payment, `CK_ExpensePaymentRejections_Shape`) dated the company business day of the decision (`FinanceBusinessDay`, Europe/Istanbul of the server clock); it may not precede the payment date (`finance_reversal_before_payment`). FNS-D11 is asked on the rejection day with a zero outflow (the reversal brings the money back), so an unusable balance source answers 503 and nothing is written. The treasury ledger counts the reversal as incoming on its day; the original movement never changes. FNS-D224 (FNS-D220's method): the same save publishes the counter accounting event `finance.expense-payment.rejection-reversed.v1` (`FinanceExpensePaymentRejectionReversedV1`, schema 1: the rejected payment, its rejecter, reason and reversal day), occurring at the rejection |
| Accounting reader (FNS-D224) | Accounting's Finance journal source reader accepts a record-first `recorded.v1` source only while its approval is pending and names no approver; the normal journal source provider keeps the payment a source when pending, approved by another person (never the preparer or the recorder) or rejected (the original fact is not withdrawn; its counter is its own event). Accounting does **not** subscribe to the counter event yet: no counter journal is prepared from it in this slice. The outbox dispatcher advances past an event no consumer subscribes to, so a counter event published before that consumer exists is **not** waiting in the outbox. FNS-D229: the FNS-D227 pre-go-live Accounting slice (the cash transfer's, PR #1442) also turns this counter event into a reversal journal draft, re-reads the expense payment rejection events published before it once, and go-live waits for it. FNS-D230: when the payment's journal is already approved, that reversal journal goes to approval in Accounting |
| Version (#1441's rule) | Accounting binds to the RECORDED version. A record-first approval or rejection keeps the payment's version at the record's (the cash transfer approval's rule for `finance.cash-transfer.recorded.v1`), so the version Accounting read does not move; the counter event names the same version. The expected version of a decision is the recorded version; one decision only (a second one answers `expense_payment_not_pending`), and two racing deciders meet in the Serializable transaction (the deadlock victim answers 503). `RecordApproval` is a concurrency token beside `Version`, so a decision saved over a payment another decider already moved out of Pending updates no row and the decision is refused with nothing written (the token miss rolls the Serializable transaction back and answers 503, like the deadlock victim). The save guard leaves out only `Version` by name, so a draft still cannot change `RecordApproval` (#1445 review B P2-1). The save guard refuses a decision that steps the version |
| No future date in the cash book (FNS-D216, FNS-D217) | A cash expense payment is refused at draft save and again at record with 422 `cash_movement_future_dated` when its date is after the company business day (`FinanceCashMovementDate`); bank payments are unchanged |
| Onaylarım (`finance.recorded-expense-payment.v1`) | `FinanceRecordedExpensePaymentWorkInboxSourceV1` lists pending recorded payments under `finance.expense-payment.approve` (rule `finance.recorded-expense-payment-approval-required`; references payment, bank or cash account, expense item, currency; maker = recorder; the preparer is an excluded decider when different). The Work host approves without a reason and rejects with a required reason and no date (the server's business day). Shell capability `finance.recorded-expense-payment.work-decision` (Finance shell 1.38, registered, ungranted). Known limit: the rejection day is part of the idempotency payload, so a same-key retry on the next business day answers 409, never a second reversal |
| Migration `20261215110653_AddExpensePaymentRecordApproval` | Nullable `RecordApproval` (NULL legacy, 0 awaiting record, 1 pending, 2 approved, 3 rejected), the rejection table, widened status check. Pure DDL up. `Down` refuses with `THROW 52596` while a rejection exists and `THROW 52597` while a record-first payment exists (forward fix) |
| What the database enforces | Approval: `CK_ExpensePayments_Status` (approver ≠ preparer, approver ≠ recorder, on the payment's own columns). Rejection: `UX_ExpensePaymentRejections_Payment` (one per payment), the composite `(CompanyId, PaymentId)` foreign key, and `CK_ExpensePaymentRejections_Shape`'s rejecter ≠ `RecordedBy` — that `RecordedBy` is the rejection row's own copy, not tied to `ExpensePayments.RecordedBy` (that column is nullable for drafts, so it cannot carry the composite key #1441 uses for transfers). The service writes the copy from the payment, refuses a preparer or reviser as rejecter (FNS-D233) and sets `RecordApproval = 3` in the same save as the rejection row; the database does not check those three |

Migration mevcut satırlara dokunmaz. FNS-D225: kural öncesi kaydedilmiş ödemeler onaylı sayılır, Onaylarım'a düşmez, onaylayan
uydurulmaz; ekranda "Kaydedildi (kural öncesi, onaylı sayılır)" görünür. Taslak üzerinde `RecordApproval` değiştirilemez (kayıt katmanı
geçiş koruması, `FinanceDbContext`). Ret karşı kaydının bakiye kontrolü ret gününde sıfır çıkışla sorulur.

Decided after the slice (EK6, EK7):
- FNS-D232: drafts and approved-but-unrecorded expense payments that exist on the migration day (`RecordApproval` NULL) keep the old approve-then-record order (the legacy Onaylarım source `finance.expense-payment.v1` lists only them); only drafts opened after the migration (`RecordApproval = 0`) record first. Nothing is dropped, auto-approved or moved to the new order. Marking old-order rows with `RecordApproval` NULL is the implementation detail (reversible).
- FNS-D233: the rejecter is neither the recorder nor the preparer or a reviser of the draft, as on the approval (FNS-D231).
- FNS-D234: a bank-sourced expense payment rejection writes its bank reversal without bank evidence (no statement line or receipt is required for now); the bank statement matching slice will include these reversals among the movements it matches.
- FNS-D239 (with K36/K36-D): the cash/bank reversal shows under the original payment's number; it has no number series of its own. ERP accounting voucher numbering is a separate Accounting slice.

Not decided (NEEDS-SINAN):
- NEEDS-SINAN: the grant of `finance.expense-payment.approve` (and the other approval permissions); no grant is made here.
