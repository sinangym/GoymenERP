# Accounting module (ACC-1 + ACC-2 domain, ACC-3 persistence, ACC-V0 periods and reads)

Plan #275 §7.6, R4, R6, §13; Ö2, Ö4, Ö5; ADR-002, ADR-009, ADR-011.
- The domain slice (ACC-1) is in memory.
- ACC-3 adds the persistent store in the `accounting` schema.
- ACC-V0 adds the period lifecycle with Ö4 maker≠checker, the authorized HTTP surface for periods and
  for reading journals and queues, and the Ö2 scale check at posting. It is still not possible to
  create, approve or reverse a voucher (ACC-V1), so no user posts a real journal yet.

## Identities

The ledger keeps these keys apart. None of them stands in for another.

| Identity | Key | Repeat answer |
|---|---|---|
| Delivery (inbox) | (consumer, messageId), per company ledger | same content: `DuplicateMessage` plus what the first delivery recorded (its journal, queue entry or pending entry); other content: `accounting_delivery_content_conflict` (ACC-4) |
| Original posting | (company, sourceId, postingPurpose) | `AlreadyPosted` plus the existing original, whatever the message id or rule version |
| Reversal | reversed journal id (at most one reversal per journal) | `AlreadyReversed` plus the existing reversal |
| Correction | **correctionId** (a Guid the producer gives the correction decision) | same correctionId and same corrected journal: `AlreadyPosted` plus the existing correction journal |

About the correction key:
- `correctionId` names one correction decision. It does not name the delivery, the corrected
  journal or the amount.
- A redelivery of the same decision under a new message id posts nothing more.
- A different, legitimate correction of the same journal carries its own `correctionId` and posts.
- Reusing a `correctionId` for a different journal is refused with
  `accounting_correction_identity_conflict`.
- Reusing a `correctionId` with different content is refused with
  `accounting_correction_content_conflict` (ACC-2, SİPARİŞ #283 P3). Content means:
  - the lines, compared as a multiset of (account, debit, credit): line order does not matter,
    but a repeated line does;
  - the transaction, accounting and value dates.
- These are delivery details, not content, so a redelivery may change them:
  - the recording instant;
  - the posting rule version;
  - the journal id a redelivery proposes.
  They do not turn one correction decision into two.
- The key is scoped to the company ledger.

About the original key and content:
- An original is keyed by the business fact, not by its content. A later delivery of the same
  fact answers `AlreadyPosted` with the first journal even when its lines differ, for example
  under a newer posting rule version (R4: no second original).
- A different accounting effect for an already-posted fact is a correction or a reversal, each
  with its own identity.
- This is a deliberate asymmetry with corrections: a correction's content IS the decision, so a
  content mismatch under one `correctionId` is refused.

About identity texts:
- consumer, messageId and postingPurpose are compared ordinally and exactly.
- Leading or trailing whitespace is refused, not trimmed.

About failed postings:
- A failed posting records neither the effect nor the inbox marker. This covers an unbalanced
  journal, a closed period, a company mismatch, and a correction identity or content conflict.
  Neither queue changes either.

## Exception queue and pending valuation

- A missing account mapping goes to the exception queue, never to a guessed account.
- An unknown amount stays pending, never a zero.
- Each queue keeps one entry per (source, purpose). Each entry reflects the LATEST delivery of the
  fact:
  - an exception entry while some line has no mapping;
  - a pending entry while some amount is unknown.
- A delivery with both gaps appears in both queues. Its pending count and rule version are
  refreshed too (ACC-2, CARİ #283 INFO).
- The first message that raised an entry stays recorded.
- A later delivery clears an entry it proves stale:
  - A fully mapped delivery clears the mapping exception.
  - A fully valued delivery clears the pending valuation.
  - A posting clears both.

About re-drive:
- The inbox dedups on the delivery. After the mapping or value is fixed, the fact is posted by a
  new delivery with a new message id. Replaying the same message only returns the recorded
  queue entry.
- A message is immutable (ACC-4, ORG #298 P3-1). The store keeps a SHA-256 hash of each
  delivery's canonical content (`Deliveries.RequestHash`). The same (consumer, message id) with
  other content is refused with `accounting_delivery_content_conflict` and stores nothing; it is
  never silently given the first answer. Content means:
  - receive: source id, purpose, rule version, currency, the business dates, and the proposed
    lines (mapping key, account, side, amount) as a multiset;
  - reverse: the reversed journal and the business dates;
  - correct: the correction id, the corrected journal, rule version, business dates and lines
    as a multiset.
  - Not content: the journal id a delivery proposes and the recording instant, which a
    redelivery may change. Amounts compare by value, so 100 and 100.00 are the same.
  - The hash is required (`NOT NULL`, exactly 64 characters): there is no delivery without one,
    so no replay escapes the content check.
- The re-drive producer (who re-sends and when) is not decided in this slice. It belongs to the
  integration or outbox work.

## Dates and period

- Transaction, accounting and value dates are separate. The accounting date decides the period.
- The recording instant must be UTC. Unset dates are refused.
- **Opening is maker≠checker (Ö4, #66 5722637822: "dönem açma … hazırlayandan farklı tek yetkili
  onayında").** A period is born `Proposed` by its preparer (`AccountingPeriod.Propose`); it covers its
  dates but takes no posting (`accounting_period_not_open`). `Approve(approver, at)` by ONE other
  authorised person opens it; the preparer's own approval is refused (`accounting_period_self_approval`),
  and so is a second approval (`accounting_period_not_proposed`). There is no other way to an open period.
- `Close(closedByUserId, closedAtUtc)` closes an OPEN period and records who and when (Ö5: one authorised
  act; Ö4 does not list closing, so no second person). A proposal cannot be closed; a second close is
  refused with `accounting_period_already_closed`.
- Checking the authority to propose, approve or close belongs to the caller (the HTTP surface below).
- **Not modelled, by decision:** reopening (an approval workflow of its own), and withdrawing or
  rejecting an unapproved proposal. Ö4 names only the approval; the withdraw/reject question is
  NEEDS-BUSINESS #66 5742097485. Until it is answered, a wrong proposal keeps its dates.
- The period store refuses a period that overlaps another period of the company, whatever its status.
- **Answered for Finance (Sinan's K1, #66 5748258299, closing 5745134466):** a definitive manual bank receipt's
  period follows its transaction date `occurredOn`. Accounting does NOT hold that mapping: `IAccountingPeriodStatusPortV1`
  answers only "the period covering this date is open / not open / absent", and never learns which of a caller's dates
  was handed to it. The mapping is one host class, so no other accounting source inherits it. Accounting's own
  journals keep carrying their explicit accounting date; nothing here picks a date for another module.
- **Ö2 rule for the first HTTP amount input (FIN-T05 / ACC-V1):** the amount TEXT is validated lexically
  (Settings' `ExactPositiveDecimalV1`) before it is converted, because a `decimal` parse rounds past about
  28 significant digits. Today no Accounting route takes an amount; journal amounts arrive in-process as
  `decimal`, so the producing module owns that check.

## dependency_wait

**Amount scale (Ö2) — done in ACC-V0.** The journal still compares debit and credit exactly; the scale
is never hard-coded. Posting (receive and correct) checks every known amount against the company's
approved Settings money profile for the journal currency on its accounting date, under Accounting's own
operation key `accounting.journal-amount.v1` (`AccountingAmountScaleVerifier`):
- excess digits are refused (`accounting_amount_scale_exceeded`), never rounded; trailing zeros are not
  precision; nothing of the delivery is stored;
- a Settings refusal keeps Settings' own code (fail-closed): without the operation key on the approved
  profile, or for a company without an approved source, every posting is refused;
- a replayed delivery answers before the check, and an unknown amount (pending) is not checked.
The operation key on the GDC/TRY profile is a central Settings change (CARİ), with Ö2 as its source.

**Chart of accounts and mappings (T22).**
- An account is still an opaque (company, id) identity with no foreign key, because no chart
  exists yet.
- A missing mapping stays an exception-queue entry; nothing is posted to a guessed account.

**Not here.**
- Voucher create / approve / reverse (ACC-V1): waits on NEEDS-BUSINESS 5740501573 (chart of accounts),
  5740501655 (voucher approval) and OPEN-009.
- Posting rules, FX, OPEN-009 permissions.

## ACC-V0: periods over HTTP, journal and queue reads

`AccountingApiService` (Application) and `AccountingEndpoints` (API; the host mapping is central):

| Operation | Permission (narrow, none granted) | Notes |
|---|---|---|
| `GET /api/v1/accounting/periods`, `GET …/periods/{id}` | `accounting.periods.read` | newest first; `isOwnProposal` per caller |
| `POST /api/v1/accounting/periods` | `accounting.periods.propose` | `{periodId, startsOn, endsOn}` → 201 Proposed |
| `POST …/periods/{id}/approval` | `accounting.periods.approve` | `{expectedVersion}`; the preparer gets 403 whatever they hold (Ö4) |
| `POST …/periods/{id}/close` | `accounting.periods.close` | `{expectedVersion}`; one authorised act (Ö5) |
| `GET /api/v1/accounting/journals`, `GET …/journals/{id}` | `accounting.journals.read` | M-04 read-only: source link, lines, balanced totals |
| `GET /api/v1/accounting/posting-queues` | `accounting.posting-queues.read` | M-01 read-only: missing mappings and pending amounts |

- Each read is its own name (Sinan's persona rule, #66 5738113623 §4): a period reader reads no journal,
  a journal reader no queue.
- **ADR-011:** each command is one attempt per (company, command, SHA-256 of the key), in
  `accounting.Commands`. The same key, request and actor answers the stored result with
  `Idempotency-Replayed` and `Idempotency-Original-Correlation-Id`; another request or actor is 409
  `idempotency_conflict`. A success is recorded in the same save as the period change and its audit
  event; an unknown period (404) and a stale version (409 `accounting_version_conflict`) are recorded as
  the key's terminal answers; two attempts racing on one key leave one record and the loser answers from it
  (real SQL: the same approval sent twice at once is one approval and one replay).
- **§7, decided for Accounting (SİPARİŞ #354 P3-2): the 422 state refusals are NOT terminal.** A proposal
  that is no longer proposed, a period that is not open or already closed, an invalid period and an overlap
  (409) answer this attempt only; nothing is recorded under the key, so the same key retried after the state
  is corrected is measured again. Only a success, an unknown period (404) and a stale version (409
  `accounting_version_conflict`) are the key's answer for good: those are facts of the request itself, the
  others facts of a state that can change. ADR-011 §7 leaves this choice to each module; this is Accounting's.
- **#276:** the permission is measured fresh before any stored answer is read, and AGAIN after that lookup,
  right before the one write (the store reads the period and saves in that call; Manufacturing's `FenceAsync`
  shape, SİPARİŞ #354 P3-1). A grant lost in between stores nothing (`AccountingApiFenceTests`). Only a
  company-wide grant writes, and its role codes go into the audit envelope. The approval's audit event carries
  the O4 context (who prepared, who approved).
- **403 shape:** a denial by this service (a missing or site-scoped grant, the Ö4 preparer) is 403 with
  `code: "forbidden"` (the Finance bank-account precedent); the platform's own policy 403 before the handler
  stays code-less. Both are the same refusal to the client, and neither discloses anything.
- Company: only the server-resolved context; another company's period or journal is a code-less 404.
- Migration `AddPeriodApproval`: the preparer and approval facts (`CK_Periods_Status` holds approver ≠
  preparer in the schema too) and `Commands`. Up fails visibly on a table that already holds a period
  (no environment does: Accounting was never host-wired). Down refuses with `THROW 51048` (Accounting's
  module number) while any period or command record exists: a forward fix.

## Persistence (ACC-3)

`GoymenERP.Modules.Accounting.Infrastructure`: `AccountingDbContext`, the `InitialAccounting`
migration and `AccountingStore`.

`GoymenERP.Modules.Accounting.Application`: the store contracts (`IAccountingPeriodStore`,
`IAccountingPostingStore`) and the store codes.

**Tables** (all tenant rows, filtered by the server-resolved company and write-guarded):

| Table | Key | Notes |
|---|---|---|
| `PeriodCalendars` | CompanyId | Version bumped by every period opening, so overlapping openings cannot both commit |
| `Periods` | Id, AK (CompanyId, Id) | Only the close trace and the version change; posting and close both bump the version |
| `Journals` | Id, AK (CompanyId, Id) | Append-only; FK to the period and to the linked journal by (company, id) |
| `JournalLines` | (CompanyId, JournalId, LineNumber) | Append-only; one positive side per line (check constraint) |
| `Deliveries` | **(CompanyId, Consumer, MessageId)** | R4 inbox; keeps the first answer and the content hash for replay |
| `PostingExceptions` | (CompanyId, SourceId, PostingPurpose) | Open or resolved; never deleted |
| `PendingValuations` | (CompanyId, SourceId, PostingPurpose) | Open or resolved; never deleted |

**Persistent identities** (unique, company-scoped, held under a race):
- `UX_Journals_Original`: (company, source, purpose) where Kind = original.
- `UX_Journals_Reversal`: (company, linked journal) where Kind = reversal.
- `UX_Journals_Correction`: (company, correction id).
- `PK_Deliveries`: (company, consumer, message id).

**How a write works:**
- One call is one save. The journal and its lines, the queue entries, the delivery, the period
  version and the audit events commit together or not at all.
- The store rebuilds only the stored facts the request needs (`SourcePostingLedger.FromStored`,
  `Journal.Restore`, `AccountingPeriod.Restore`) and lets the domain decide. The outcomes are
  the domain's.

**Races:**
- A writer that loses a unique identity or a version race gets
  `accounting_concurrent_change`, and nothing of it is stored.
- Retrying the same request answers from what the winner stored, for example `AlreadyPosted`.
- Two overlapping period openings racing each other, with or without a calendar row yet: one
  commits, the other gets `accounting_concurrent_change`, and its retry gets
  `accounting_period_overlap` (ACC-4 SQL evidence).

**Period guard (Ö5):**
- Posting only into an open period that covers the accounting date.
- Every posting bumps its period's version, and so does the close. A close racing a posting
  cannot both commit.
- Trade-off: postings into the same period also serialise on this version. The loser gets
  `accounting_concurrent_change` and retries.

**Identity texts:**
- posting purpose, consumer and message id use `Latin1_General_100_BIN2`.
- SQL Server's `=` ignores trailing spaces even under a binary collation. The store therefore
  refuses non-canonical text (surrounding whitespace) BEFORE any lookup, so "m-1 " can never be
  answered as the replay of "m-1".

**Amounts:**
- Stored as `decimal(38,18)`. That is a storage limit, not a money policy.
- A value that does not fit is refused with `accounting_value_does_not_fit`, never rounded.

**Audit (ADR-009):**
- One audit event per stored business effect: period opened or closed, journal posted,
  exception queued, updated or resolved, pending valuation queued, updated or resolved.
- A replayed message and a delivery that only answers `AlreadyPosted` or `AlreadyReversed`
  store their delivery record and no audit event.

**Central, not in this module (CARİ):**
- the reviewed-inventory registration of this DbContext and its migrate / ensure-created branch;
- the module dependency allowlist entry Accounting.Infrastructure → Audit.Infrastructure
  (ADR-009);
- the integration-test project reference;
- the SQL verifier's broad counts.

## B-04a: posting account mapping catalog (backend only)

Sinan #66 6707619685: invoice finalization makes a DRAFT voucher whose accounts are mapped in Settings
("Ayarlar") per product type, never hard-coded. This slice stores that mapping in Accounting; the Ayarlar
screen and the voucher draft (B-04b) come later. #66 6707864938 says how a company fills it (150/153 by the
purchase line purpose, service purchase → `expense`, scrap sale → `revenue` with `ItemType=Scrap`, 601 by
`IsExport`, 391/191 optionally per `VatRateCode`). Those are data rows of a version, not code.

- **Version**: (CompanyId, MappingVersion), `EffectiveFrom` (business date), Prepared (1) → Active (2) →
  Superseded (3). Rows are immutable. Each row has a purpose (`sales-invoice` | `purchase-invoice`) and a key
  (`receivable`, `revenue`, `vat-output`, `withholding-receivable` — its account is open, NEEDS-SINAN #66 6707860683 | `payable`, `inventory`, `vat-input`, `withholding-payable`,
  `expense`). It may also name optional selectors (`ItemType`, `LinePurpose`, `IsExport`, `VatRateCode`, the
  last only on a VAT key) and an `AccountId` that must be in the ACTIVE approved account plan (its code is
  frozen on the row).
- **Resolution** (`IAccountingPostingAccountMappingResolverV1`, active version only): the matching row with
  the most named selectors wins. Equally specific matches are `Ambiguous` and no match is `Unmapped`; neither
  falls back to an account. A date before `EffectiveFrom`, a missing active version or plan, or an account
  no longer in the active plan is `Unavailable`.
- **Commands**: `POST /api/v1/accounting/posting-account-mappings` (prepare, `expectedLatestMappingVersion`),
  `POST …/{mappingVersion}/activation` (`expectedVersion`, `expectedActiveMappingVersion`; the preparer is
  refused, 403 `accounting_posting_mapping_self_activation`, recorded), `GET …/active`,
  `GET …/{mappingVersion}`. Permissions `accounting.posting-mappings.read|prepare|activate` are registered,
  not granted.
- **Database**: `PostingAccountMappingVersions` (filtered unique `UX_PostingAccountMappingVersions_Active`
  = one active version per company; `CK_…_MakerChecker`) and `PostingAccountMappingRows` (unfiltered unique
  selector index: NULL selectors compare equal; key-per-purpose and VAT-rate checks).
- **Migration** `20261107140038_AddPostingAccountMappings`: Down refuses with **THROW 51212** while any mapping
  version exists (forward fix); an empty store rolls back freely.

### Not decided yet (B-04a, `OPEN-*` — behaviour is NOT chosen here)

- **`EffectiveFrom` semantics (OPEN-*)**: a future-dated `EffectiveFrom` makes every date `Unavailable` as soon as it
  supersedes the previous version (there is no per-date version history); a past-dated `EffectiveFrom` silently
  re-resolves past invoices against the new version. No fallback to the superseded version and no date-range
  history exists; the business rule is open and nothing here picks it.
- **Resolver granularity (B-04b)**: the resolver port answers one question per call and loads the account plan on
  every call. Lines of the same voucher draft can resolve from different versions if a version is activated in the
  middle. Batch / version-pinned resolution is B-04b's job, not part of this slice.
- **Known, not a defect here**: an export scrap sale resolves
  `Ambiguous` until a business rule names the winner; the resolver never guesses.

## B-04b: source document acceptance port (backend only, no HTTP)

Sinan #66 6707619685 and the 7 Kasım kararı (KLN-D6…D19, SAT-D208/D223/D226): a FINALISED sales invoice becomes ONE
DRAFT voucher in Accounting's own tables. The port is `IAccountingSourceDocumentAdmissionPortV1`
(`Application/Contracts`); Accounting writes only `SourceDocumentAdmissions`, `SourceDocumentVoucherDrafts` and
`SourceDocumentVoucherDraftLines`, never the producer's tables. No permission is registered and no grant is made.

- **Call (Sales host adapter, AFTER the finalisation commit)**:

  ```csharp
  var answer = await port.AdmitAsync(new AccountingSourceDocumentAdmissionRequestV1(
      CompanyId: companyId, ActorId: actorId, CorrelationId: correlationId, CausationId: null,
      IdempotencyKey: AccountingSourceDocumentKindsV1.SalesInvoiceKey(invoiceId, finalizedVersion),
      DocumentKind: AccountingSourceDocumentKindsV1.SalesInvoice, SourceDocumentId: sourceDocumentId,
      InvoiceId: invoiceId, FinalizedVersion: finalizedVersion, SourceActorId: finalizedByUserId,
      PartyId: partyId, CurrencyId: currencyId, ExchangeRate: null /* TL; else the single fixed rate text */,
      DocumentDate: invoiceDate, DueDate: dueDate,
      DocumentTotals: new("1200", "240", "0", "1440"), FunctionalTotals: new("1200", "240", "0", "1440"),
      Lines: lines /* functional-currency net/VAT/withholding per line, VatRateCode per group */), ct);
  ```

  Key: `sales-invoice-accounting:{invoiceId:D}:{finalizedVersion}`. The same key with other content is refused
  (`idempotency_conflict`), never replayed.
- **Answers**: `Admitted` (voucher draft id; a replay says `IsReplay`) · `Refused` + reason ≤ 64 chars +
  `Retryable` · `Unavailable` (no authority measurement, failed read, lost race: nothing is known; re-drive the same
  key). A missing producer port or `Unavailable` leaves the invoice "waiting for Accounting", re-drivable.
- **Fail-closed mapping ("eşleme bekliyor")**: a missing, inactive, not-yet-effective or ambiguous account mapping
  is a retryable `Refused` (`mapping_pending` | `mapping_ambiguous`), recorded as a `Waiting` row (the attempt is
  counted); the same key is admitted once Accounting has configured the mapping. No account is guessed.
- **Content refusals** (`totals_mismatch`, `withholding_exceeds_vat`, `amount_invalid`, `exchange_rate_invalid`,
  `line_invalid`, `document_invalid`, `voucher_unbalanced`, `mapping_query_invalid`) are recorded terminal refusals
  and replay for the key. Malformed identity (`request_invalid`, `document_kind_unsupported`,
  `idempotency_key_invalid`) is refused unrecorded.
- **Voucher** (no recomputation, no threshold; Accounting uses the producer's amounts): debit `receivable` =
  net + VAT − withholding; credit `revenue` per invoice line = net; credit `vat-output` per `VatRateCode` group =
  Σ(VAT − withholding). Zero lines are skipped and the voucher must balance. The 12.000 TL tevkifat threshold is
  the producer's configuration. `PeriodId` is stamped only if an Open period covers the date, else null
  ("dönem bekliyor"); the draft is never refused for a closed or missing period (KLN-D15).
- **Authority** is host-injected (`IAccountingSourceDocumentAdmissionAuthorityV1`, the Finance pattern); the default is
  `UnavailableAccountingSourceDocumentAdmissionAuthorityV1`, so an unwired host answers `Unavailable`.
- **Database**: the admission row is the attempt record and the terminal refusal record
  (`UX_SourceDocumentAdmissions_Key` / `_Document` unique per company; draft and lines immutable).
- **Migration** `20261108222146_AddSourceDocumentAdmissions`: Down refuses with **THROW 51240** while any admission
  or draft exists (forward fix). 51234 is taken by an open PR.

### Not decided yet (B-04b)

- NEEDS-SINAN: the sales-side withholding counter-account (#66 6707860683): no withholding line is written.
- NEEDS-SINAN: the reversing voucher's period and the FX-difference accounting; cancel/return
  (`sales-invoice-cancel:…`, KLN-D16) and the purchase kind are not in V1 (`document_kind_unsupported`).
- NEEDS-SINAN: which permission measures this port, and the host adapter (Sales/host lane).
- NEEDS-SINAN: "dönem bekliyor" is a null `PeriodId` in V1; whether it should be a stored queue flag is open.

## FIN-S13: invoice journal inbox consumer (B-04, backend only)

- `Application/Inbox/AccountingSalesInvoiceFinalizedInboxConsumer` reads `sales.invoice.finalized.v1` from the Work inbox
  (consumer `accounting.invoice-journal`, source `sales`) and offers ONE admission per finalised invoice version to the
  B-04b port. The key is `SalesInvoiceKey(invoiceId, version)`; a second delivery replays, no second voucher.
- The company is the envelope's, the ambient scope's and the payload's at once; any disagreement is poison.
- Amounts are the producer's frozen values as exact text (never recomputed or rounded). A foreign-currency invoice uses
  the TL line amounts at its own rate; a TL invoice has no rate and no functional fields.
- The voucher date is the official invoice date (KLN-D8) and the source actor is the finalising user (KLN-D10/D17). The
  SAT-S1 payload carries neither yet: `invoiceDate` and `finalizedBy` are requested from Sales as appended keys, and an
  event without them is poison (`invoice_date_missing`, `finalized_by_missing`). `businessDate` is not used.
- The VAT-rate group is the line's VAT percent text. `IsExport` and `LinePurpose` stay null: `ExportRegistered`
  (ihraç kayıtlı) is not an export sale and the event has no scenario field (KLN-D18).
- `DueDate` is null (the instalment plan is not mapped in V1).
- Unavailable, a waiting mapping and a missing authority are retried; a content refusal or an identity conflict is
  poison with the port's reason code.
- Host (`GoymenERP.Api/AccountingRuntime/AccountingInvoiceJournalHost`): registers the consumer and replaces the module's
  fail-closed authority with one that allows only the consumer's caller for a sales invoice, and only while
  `Accounting:InvoiceJournal:InboxAdmissionEnabled` is true (default false: same behaviour as before). No permission,
  role or grant is added.
- The consumer is not registered with the dispatcher: Sales does not register its outbox as a Work source yet.

### Not decided yet (FIN-S13)

- NEEDS-SINAN: which permission or policy measures the system (inbox) admission; turning the switch on is a human gate.
- NEEDS-SINAN: the source of the official invoice date (KLN-D8) in the Sales event.
- NEEDS-SINAN: the export-sale scenario field for the revenue selector (KLN-D18).
- The purchase side (`purchasing.invoice.finalized.v1`, 320) has no event and no admission kind yet; not consumed.

## Rule codes and read-only views (ACC-2)

- Every rule refusal is an `AccountingDomainException` with an `AccountingErrorCodes` code, and
  the tests assert the code.
- A null argument or a null line is an `ArgumentException`: a caller error, not a rule. A posting
  request with a null source, dates or lines is refused this way before the company check, in
  the domain and in the store (ACC-4).
- `accounting_journal_already_reversed` was never raised and is removed. A repeated reversal
  answers the `AlreadyReversed` outcome.
- These views are read-only wrappers, and a cast cannot reach the stored data:
  - `Journal.Lines`;
  - `PostingException.MissingMappingKeys`;
  - the ledger's `Journals`, `OpenExceptions` and `PendingValuations`.
  Tests pin this.

## Validation

- `tests/GoymenERP.Accounting.UnitTests` holds synthetic unit and persistence-model tests: the
  schema, filters and write guard without a database, and the snapshot matching the model.
- `tests/GoymenERP.Api.IntegrationTests/AccountingSqlServerRelationalAcceptanceTests.cs` holds the
  real SQL Server evidence: durability, replay, company isolation, the unique indexes without the
  store, a one-original race, a close-versus-posting race, racing period proposals, a same-id
  different-content refusal for every operation (ACC-4) and rollback. Its ledger cases use a SYNTHETIC
  scale-2 money profile (they are about the ledger, not the Settings source).
- `tests/GoymenERP.Api.IntegrationTests/AccountingApiSqlServerRelationalAcceptanceTests.cs` (ACC-V0) is the
  real host over HTTP: Ö4/Ö5, every ADR-011 answer, isolation, the narrow reads, and the Ö2 check against
  Settings' REAL approved GDC/TRY profile. It is API and SQL evidence, not browser evidence.

## FIN-S16: M-05 Hesap Planı (read-only)

`KALAN_MODULLER_HAZIRLIK_PLANI_v1.md` M-05 / finding F-027: the company's ACTIVE approved account plan, shown in the
shell at `/muhasebe/hesap-plani` (screen `M-05`, capability `accounting.account-plan`).

- **Read**: `GET /api/v1/accounting/account-plan` (`AccountPlanReadServiceV1`) returns the active approved source
  catalog package's provenance (package id, catalog version, account plan source version, accounts SHA-256,
  activation time, account count) and every account exactly as the approved mirror names it (id, code, name),
  ordered by code (ordinal). No active catalog is a 200 with `source: null` and no accounts. The activator is not
  released, and no classification, hierarchy or fallback is derived.
- **Permission**: its own narrow read name `accounting.account-plan.read` (persona rule #66 5738113623 §4) —
  registered, company-wide, not Critical, **granted to no role** (which persona reads it is a human grant decision).
  Fresh authority is measured before and after the store read, as for the other Accounting reads.
- **Shell**: Accounting provider 1.4 declares the route **staged** (`ImplementationAvailable = false`) until a
  browser walk accepts it (the staged-then-flip order).
- **Not in this slice**: the M-05 "Boyutlar" (cost centre / project dimensions) have no backend or decision, and the
  plan is not edited here (the approved source catalog is the only way a plan becomes active).

## SAT-D422 / SAT-D423: finalized invoice-line classification and COGS correction

- The existing journal reversal proposer prepares an explicit line classification/account choice; a different existing
  reversal approver approves it. The accountant selects the actual open period and dates (FNS-D112). No permission,
  role, grant, account or current-date default is introduced. The Product card's current classification is reference data.
- The actual Sales owner supplies immutable finalized invoice identities and a private commercial fingerprint. The
  public official-number selector and history expose document/line references without commercial prices or proof JSON.
  The invoice, its quantities, taxes, stock and original journal remain unchanged.
- An actual posted COGS component must bind `SourceId = InvoiceId` and purpose
  `sales-invoice-line-cogs:<invoiceLineId>:<finalizedVersion>` with its exact two lines and amount. An aggregate invoice
  journal is not divided. A missing component is distinct from unreadable evidence. Where a component exists, two
  balanced linked correction journals retain its exact amount; classification-only approval adds no journal.
- Immutable proposals, approved line revisions, the command result and Audit-owner append share one owned Serializable
  transaction. Company/actor/fresh authority, expected line version, source/plan version, maker-checker and open-period
  fences are rechecked. Failed saves roll back; borrowed/ambient transactions and caller-owned pending state are refused
  before cleanup. Historical choices are never updated or deleted.
- `AddInvoiceLineCogsCorrections` creates only the two history tables and their keys/checks. Down's first operation
  refuses with **THROW 51987** while either table contains history; an empty store can be rolled back. Use a forward fix
  when history exists. No seed/backfill, database apply or production activation is part of this change.
- The initial Sales SMM recognition trigger is still a human decision (#1189 / 6943887681). This correction does not
  choose it or claim that an initial producer exists. The whole STK-SC36-a owner chain remains incomplete until that
  producer and its immutable shipment-cost trace are bound. Source tests/builds are separate from runtime acceptance.

## FIN-S14 / B-28: received Expense and same-currency Transfer sources

- The Finance owner emits `finance.expense-payment.recorded.v1` or `finance.cash-transfer.recorded.v1` only at its
  existing final command, in the same transaction as the actual movement and audit. The consumer retains that
  immutable company/source/version, currency, amount, money-profile and JSON proof once in `FinanceJournalSources`.
  Receipt does not create a journal or a draft. Identity/payload conflicts are permanent failures; replay is read-only.
- The existing Accounting journal-read permission controls `GET /api/v1/accounting/finance-journal-sources`, with
  fresh actor/company/authority checks. `Received`, `BindingUnavailable` and `BindingAvailable` are distinct from
  journal preparation/posting. The binding is read from the actual approved Accounting source package; no account
  or debit/credit mapping is supplied by a fallback.
- The existing normal-journal create screen selects these received sources. The real Finance owner is read again
  under its read permission when preparing. Its exact amount joins the preparation fingerprint, and the server
  requires total debit and total credit each to equal that amount in the source currency. A balanced draft for a
  different total is rejected. Existing open-period, different-approver, idempotency and journal-posting checks apply.
- FNS-D25 bank fees and paid loan interest remain the single Expense source with its mandatory description. No
  classification is inferred from that text. FX differences (FNS-D63) and unresolved credit-account mappings (TK-30)
  are not assigned invented rules by this path. Dispatcher activation and historical event backfill are not included.
- `AddFinanceJournalSources` adds only this source queue. Down refuses with **THROW 51989** while any received
  source exists; an empty queue may roll back. Use a forward fix to retain financial provenance. Database apply and
  runtime SQL/browser/CI acceptance remain separate from source generation and compilation.

### FIN-S14: actual exchange carrying value and exact journal components

- `finance.cash-exchange.recorded.v1` and `finance.cash-exchange.book-value-approved.v1` enter the same immutable
  company-filtered inbox queue. Receipt alone creates neither a draft nor a financial movement. The approved source
  carries Finance's documented carrying TL value, separate preparer/approver and original transfer/document proof.
- Preparation re-reads that real approved Finance source and the approved Accounting binding. The fixed posting
  purpose is `finance.cash-exchange`; mapping keys are `cash-exchange.target-receipt` (Debit),
  `cash-exchange.source-carrying` (Credit), and only the actual difference's `cash-exchange.realized-gain` (Credit)
  or `cash-exchange.realized-loss` (Debit). Accounts are supplied solely by the approved mapping package. Missing
  mappings remain unavailable. No TCMB reference amount is treated as a carrying or settlement amount.
- For an actual TRY target, the received amount comes from the immutable transfer's `TargetMoney`. Both source
  totals and individual mapping/side/amount components are exact backend constraints: a balanced but redistributed
  draft is refused. The existing normal draft/open-period/posting flow is reused; its permission rules are unchanged.
  Finance's carrying-value approval still requires different people. Credit-specific approval policy is separate.
- A foreign-currency target remains `TargetBookValueUnavailable` until the separately documented and approved
  target TL proof is implemented. The subsequent human decision authorizes that source, not inference from a quote.
- EF-generated `20261117213704_AllowCashExchangeJournalSources` only widens the source-kind constraint. Down first
  refuses with **THROW 51810** while either new source kind exists; empty or old-only queues can roll back. The SQL
  guard awaits K3 review. No database apply, automatic dispatch, grant or runtime acceptance is implied.

## FIN-S13 / B-04: source voucher approval and cancellation ordering

- Finalized Sales/Purchasing sources retain their real official invoice number when supplied; legacy sources keep a
  missing number explicit. Additive purchase ExpenseTypeId metadata selects the existing expense mapping only for
  an explicit Expense line. Missing approved mapping remains waiting; no physical inventory effect is introduced.
- `GET /api/v1/accounting/source-vouchers` uses the existing journal-read authority. The existing normal-journal
  approval authority posts a frozen source voucher at its actual invoice date and requires a different actor from
  the source invoice finalizer (KLN-D8/D10/D15/D17). Missing/closed invoice periods remain waiting; no alternative
  date or period is selected. Posting, state/version, audit and command completion commit in one Serializable transaction.
- The Sales cancellation consumer retains the original admission/invoice/finalized-version identity. An unapproved
  voucher is cancelled without deleting its lines or creating a reversal. A cancellation received before finalization
  prevents that later delivery from creating a voucher. The cancellation identity range is held through admission
  and approval. A posted journal remains unchanged and exposes `CancellationReversalPending`: its reversal period/date
  question is still pending, not inferred from the line-classification correction workflow.
- The list/approval screen selects actual source rows, displays frozen account/amount/date facts, and retains the same
  command identity after an unknown outcome. It never calculates tax, balances, FX or journal amounts in the browser.
  Central endpoint/Work/screen composition remains a separate integration step; dispatcher activation is not included.
- EF-generated `20261117123611_AddSourceVoucherLifecycle` adds the cancellation receipt and nullable official-number/
  approval facts with company-scoped journal/period references. Up is DDL only. Down's first SQL operation refuses
  with **THROW 51938** while cancellation, approval or official-number facts exist; an untouched legacy draft may
  roll back. No history is backfilled, erased or applied to a database by this checkpoint.

## FIN-S17: close with carry and approved reopening (FNS-D42)

Closing requires the immediately following recorded period to be open. Accounting retains the exact closure,
period version and Finance carry source proof; Finance creates its own immutable boundary voucher in the same
Serializable transaction. No period is created or opened automatically and no money movement is copied.
Reopening uses the existing period proposal and approval authorities with different actors, keeps the original
closure history, and reverses the Finance carry atomically. Fresh company/actor/authority checks surround owner
calls and the final commit. Central registration of the real carry bridge remains required.

EF-generated `20261117154311_AddPeriodClosureCarryAndReopening` adds company-scoped closure and reopening
history with same-company restricted foreign keys and version/approval constraints. Up is DDL only; Down first
refuses with **THROW 51920** while either history exists. Empty new stores may roll back. Real SQL, browser and
runtime acceptance are separate from source compilation. Dependent later closed carry chains remain unavailable
pending the explicit decision; this checkpoint does not choose automatic cascading reopening.

## SAT-D419/D420: explicit COGS account mapping

The existing versioned posting-account mapping catalog accepts `cost-of-goods-sold` with only the explicit
Product COGS keys `trade-goods` and `manufactured`. Item type, line purpose, export and VAT selectors are not
COGS classifications. The existing read/prepare/activate authorities and different-person activation remain.
The workspace exposes the actual active approved plan and offers its exact 621/620 accounts as choices;
missing accounts remain missing. No account, mapping version, role or grant is seeded or activated.
The owner resolver returns Product/classification and mapping versions for a caller to freeze with a proposal.
Its availability alone is not a posted SMM journal or proof that every consuming workflow has been connected.

EF-generated `20261117171929_WidenPostingMappingsToCogs` widens only the existing mapping-key constraint.
Up is pure DDL. Down first refuses with **THROW 51929** while any COGS mapping row (prepared, active or
historical) exists; old-purpose-only data may roll back. No old rows are rewritten or removed.

## STK-SC36-a/b / FIN-S13: actual shipment cost and late invoice residual proposals

The `accounting.inventory-cost-proposals` inbox consumes the existing finalized Sales invoice and Inventory's
committed late-purchase-cost-difference events. Sales components require the actual Logistics whole-dispatch-line
proof and Inventory's original physical TL stamp; commercial invoice kg never scales a physical cost. The physical
order revision and commercial price revision are deliberately distinct. Missing original stamps are not replaced by
today's average, zero, USD or a later manufacturing generation. Late purchase components preserve each signed
Product/location residual and the owner's exact absorption proof, including opposite residuals whose total is zero.

Sources and every proposal version are immutable. A human selects an open period/date and an actual approved-plan
counter account; the SMM account is the approved invoice-line override or the existing explicit Product-class mapping.
Classification, Product/mapping version, account-plan evidence and money-profile identity/version/scale are frozen
at preparation and revalidated on approval. A different authorized actor approves the existing Accounting posting.
The first Sales posting uses `InvoiceLineCogsPostingTraceV1`, so the existing later line-classification correction
can identify its exact two-line component. Actual cancellation blocks pending posting and later classification
changes; a posted component uses the existing selected-period reversal proposal/approval workflow.

EF-generated `20261117175214_AddInventoryCostProposals` adds two company-scoped tables. SQL triggers reject update
or deletion of source/history with **51931/51932**. Down first rejects any source/history with **51930**; empty stores
may roll back. No data backfill, database application, automatic journal approval, dispatch activation or grant occurs.
The SQL guards require K3 review and are not silently added to architecture allowlists.

The source currently preserves an exact amount and refuses an amount not representable by the actual money profile;
rounding/remainder policy is not invented. A shipment originally stamped Unavailable and subsequently included in a
generic manufacturing consumed-cost proposal still lacks a proved invoice-line economic lineage. That case remains
explicitly unavailable/partial: neither a second initial SMM nor fabricated manufacturing identifiers are introduced.
Runtime unit/SQL/Vitest/browser acceptance and central registry/pin integration are distinct from source compilation.

### Existing posted manufacturing money: immutable invoice attribution

The source now handles an originally Unavailable shipment after its real manufacturing consumed-cost journal is
approved. Each output keeps its own signed amount, exact physical root kg, actual money profile and original
journal accounts. The approved attribution rule rounds those physical shares and allocates residue by largest kg,
then earliest proved recording time; an exhausted share continues at zero to the next priority. Exact minor-unit
integer sums preserve the total even at decimal limits. An unproved tie or incomplete historic source chain refuses
attribution. A rounded-zero reversal is never evidence of an original recognition.

Manufacturing approval appends the output and physical-share evidence in the same Accounting transaction as the
journal. A delayed Sales source resolves its actual finalized claim and those posted components on retry. It becomes
`AlreadyAccounted`, atomically claims the physical source, and cannot prepare or approve another initial journal.
SAT-D422 corrections use the proved partial amount and actual posted accounts; the original aggregate journal is
unchanged. Different outputs sharing one movement retain distinct source shares. Whole-line claims still prevent
a second initial economic posting. The real Inventory lineage reader must be registered by the host; no user
impersonation, invented generation, current-average fallback or new permission is used.

EF-generated `20261117190022_AddPostedManufacturingCostAttribution` adds three company-scoped append-only tables,
their proof constraints and indexes. Down refuses retained evidence with **51800**; update/delete triggers use
**51801/51802**. No database application or historical backfill occurred. These migration SQL sources await K3 review;
they were not added to guard allowlists. SQL fact sources cover actual posting/retry, partial correction, rollback,
tenant/transaction boundaries, zero-share recognition and incomplete historic chains. Source compilation is not
runtime acceptance.

This remains PARTIAL: proved return/net-share handling, mixed original-known and attributed components, and later
manufacturing deltas on an originally known first posting need their remaining owner integration. Legacy evidence
that cannot be proved remains unavailable. Attributed cancellation stays explicit pending its authority decision.
The attribution rule does not decide the separate first-recognition or ordinary initial-SMM rounding questions.

The return follow-up now carries actual return IDs, movement/issue linkage, physical kg and recorded timestamps from
the immutable Inventory history. Exact `(gross - proved returns) * root share` must equal the captured net root kg;
gross original shipment kg is never overwritten. Partial returns and fully returned zero shares participate in the
existing posted source evidence without new stock/journal effects. A completely returned output can retain zero
evidence when another output supplies the actual nonzero aggregate journal. Missing legacy return lists remain
unavailable. A wholly zero source with no actual journal is not assigned a fabricated journal identity. The remaining
mixed-component and later-delta integration above is still pending.

Inventory cost component rounding follows the explicit Q11 answer (#1189 / 6958102286 (GOV-D16)): one exact component total is
rounded once using the actual company Accounting money profile. The preparation freezes the exact ratio, profile
identity/version/scale, posted amount and signed residue (`exact = posted + residue`). Approval revalidates that
proof and the current profile. General manual-journal scale rules are unchanged; residue writes neither another
journal nor a physical stock effect. A nonzero exact amount rounded to zero still requires a different approver;
`RoundedNoCost` retains the approved proof without fabricating a zero journal.

First purchase recognition is keyed by `purchase-first-line/{invoiceLineId}`, separate from later product/location
differences. It aggregates all actual receipt/root/location proofs for the invoice line; `LocationId` is null, not
an invented representative position. The older `purchase-first/{acceptanceId}/{invoiceLineId}` evidence remains
readable, but it cannot coexist with a line aggregate for the same source line. Inventory has already fixed the stock remainder from its rounded consumed amount,
so Accounting keeps that amount and its optional `RecordedRounding` proof exactly. The historical source profile
and the selected open-period journal profile are separate evidence. A different profile identity/version is
allowed when the same currency amount fits the current journal scale exactly; no second rounding is performed.
An unrepresentable amount refuses preparation. Approval still rechecks the frozen current journal profile. Legacy components omit the new
field. Real physical attribution of these purchase components is a separate remaining owner integration; the key
and rounding proof alone do not establish an invoice-line economic claim.

EF migration `20261117194231_AddInventoryCostComponentRounding` widens only the proposal state constraint for
approved zero amounts. Down first refuses with **51803** while a rounded preparation, recorded owner-rounding
snapshot or approved-zero version exists. Empty/legacy-only stores remain rollback-safe. The SQL guard is pending
K3 review; no automatic guard allowlist was added and no database migration was applied.

First purchase posted attribution uses the real invoice-line aggregate, receipt/root proofs and immutable physical
shipments. Candidate evidence is captured in the same transaction as the source proposal. A different approver
posts the one source total (or approves its rounded-zero proof without a journal), and the same transaction records
each actual shipment share. Each shipment retains its exact cost; only rounding residue follows the approved
largest-kg/earliest-recorded priority with a zero floor. Original-known and already-accounted manufacturing/purchase
shares must jointly prove full physical coverage before Sales claims the cost. Pending or incomplete sources never
become a zero cost, and no second SMM journal or physical movement is produced.

EF-generated `20261117205436_AddPostedPurchaseCostAttribution` adds three company-scoped append-only tables.
Down refuses any retained candidate/source/approval evidence with **51804**; update/delete triggers use
**51805/51806**. These fixed migration SQL guards await K3 review and were not allowlisted. No database application
or historical backfill occurred. Purchase-specific SAT-D422 correction now reads the actual approved purchase
share, proposal, physical claim and current journal accounts. It corrects only that share in one transaction,
leaving the original aggregate unchanged. Repeated corrections follow the share's actual latest replacement;
approved rounded-zero shares can change classification without a fabricated journal. The existing two-line
journal guard and different-approver rule are preserved. This binding needs the actual
`IPostedPurchaseShipmentCostReaderV1` in the correction store composition. Source build and test sources do not
constitute runtime acceptance; attributed cancellation and later manufacturing-delta composition remain separate
technical follow-ups in the existing slice.

Official invoice cancellation now prepares and separately approves only each actual posted cost component,
including later manufacturing deltas, purchase attribution, current SAT-D422 replacement accounts, and real
zero-share witnesses. The aggregate source journal is preserved. A zero witness records approval without a zero
journal; a unique company/invoice-line/economic-component claim prevents a second reversal. Open period/date,
current currency-profile representability, source revision and different preparer/approver are rechecked in the
same Serializable owner transaction. Existing reversal permissions apply; generic whole-journal reversal is unchanged.

EF-generated `20261117223234_AddInventoryCostComponentCancellations` adds two company-scoped append-only tables.
Down first refuses retained preparation/approval/claim evidence with **51812**; update/delete triggers use
**51813/51814**. Fixed migration SQL guards await K3 review; no guard allowlist or database application occurred.
The historical ordering where official cancellation precedes first cost-source acceptance remains a separate
technical continuation; this checkpoint does not claim its completion or runtime acceptance.

SAT-D96 / SAT-D228 reinvoicing now retains the original economic-claim anchor and appends a proven
ownership generation. The old invoice must have an actual official-cancellation receipt and every actual posted
share must have its approved component reversal; never-posted sources need no invented journal. The successor
restores the exact known source plus the actual posted attributed shares through the existing normal COGS
preparation/different-checker approval. Prior manufacturing/purchase aggregate journals remain untouched.
Captured component fingerprints delimit generations, so subsequent real deltas and SAT-D422 corrections belong
only to the current invoice. The original source proof, cancellation, approval and reversal evidence remain immutable.

EF-generated `20261117232712_AddInvoiceCogsClaimSuccessions` adds only `InvoiceCogsEconomicClaimSuccessions`.
Down **51840** refuses retained generations; update/delete guards **51842/51843** protect append-only history.
The fixed migration SQL awaits K3 review. No bypass/SQL allowlist was extended and no database was applied.
The strict UI decoder accepts the additive generation proof while legacy null-omitted payloads retain their shape.
API, Accounting.UnitTests, IntegrationTests and TypeScript source builds exit0; SQL/unit/Vitest/browser/CI runtime
acceptance remains NOT_RUN. Generation exclusivity is serialized in Accounting; the separate Sales owner reread
is a freshness check, not a cross-module borrowed-transaction claim.

YOL-D40: EF-generated `20261126223339_AddStaleCostProposalClosure` adds the immutable proposal rowversion outbox cursor,
its company-scoped cursor index and one stale closure per proposal, and extends the proposal state constraint with
`Stale` (7). Approval-time stale detection for initial `SalesInvoicedShipment` and `PurchaseInvoiceDifference` appends
"Bayatladı", audit and the idempotent conflict receipt atomically. Existing Prepare creates one fresh proposal with
`RenewedFrom` lineage and current classification/plan/profile while preserving the old closed proposal and its event.
No new valuation or financial movement is introduced. Component-cancellation and invoice-line classification-correction
stale families are outside this migration. Down first refuses retained stale closure evidence with **52140** or fresh
proposal lineage with **52141**, requiring a forward fix; empty/legacy-only stores remain rollback-safe. The generated
snapshot matches the model. API source build and pending-model checks exit0; tests and real SQL acceptance remain NOT_RUN.
No database migration, backfill, SQL guard allowlist, permission or activation change was applied.

The stale closure owner event also carries mandatory `costKind` (1 or 2) from the immutable Accounting proposal.
Work records and returns this metadata so the preparer can locate the existing authorized preparation list and proposal.
The event remains price-free; no journal, formula, source identity or proposal lifecycle changes accompany this metadata.


### CLASSIFY-MIN: unposted source quantity revisions
ALS-D132's first bounded write supports actual `AdmissionWaiting` purchase invoices with a frozen owner quantity/profile.
The existing invoice admission consumes recorded purpose shares, preserving the original net, tax, payable and source hash;
existing exact ratios and `Money` round cumulative boundaries. Zero-money portions keep their quantity history without zero journal lines.
`20261128190952_AddAccountingFiscalClassificationRevisions` adds append-only company/source/line revisions and optional consumed
revision provenance on the native voucher. Down first locks and refuses either history with **52367**; retained history requires a forward fix.
Already created `AwaitingPosting` vouchers, posted corrections and missing historical/manual source proof remain separate pending work.
These source and SQL acceptance cases are not a claim of executed SQL, full CI, browser or K3 acceptance.

Unposted `AwaitingPosting` quantity revisions additionally retain the exact functional NET/money-profile/mapped-account snapshot
inside the same append-only revision JSON. The native voucher header CAS points at that revision; List/Find/decision/approval/reversal
compose only its source-line inventory debit. Original base rows, tax/payable, source checksum and mapping version stay immutable.
The normal native voucher approval posts those composed lines and revalidates the dated money-profile identity/version/scale.
Missing frozen source-line proof, missing mapping or a posted voucher remains closed. Four additional native SQL test sources cover
consumption/posting, actual-audit rollback, approval race and a tiny positive NET with zero-money quantity portions; not yet executed here.

CORRECTION-MIN: `20261129111600_AddAccountingFiscalCorrections` adds company-scoped frozen proposals and native journal provenance. Down refuses with **THROW 52420** before any drop while a correction row exists; empty stores may roll back. No automatic Mikro export or verified external reconciliation is inferred. Migration generated locally; actual SQL acceptance is pending.

## İP-17 / K1 — Mikro aktarım çekirdeği (FNS-D138, FNS-D200, FNS-D140, KIM-D92)

Dosya biçiminden bağımsız çekirdek. `MikroExportOwners` şirket bazında **kaynak türü → tek kayıt sahibi** tablosudur
(`Erp` = ERP fişi Mikro'ya gider, `Mikro` = olay Mikro'da tutulur, ERP fişi aktarılmaz; `effectiveFrom` öncesindeki fiş
gitmez). Değer seçilmez; satırı yetkili kişi `POST …/mikro-export/owners` ile beklenen sürümle yazar. Kaynak türü fişin
nereden geldiğinin olgusudur: fatura fişi dondurulmuş fişin belge türüyle (`sales-invoice`/`purchase-invoice`), satıra
bağlı amaç (`amaç:satır:sürüm`) amacıyla, diğerleri `PostingPurpose` ile adlanır.

`MikroExportRows` her kesinleşmiş fiş için bir satırdır: Hazır(1) → Dosyada(2) → Mikro'da(3), Dosyada → Reddedildi(4)
(gerekçeli) → yeniden hazırla; Kuyruk(5) tipli gerekçeyle (`source_kind_unclassified`, `owner_undefined`,
`owner_is_mikro`, `owner_not_effective`, `account_plan_missing`, `account_unmapped`, `counterparty_code_missing`;
K1b ile `counterparty_unresolved`, `original_not_in_mikro`; K1c ile `counterparty_role_undetermined`).
Ters ve düzeltme fişi kendi satırıdır; satır silinmez. Mikro fiş numarası şirkette yıl bazında tekildir (filtreli tekil indeks, K1b);
yanlış numara gerekçeli düzeltme komutuyla değişir ve denetimde kalır. `MikroExportBatches` partinin kanonik belgesini
(`accounting-mikro-export-canonical.v1`) ve SHA-256'sını dondurur. Hesap kodu etkin onaylı Mikro planından, Cari kodu
Counterparty sahibinin okumasından (`counterparty.parties.read` ölçülür; satışta satış, alışta alış kodu) gelir.

İzinler `accounting.mikro-export.read|manage|owners.manage` kayıtlıdır, hiçbir role verilmez (NEEDS-SINAN #1189
7871442056). **Migration** `20261219174745_AddMikroExport`: Up yalnız DDL; Down herhangi bir satır, parti veya sahip
satırı varken **THROW 52672** ile reddeder (forward fix); boş depo geri alınabilir. Down guard yalnız üç Mikro tablosuna bakar;
`accounting.Commands` içindeki `accounting.mikro-export.*` komut kayıtları silinmez. Boş depoda Down + yeniden Up
yapılırsa eski idempotency anahtarları artık olmayan satırlara ait ilk cevabı tekrar verir; yeniden denemede yeni
anahtar kullanılmalıdır.

**Hazırla adımı ve imleç.** `POST …/rows/preparation?afterJournalId=` bir adımdır: satırı olmayan en çok 200 yeni fiş
satır alır ve açık (Hazır/Kuyruk) satırlar `JournalId` sırasında imleçten sonra en çok 1000'er yeniden değerlendirilir.
Cevaptaki `nextAfterJournalId` pencere dolduysa sonraki adımın imlecidir, tarama sona erdiyse `null`'dır; `hasMore`
yeni fiş kaldıkça ya da imleç doluyken `true`'dur. İstemci `afterJournalId = nextAfterJournalId` ile `hasMore` false
olana kadar tekrarlar; imleç yalnız ileri gider, yeni fişler her adımda azalır, döngü biter. İmleç idempotency
payload hash'ine dahildir (aynı anahtar başka imleçle `idempotency_conflict`). Kalıcı `owner_is_mikro` satırları
pencereyi doldursa da arkadaki satırlar imleçle değerlendirilir. Pencere ve Cari kodları serializable transaction'dan
önce (yetki fence'iyle) okunur; transaction içinde yalnız bu anahtarlar yeniden okunur. Cari kodları
Counterparty'den en çok 500'lük parçalarla okunur; sınır aşımı yetki reddi (403) değil, kaynağın kapasite cevabıdır.
Cari okuması `counterparty.parties.read`'i şirket geneli ölçer; dar kapsam reddedilir (kod boş sanılmaz).

**Zincir ve yarış.** Fatura fişinin tersi ya da düzeltmesi (tersin düzeltmesi, düzeltmenin tersi…) bağlantılarını asıl
fişe kadar yürür ve asıl fişin dondurulmuş belgesinden sınıflanır; kırık ya da 64 halkadan uzun zincir
`source_kind_unclassified` ile kuyruğa düşer. Aynı anahtarla eşzamanlı iki istekte kaybeden, kazanan kayıtlıysa onun
cevabını replay olarak alır; değilse 409 `concurrent_change`. `GET …/owners` sahip satırlarının yanında aktarım
satırlarında görülen kaynak türlerini (`observedSourceKinds`) listeler; sahip tablosundaki yazım hatası görünür olur.

**İP-17 K1b — Sinan kararları (#1189 7884027915, İP-17 maddeleri 1–4; önceki "karar bekleyenler" listesinin yerine):**

- **Sahip değişimi (madde 1, seçenek b).** `MikroExportOwnerHistory` her sahip sürümünü ekleme-yalnız tutar
  (`CompanyId, SourceKind, Version`); `MikroExportOwners` güncel sürümdür (API uyumlu). Bir fiş, muhasebe tarihinde
  yürürlükte olan sahibe göre değerlendirilir: `effectiveFrom` ≤ fiş tarihi olan en yüksek sürüm. Böylece `Erp` → `Mikro`
  değişiminde değişim tarihinden önceki, henüz aktarılmamış fişler ERP'den gitmeye devam eder; sonrası `owner_is_mikro`.
  `effectiveFrom` iki sahip için de uygulanır: hiçbir sürümün yürürlükte olmadığı eski tarihli fiş `owner_not_effective`.
  `GET …/owners` cevabı `history` listesini de verir. Migration mevcut sahip satırlarını ilk geçmiş sürümü olarak taşır.
- **Ters/düzeltme sırası (madde 2, seçenek b).** Ters ya da düzeltme fişi, bağlı olduğu fiş InMikro olmadan Hazır olmaz:
  `original_not_in_mikro` ile kuyrukta bekler; bağlı fiş Mikro'ya ulaşınca sonraki hazırla adımında Hazır olur. Zincir
  halka halka ilerler (her halka bir öncekini bekler, kök InMikro olmadan hiçbiri gitmez). Parti oluşturma aynı kuralı
  yeniden değerlendirir (`mikro_export_row_not_ready`).
- **Fatura dışı fişte cari (madde 3, seçenek a).** Fatura dışı fişte 120/320 cari satırı, fişin **kendi onaylı kayıt
  kuralından** tanınır: fişin (ters/düzeltmede zincir kökünün) kaydedildiği onaylı normal fiş taslağı her satırın eşleme
  anahtarını taşır; `receivable` anahtarı satış kodu, `payable` anahtarı alış kodu rolüdür (#1499 review A P3-1). Ek bir
  fail-closed ağ olarak, fatura kayıt hesap eşlemesinin `receivable`/`payable` hesabındaki satır da cari satırıdır; ama
  yalnız **asıl fişin kaydedildiği anda yürürlükte olan onaylı sürümde**: asıl fişin `RecordedAtUtc` anına kadar en son
  etkinleştirilmiş (başka bir kişinin etkinleştirdiği, bugün `Active` ya da `Superseded`) sürüm. Tek kişinin `Prepared`
  taslağı hiç sayılmaz, fişten sonra etkinleşen sürüm o fişi değiştirmez (#1499 review B P2-1: onaysız ya da sonraki
  eşleme para aktarım dosyasını değiştiremez). Kural tarafı da fişe bağlıdır: fişin kaydedildiği onaylı normal fiş
  taslağı. Hesap kodu önekinden tahmin yok.
  Cari, kaynak belgeden `IAccountingMikroSourcePartyReaderV1` ile okunur; Finance tablosuna doğrudan erişilmez. Kapsanan
  kaynak türü: `finance.manual-receipt.recorded.v1` (tahsilat; `IManualReceiptService.DetailAuthorizedAsync` →
  `SourceSummary.PartyId`). Tür, Accounting'in **o anki etkin** onaylı paketinden (`ResolveKindAsync`) adlanır: paket
  değişir ve eski tahsilatın bağlaması yeni pakette yoksa kaynağın carisi okunmaz (taraf `null`). Fişte cari satırı
  (kuralda ya da kayıt anındaki onaylı eşlemede) **varsa** o fiş `counterparty_unresolved` ile bekler (fail-closed);
  **yoksa** fiş `counterparty_role_undetermined` ("Cari rolü belirsiz") ile Kuyruk'ta bekler (İP-17 K1c, aşağıdaki karar
  notu; #1499 review A P3-1'deki "kodsuz Hazır" durumu artık yoktur). Eski
  paketten okumak ileride ayrı bir karar. `ResolveKindAsync` etkin paketin türlerini istek (scoped store) içinde bir kez
  çözer ve etkin satırın kimliği ile sürümü aynı kaldıkça yeniden kullanır; her çağrı kimlik/sürümü yine okur, cevap
  önbelleksizle aynıdır (#1499 review B P3).
  **Anahtar adı bağımlılığı (#1499 review A P3-2):** kuraldan cari tanıma, onaylı paketteki eşleme anahtarının **tam
  olarak** `receivable` (satış kodu) ya da `payable` (alış kodu) olmasına bağlıdır (`AccountingPostingAccountMappingKeysV1`,
  büyük/küçük harf ve boşluk dahil). Paket başka bir ad kullanırsa (`Receivable`, `customer-receivable`, `payables`…) satır
  cari sayılmaz; kaynağın carisi okunduysa tahsilat `counterparty_unresolved` ile bekler (fail-closed; unit test
  `A_rule_key_that_is_not_exactly_receivable_or_payable_names_no_cari_line_and_the_receipt_waits`). "Kaynakta cari var ama
  cari rolünde satır yok → `counterparty_unresolved`" kuralı fatura fişlerinde de geçerlidir
  (`An_invoice_with_a_party_but_no_cari_role_line_waits_unresolved`). Gider ödemesi, nakit transferi, döviz bozdurma ve kredi hareketi sözleşmelerinde
  taraf yoktur. `counterparty_unresolved`: cari satırı var ama cari okunamıyor (tür sözleşmesiz, kaynak bulunamadı, hesap
  hem alacak hem borç rolünde) **ya da** kaynağın carisi var ama kuralda cari rolünde satır yok (tahsilat kodsuz Hazır
  gitmez). Carinin Mikro kodu boşsa `counterparty_code_missing`. Finance okuması reddedilirse 403, erişilemezse 503;
  ikisinde de hiçbir satır ve komut kaydı yazılmaz. **Rol ataması notu (#1499 review B P3):** kural taslağı olan her fatura
  dışı fiş kaynak okumasına gider; bu yüzden Hazırla adımı, pencerede tek bir tahsilat fişi bile varsa Finance tahsilat
  okuma yetkisi (`finance.manual-receipt.draft.read`) olmayan kullanıcıya bütünüyle 403 döner. Rol ataması yapılırken
  Mikro aktarım yöneticisine `accounting.mikro-export.manage` ile birlikte `counterparty.parties.read` ve
  `finance.manual-receipt.draft.read` da verilmelidir (bu dilim grant yapmaz; insan kapısı). Reddi satır bazına çevirmek
  politika değişikliğidir, yapılmadı (NEEDS-SINAN adayı). K1c ekranı 403'te bu yetkileri adıyla söyler.
- **Mikro fiş numarası (madde 4).** Tekillik yıl bazındadır: `UX_MikroExportRows_Year_MikroVoucherNo`
  (`CompanyId, AccountingYear, MikroVoucherNo`, filtreli). **Yıl = ERP fişinin muhasebe tarihinin (`AccountingDate`)
  takvim yılı**; belge tarihi (`TransactionDate`) ya da ayrı bir mali yıl değildir. Gerekçe: (1) kod tabanında mali yıl
  kavramı yoktur (muhasebe dönemleri serbest tarih aralığıdır, yıl başlangıcı tanımlanmaz); (2) Mikro fişi muhasebe
  tarihiyle kaydedilir ve fiş seri numarası o tarihin yılında başlar, belge tarihi başka yılda olabilir (ör. 31 Aralık
  faturası 2 Ocak'ta muhasebeleşir); (3) muhasebe tarihi fiş değişmez kaydıdır, aktarım satırında da aynı değer tutulur.
  `AccountingYear = DATEPART(year, AccountingDate)` check ile bağlıdır, elle başka yıl yazılamaz. Örnekler:
  - *Düzeltme:* `…/mikro-number-correction` yalnız düzeltilen satırın kendi yılında tekilliğe bakar. 2027 fişi "2"
    numarasını taşırken 2026 fişi "2"ye düzeltilebilir; 2026'da "2" başka fişteyse `mikro_export_number_taken`.
  - *Toplu geri yazma:* `…/mikro-numbers` isteğinde 31.12.2026 ve 02.01.2027 tarihli fişlere aynı "1" yazılabilir (her
    yıl kendi içinde tekil). İstek içi tekrar kontrolü de yıl bazlıdır: aynı istekte 2026 tarihli iki fişe "1" →
    ikinci kalem `items[1].mikroVoucherNo` ile `mikro_export_number_taken` (409, hiçbiri yazılmaz); aynı yılda daha önce
    yazılmış numara da aynı kodla reddedilir.

**Migration** `20261220094535_ApplyMikroExportDecisions` (AddMikroExport değişmez): Up yılı ve sahip geçmişini doldurur,
tekil indeksi yıl bazına çevirir, durum check'ine iki yeni gerekçeyi ekler. Down forward fix: aynı numara iki yılda
kullanılmışsa **THROW 52673**, K1b gerekçeli satır ya da güncel olmayan sahip sürümü varsa **THROW 52674** ile reddeder.

**Sahip geçmişini düzeltme yolu (review A P3-3).** Kural "yürürlükteki en yüksek sürüm" olduğundan, başlangıç tarihini
ileri alan bir düzeltme eski sürümün aradaki aralığını geçersiz kılmaz. Örnek: v2 yanlışlıkla `Mikro` 01.06 girildi, v3
ile `Mikro` 01.09 yazıldı: Haziran–Ağustos fişleri v2'ye göre hâlâ `owner_is_mikro`. Düzeltmek için önce aralığın doğru
sahibi (`Erp` 01.06) yeni sürüm olarak, sonra `Mikro` 01.09 yeniden girilir. Her sürüm audit'te ve `history` listesinde
kalır. Migration yalnız güncel sahip satırını ilk sürüm olarak taşır (öncesi canlı veri yok).

**Ters fişin süresiz beklemesi (review A P3-4, B P3-1).** Bağlı fişin aktarım satırı hiç InMikro olmayacaksa ters ya da
düzeltme fişi kalıcı olarak `original_not_in_mikro`'da kalır. Örnek: asıl fiş Mikro sahipli dönemde (`owner_is_mikro`,
Mikro'da elle tutuldu), sahip daha sonra ERP'ye döndü ve ters fiş ERP sahipli tarihe düştü. Bu karar (b)'nin doğrudan
sonucudur; açma komutu yoktur. Operasyon yolu: ters fiş de Mikro'da elle tutulacaksa ters fişin tarihini kapsayan bir
`Mikro` sahip sürümü girilir (satır `owner_is_mikro` olur, beklemeden çıkar); aksi hâlde konu Sinan'a sorulur.

**Bilgi notları.** Sahip geçmişinin yalnız eklenebilir olması EF yazma guard'ı (Modified/Deleted reddi) ve sahip satırına
FK ile korunur; veritabanında UPDATE/DELETE için ayrı bir engel (trigger/izin) yoktur (kod tabanının genel deseni,
review B P3-5). Numara sahibi okuması yıl koşuluyla yapılır (yeni indeksin baş kolonları üzerinde seek).

**İP-17 K1c — eksik fişten kaynağa gidip düzeltme ve seçerek aktarma (Sinan karar 7, orkestrasyon R18).**

- `GET …/row-details?status=&offset=` bir durumun satırlarını eksik bilgisiyle verir: tipli neden, `resolution`
  (`counterparty-code`, `account-plan`, `owner-table`, `kept-in-mikro`, `wait-original`, `none`), kaynak (amaç, kaynak
  kimliği, fatura belge türü/no), cari (`partyId`, satış/alış rolü) ve ilgili hesaplar (`account_unmapped`'de Mikro
  kodu olmayan satır hesapları, cari nedenlerinde cari satır hesapları; kod/ad etkin onaylı Mikro planından, yoksa `null`).
  `GET …/rows/{journalId}` aynı ayrıntıyı tek fiş için verir (listede kaçıncı sırada olursa olsun; başka şirketin fişi
  kodsuz 404). İkisi de `accounting.mikro-export.read` ister; cari yalnız `counterparty.parties.read`, hesaplar yalnız
  `accounting.account-plan.read` şirket genelinde tutulursa gösterilir (`partyVisible`/`accountsVisible`). Okuma Cari
  kodunu okumaz, değerlendirme yapmaz, yazmaz; kaynak sahibinin (Finance) reddi okumayı düşürmez, yalnız o satırın
  carisini gizler.
- `POST …/rows/{journalId}/reevaluation {expectedVersion}` (K3 iskeleti, `manage`, Idempotency-Key, expected version,
  audit `accounting.mikro-export.row.reevaluated.v1`/`Reevaluate`): **yalnız açık (Hazır/Kuyruk)** tek satırı güncel
  olgularla, hazırla adımının açık satırları değerlendirdiği gibi değerlendirir. Değişmeyen değerlendirme sürüm
  adımlamaz (komut kaydı yine tutulur, aynı anahtar replay eder). Dosyada/Mikro'da satır `mikro_export_state_conflict`,
  Reddedilmiş satır yalnız `…/repreparation` ile döner. Bu, kaynaktan dönüşte 1.001. sıradaki fişe de (imleç gerekmeden)
  dönülebilmesini sağlar.
- **Kod eksikliği ≠ geçmiş eşleme eksikliği.** Cari satırı fişin kayıt anındaki son onaylı eşlemeden okunur; yeni eşleme
  geçmişe uygulanmaz. Cari kodu boşsa (`counterparty_code_missing`) kod Cari kartında tamamlanır ve dönüşte fiş Hazır olur.
  Cari satırı ya da kaynağın carisi tanınamıyorsa (`counterparty_unresolved`) veya tür adlanamıyorsa yetkili bir yol yoktur
  (`resolution = none`): fiş gerekçesiyle bekler.
- **Karar notu: cari rolü belirsiz (Sinan karar 2, seçenek kartı, 20 Aralık 2026 ~14.50 UTC; kayıt
  `claude/pano-kararlar-20261219` dalında `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`, "Ek — 20 Aralık 2026 ~14.50 UTC
  (seçenek kartları) — İP-17 K1c Mikro aktarımı").** NEEDS-SINAN #1189 7885362903 bu seçenek kartı kararıyla uygulandı;
  #1189 kaydı açık (yalnız Sinan kapatır). Kural taslağıyla kaydedilmiş fatura dışı fişte kaynağın türünü etkin onaylı paket
  adlandıramıyorsa (`IAccountingMikroSourcePartyReaderV1` cevabında `KindNamed = false`) ve ne kuralda ne kayıt anındaki
  onaylı eşlemede cari rolünde satır yoksa fiş Hazır olmaz: `counterparty_role_undetermined` ile Kuyruk'ta bekler
  (`resolution = account-plan`). Bu fişi Hazır'a geçiren tek yol, etkin onaylı paketin türü adlandırmasıdır; sonra yeniden
  değerlendirme (`…/reevaluation` ya da Hazırla adımı) satırı (başka engel yoksa) Hazır'a geçirir. Kural fişin kaydedildiği onaylı taslaktır,
  eşleme de kayıt anında yürürlükte olan onaylı sürümden okunur (`MappingRoleAt`); sonradan tanımlanan kural ya da
  etkinleşen eşleme bu fişi değiştirmez (#K1c review A P3-1). Türü adlanan ama taraf sözleşmesi olmayan
  kaynak (gider ödemesi, transfer) ve kural taslağı olmayan fiş eskisi gibi değerlendirilir. Ekrandaki "kodsuz Hazır" uyarısı
  ve satır görünümündeki `warnings` alanı kaldırıldı. Not (#K1c review A P3-6): 6c5e2bde'deki
  `counterparty_not_verified` uyarısı görüntüleyenin yetkisine bağlıydı: cari okuma (`counterparty.parties.read`) yoksa kaynak
  okunmadığından taraf boş görünür ve aynı fiş için uyarı kişiden kişiye değişebilirdi. Yeni gerekçe yetkiden bağımsızdır:
  Hazırla/yeniden değerlendirme komutunda sunucu tarafından yazılır ve herkes aynı Kuyruk satırını görür. **Migration** `20261220145539_QueueMikroExportRoleUndetermined`: Up
  yalnız durum check'ini genişletir (DDL); Down bu gerekçeyle bekleyen satır varken **THROW 52675** ile reddeder (forward fix).
- **Karar notu: Hazırla 403 ve hesap kodu (aynı seçenek kartı).** Hazırla adımının pencere bütününde 403 vermesi olduğu
  gibi kalır (satır bazına çevrilmez). Hesap kodu için ekran yoktur, süreçtedir: Mikro plan kodu muhasebe paket sürecinde
  (onaylı hesap planı paketi hazırlanır ve başka bir kişi etkinleştirir) tamamlanır; ekran bu satırda bağlantı çizmez,
  süreci söyler.
- **Yetkili yol kanıtı.** Ekran "Eksik bilgiyi tamamla"yı yalnız kabuğun bu kullanıcıya yayımladığı hedefte gösterir:
  bugün tek yol Cari kartındaki Mikro kodu kontrolüdür (`cari.accounts.integration-code.update`, C-03 detayının kontrolü,
  `ImplementationAvailable: true`; izin kayıtlı, kimseye verilmemiş). Hesap kodu ve cari rolü belirsiz (`account-plan`):
  ekran yok, süreçte — muhasebe paket sürecinde tamamlanır; M-05 Hesap Planı salt okunur ve aşamalıdır, hesap eşleme ekranı
  (`accounting.posting-mappings.*`) kabukta aşamalıdır: eylem gösterilmez, nedeni gösterilir. Sahip tablosu ekranı yoktur.
- Kabuk: `accounting.mikro-export` rotası (`/muhasebe/mikro-aktarim`, `M-MIKRO-EXPORT`, `accounting.mikro-export.read`) ve
  `accounting.mikro-export.manage` kontrolü (read + manage) **aşamalı** (`ImplementationAvailable: false`), sağlayıcı
  1.24; yeni izin yok, grant yok.
- Paket: kullanıcı Hazır fişleri seçer; `CreateBatch` seçimdeki bir satır uygunluğunu yitirdiyse paketin tamamını reddeder
  (`rows[i].journalId` alanıyla `mikro_export_row_not_ready`/`mikro_export_state_conflict`, sürüm farkında
  `accounting_version_conflict`). Ekran düşen satırı yeni durumuyla gösterir ve yeni seçim ister; kısmi ya da sessiz paket
  yoktur. Gerçek Mikro gönderimi yoktur. Seçim sayfadan bağımsız `journalId → expectedVersion` olarak tutulur ve paket
  gövdesi seçimden kurulur; ret alan indeksi vermezse düşenler her seçili fiş `GET …/rows/{journalId}` ile okunarak bulunur.
  Sonraki sayfa yalnız istendiği sekmeye ve liste okumasına yazılır. Dönüş bağlantısı (`?fis=&sirket=`) şirket içermeli ve
  etkin şirket olmalıdır; fiş okunur, yeniden değerlendirme kullanıcı tıklamasıyla gönderilir (açılışta yazma yok). Bilinmeyen
  sonuçlu komut aynı anahtar ve aynı dondurulmuş gövdeyle (yeniden değerlendirmede aynı `expectedVersion`) yeniden gönderilir;
  ekran yeniden kurulsa da "yeniden gönder" geri gelir (#K1c review B P2-1, P2-2, P3-1..P3-4).

**İP-17 K1d — "Kaynak belgeyi aç" (Sinan S7; kayıt `claude/pano-kararlar-20261219` dalında
`docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`, "Ek ~17.47 UTC", 3fa2db1f: cari kaynak belgeden alınır, çözülemeyen fişten
kaynak belgeye gidilebilmeli).** Satır görünümündeki kaynak (`source`) `sourceKind` taşır: fatura dışı fişin kaynağını etkin
onaylı paketin adlandırdığı tür (`IApprovedNormalJournalSourceKindCatalogV1.ResolveKindAsync`), adlandırmıyorsa `null`;
fatura fişinde her zaman `null` (belge türü `documentKind`'dadır). Kaynak cari okuması türü zaten çözdüyse o kullanılır,
çözmediyse sayfadaki her ayrı kaynak için bir kez çözülür (Accounting'in kendi kataloğu; başka sahip okuması yok). Ekran
yalnız `counterparty_unresolved` satırında ve tür `finance.manual-receipt.recorded.v1` (tahsilat; taraf taşıyan tek tür)
iken "Kaynak belgeyi aç" ile `/finans/tahsilatlar/{sourceId}` açar; `finance.receipts.detail` kabiliyeti yoksa "Kaynak
tahsilatı görme yetkiniz yok" yazar. `null` tür, carisiz türler (gider ödemesi, transfer, döviz bozdurma, kredi) ve
`counterparty_role_undetermined` satırında bağlantı yoktur. Bağlantı çizilen satırda "Yetkili bir düzeltme yolu yok" metinleri
gösterilmez; yerine kaynak belgede kontrol notu çıkar. Tür kök kaynağın türüdür, bağlantı ise satırın kendi `SourceId`'sidir:
ikisi farklıysa (başka kaynakla kaydedilmiş ters/düzeltme fişi) tür `null` döner ve bağlantı çizilmez (K1d review P3,
fail-closed). Dönüş akışı "Eksik bilgiyi tamamla" ile aynıdır
(`?sekme=kuyruk&fis=&sirket=`, aynı şirket, elle yeniden değerlendirme). Yeni izin ve migration yoktur.

Açık kalanlar:
- `accounting.mikro-export.*` izinlerinin rol ataması (NEEDS-SINAN, insan kapısı); hiçbir OPEN-* kapanmaz.
- NEEDS-SINAN #1189 7885362903: fatura dışı fişte cari satırının tanınması. Türü adlanamayan kaynak için seçenek kartı
  kararıyla uygulandı (`counterparty_role_undetermined`, yukarıdaki karar notu); #1189 kaydı açık. **Türü adlanan, taraf
  taşımayan fiş (koordinatör uygulama kararı 18.20; 14.50 kartının 2. maddesi ve R18-7'nin uygulaması; #1189 7885362903
  kaydı açık):** kod bir satırın alacak/borç (120/320) hesabında olduğunu yalnız iki kaynaktan bilir: fişin kendi onaylı
  kuralındaki `receivable`/`payable` anahtarı ya da asıl fişin kayıt anında yürürlükte olan onaylı fatura eşlemesindeki
  `receivable`/`payable` hesabı (`AccountingMikroExportStoreV1.EvaluationContextAsync`, `IsCari`/`RoleOf`). Bu iki
  kaynaktan biriyle tanınan satır her zaman cari satırıdır; gider ödemesi ve transferin kaynağı taraf taşımadığından fiş
  `counterparty_unresolved` ile Kuyruk'ta bekler, kodsuz Hazır olmaz. Rolü çelişen satır (aynı hesap iki anahtarda ya da
  satırlar farklı rolde) da `counterparty_unresolved` ile bekler. Unit testler
  `A_named_expense_payment_whose_rule_names_a_receivable_line_waits_unresolved_and_never_goes_out_codeless`,
  `A_named_expense_payment_whose_receivable_line_is_in_the_mapping_in_force_at_recording_waits_unresolved`,
  `A_line_the_rule_names_both_receivable_and_payable_has_no_cari_role_and_waits_unresolved_even_with_a_party`; gerçek SQL
  `A_named_expense_payment_with_a_rule_or_mapping_receivable_line_waits_unresolved_and_only_an_unnamed_line_goes_ready`.
  **Bilinen sınır:** kalan boşluk yalnız **ne kuralda ne kayıt anındaki onaylı eşlemede olmayan** satırdır. Böyle bir
  satır aktarım için yalnız "bir hesaptır"; türü adlanan, taraf taşımayan fişte bugün Hazır olur ve cari kodu olmadan
  gider (unit `Known_limit_a_receivable_account_line_in_neither_the_rule_nor_the_approved_mapping_goes_ready_without_a_cari_code`,
  aynı SQL fact'in son fişi). **Sinan kararı S27 (seçenek a; `claude/pano-kararlar-20261219` dalı
  `docs/handoffs/TAMAMLAMA_2026-12/KARARLAR.md`, commit 958426ba):** 4 Ocak için kod değişmez; Muhasebe, hesap eşlemesini
  onaylarken bütün 120/320 alt hesaplarını eşlemeye koyar ve boşluk bu açık süreçle kapanır; ne kuralda ne eşlemede olan
  satırın durumu burada yazılı kalır. Kodla kapatmak ileride onaylı bir hesap sınıflama kaynağı ister (onaylı hesap planı
  paketinde alacak/borç sınıfı gibi); bu ayrı bir karar konusudur. Hesap kodu önekinden tahmin yapılmaz. Kaynağı taraf taşıyan
  tahsilat ise kuralda cari rolü yoksa beklemeye alınır. Tedarikçi/gider ödemesi için taraf veren Finance sözleşmesi
  yoktur.
