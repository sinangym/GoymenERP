namespace GoymenERP.Modules.Finance.Infrastructure.Persistence;

/// <summary>A row of the server-resolved company (ADR-002): its company is set once and never changes.</summary>
internal interface IFinanceTenantRow
{
    Guid CompanyId { get; }
}

/// <summary>
/// A manual bank receipt DRAFT (FS1). It is preparation only: no money source, no bank balance,
/// no open-item or accounting effect. Every save replaces the whole preparation; <see cref="Version"/>
/// is the optimistic concurrency token and the lossless version the contract shows. The amount is
/// the exact text that passed the Settings profile's scale; no database decimal is a money scale.
/// </summary>
internal sealed class ReceiptDraftRow : IFinanceNumberedSource
{
    /// <summary>
    /// FNS-D150/D166: the part of this money in the advance account (customer 340 / supplier 159) at the end of its recording
    /// save, frozen once; "0" none; null unknown (not recorded yet, an unspecified purpose, or recorded before this field).
    /// </summary>
    public string? AdvanceAmountText { get; set; }

    public string? DocumentNumber { get; set; }
    public string? DocumentNumberFormatVersion { get; set; }
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public DateOnly? ValueOn { get; set; }
    public string? BankReference { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;

    /// <summary>
    /// FIN-T05a: <see cref="ReceiptStages.Draft"/> until one Record makes it <see cref="ReceiptStages.Recorded"/>;
    /// a recorded source is never edited again (its correction is a separate reversal, FIN-T06).
    /// </summary>
    public int Stage { get; set; }
    public DateTimeOffset? RecordedAtUtc { get; set; }
    public string? RecordedBy { get; set; }

    /// <summary>
    /// DEC-FIN-014: a customer POS collection's facts, all three NULL (a bank transfer) or all three set
    /// (<c>CK_ReceiptDrafts_Pos</c>). <see cref="AmountText"/> is then the GROSS card amount — the customer's debt closes
    /// at it — and the commission and the bank net are kept apart from it, never subtracted from the customer credit.
    /// The net is derived by the server (gross − commission), exact text; the bearer is <see cref="PosCommissionBearers"/>.
    /// </summary>
    public string? PosCommissionAmountText { get; set; }
    public string? PosBankNetAmountText { get; set; }
    public int? PosCommissionBearer { get; set; }

    /// <summary>FNS-D206/D207: <see cref="TreasuryKinds"/>; a cash receipt carries no bank reference and no POS fact.</summary>
    public int TreasuryKind { get; set; }

    /// <summary>
    /// FNS-D207: a recorded cash receipt waits for a second person (<see cref="ReceiptApprovalStatuses"/>); null for a bank
    /// receipt, a draft and a generated reversal source. Approved carries who and when; a rejection writes its own reversal
    /// and its <see cref="ReceiptRejectionRow"/> holds the rejecter, the reason and that reversal.
    /// </summary>
    public int? ApprovalStatus { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }

    /// <summary>
    /// FNS-D263: the <c>ManualReceiptPurposeV1</c> the preparer chose; null when nobody said. A supplier advance refund names
    /// the advance payment it pays back, and <see cref="AdvanceAmountText"/> is then the part of the money that is that refund.
    /// </summary>
    public int? Purpose { get; set; }
    public Guid? RefundsAdvanceId { get; set; }

    /// <summary>
    /// FNS-D312: the supplier return (<c>FinanceCustomerReturnCreditRow</c>) a supplier return refund pays;
    /// <see cref="AdvanceAmountText"/> is then the part of the money that pays it, and no advance.
    /// </summary>
    public Guid? RefundsReturnId { get; set; }

    /// <summary>FNS-D263 (a): who chose the purpose, and the open advances' total they confirmed for a customer receipt.</summary>
    public string? PurposeChosenBy { get; set; }
    public string? ConfirmedOpenAdvanceText { get; set; }
}

/// <summary>FNS-D206: the stored treasury kind of a receipt, a payment and their money events (default Bank).</summary>
internal static class TreasuryKinds
{
    public const int Bank = 0;
    public const int Cash = 1;
}

/// <summary>FNS-D207: the second-person state of a recorded cash receipt.</summary>
internal static class ReceiptApprovalStatuses
{
    public const int Pending = 1;
    public const int Approved = 2;
    public const int Rejected = 3;
}

/// <summary>The stored stage of a manual receipt source.</summary>
internal static class ReceiptStages
{
    public const int Draft = 0;
    public const int Recorded = 1;
}

/// <summary>
/// FIN-T05a: THE money event of a recorded manual bank receipt — one per source, by (company, source, kind), so a
/// second event for the same source is impossible even for a lost race. The bank inflow and the customer credit are
/// two READS of this one row, never two rows (card #66 5743678389 §2–§3); a distribution is not a money event.
/// Append-only. Its facts are kept apart as Ö5 keeps them: the transaction date, the value date and the recording
/// instant. The amount is the exact text that passed the Settings profile's scale; no database decimal is a scale.
/// </summary>
internal sealed class MoneyEventRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SourceId { get; set; }
    public int Kind { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public DateOnly? ValueOn { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    /// DEC-FIN-014: the POS facts of the source, copied into its ONE event (all NULL for a bank transfer). The customer
    /// credit reads <see cref="AmountText"/> (gross); a bank inflow read takes <see cref="PosBankNetAmountText"/> when
    /// set; the commission is its own fact. Still one row: a POS collection is not three money events.
    /// </summary>
    public string? PosCommissionAmountText { get; set; }
    public string? PosBankNetAmountText { get; set; }
    public int? PosCommissionBearer { get; set; }

    /// <summary>FNS-D206: the source's <see cref="TreasuryKinds"/>, copied once; the ledger reads each kind's own book.</summary>
    public int TreasuryKind { get; set; }
}

/// <summary>The stored values of <c>PosCommissionBearer</c> (the contract enum's own values).</summary>
internal static class PosCommissionBearers
{
    public const int Company = 1;
    public const int Customer = 2;
}

/// <summary>The distinct recorded and reversing manual bank receipt money-event kinds.</summary>
internal static class MoneyEventKinds
{
    public const int ManualBankReceiptRecorded = 1;

    /// <summary>
    /// FIN-T06: an immutable counter-event. Amount stays exact-positive text;
    /// the kind, source link and proposal establish reversal semantics.
    /// </summary>
    public const int ManualBankReceiptReversed = 2;

    /// <summary>
    /// DEC-FIN-016: the collection of a customer cheque or note — a bank inflow and the customer's credit at the face
    /// value, read from this one row like a recorded receipt's. A kind of its own, so FIN-T06's reversal (which reverses
    /// only an original manual receipt) refuses it: the reverse flow after collection is not decided yet.
    /// </summary>
    public const int CustomerInstrumentCollected = 3;
}

/// <summary>R47 manual outgoing bank payment, from preparation through a separately confirmed record.</summary>
internal sealed class ManualBankPaymentRow : IFinanceNumberedSource
{
    /// <summary>
    /// FNS-D150/D166: the part of this money in the advance account (customer 340 / supplier 159) at the end of its recording
    /// save, frozen once; "0" none; null unknown (not recorded yet, an unspecified purpose, or recorded before this field).
    /// </summary>
    public string? AdvanceAmountText { get; set; }

    public string? DocumentNumber { get; set; }
    public string? DocumentNumberFormatVersion { get; set; }
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public DateOnly? ValueOn { get; set; }
    public string? BankReference { get; set; }
    public string? Description { get; set; }
    public Guid? LinkedDocumentId { get; set; }
    public string? LinkedDocumentVersion { get; set; }
    public int Status { get; set; }
    public string PreparedBy { get; set; } = string.Empty;
    public DateTimeOffset PreparedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? RecordedBy { get; set; }
    public DateTimeOffset? RecordedAtUtc { get; set; }
    public bool BankResultConfirmed { get; set; }

    /// <summary>SINAN-CEVAP 7545246157: <see cref="ManualBankPaymentPurpose"/> as an int; null only for a payment saved before it.</summary>
    public int? Purpose { get; set; }

    /// <summary>FNS-D206: <see cref="TreasuryKinds"/>; a cash payment (tediye) pays from an approved cash account.</summary>
    public int TreasuryKind { get; set; }

    /// <summary>Refund cancel/reject slice: who cancelled (the preparer) or rejected (another person) the request; null otherwise.</summary>
    public string? ClosedBy { get; set; }

    public DateTimeOffset? ClosedAtUtc { get; set; }

    /// <summary>Required for a reject and for cancelling an Approved request; optional for cancelling a Draft.</summary>
    public string? ClosedReason { get; set; }
}

internal static class ManualBankPaymentStatuses
{
    public const int Draft = 0;
    public const int Approved = 1;
    public const int Recorded = 2;
    public const int Cancelled = 3;
    public const int Rejected = 4;
}

/// <summary>Exactly one append-only outgoing money event for a recorded R47 payment.</summary>
internal sealed class OutgoingMoneyEventRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid TreasuryAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public DateOnly? ValueOn { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>The recorded payment's purpose, copied once at record (SINAN-CEVAP 7545246157); null for older events.</summary>
    public int? Purpose { get; set; }

    /// <summary>FNS-D206: the payment's <see cref="TreasuryKinds"/>, copied once at record.</summary>
    public int TreasuryKind { get; set; }
}

/// <summary>
/// A Finance bank account (FS0, card #66 5731563923): exactly the fields of the reviewed
/// <c>BankAccountView</c>. Proposed (1) is neither active nor usable; Approved (2) is both, and
/// only a user other than the proposer approves it (Ö4, #66 5722637822). The display name and
/// currency never change here; nothing is deleted. It holds no balance and moves no money.
/// </summary>
internal sealed class BankAccountRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CurrencyId { get; set; }
    public string DisplayName { get; set; } = string.Empty;

    // K2 (Sinan #66 5748258299): the card. BankName and AccountType are MANDATORY for a card written
    // from now on — enforced where the card is written, not by the column, because the column also has
    // to hold the rows that already exist. Those predate K2 and carry NULL, and B3 (#66 5750700247)
    // now says what they mean: nothing here backfills, defaults or reinterprets them.
    public string? BankName { get; set; }
    public string? AccountType { get; set; }
    public string? BranchName { get; set; }
    public string? BranchCode { get; set; }

    // Normalised (no spaces, upper case) when present, so the stored value is the validated value.
    public string? Iban { get; set; }
    public string? AccountNumber { get; set; }

    /// <summary>
    /// B3: the card's own statement that it may move money. NULL is the LEGACY row and means UNDECLARED,
    /// which is refused on the money path — "Banka adı+tür+IBAN'ın dolu olması bu açık beyanın yerine
    /// geçmez". The column is nullable for exactly one reason: to carry rows written before the
    /// declaration existed, without inventing a value for them. It is required of every card written
    /// from now on, enforced where the card is written.
    /// </summary>
    public bool? MoneyMovementEligible { get; set; }

    /// <summary>
    /// D4: an IBAN change proposed on an APPROVED account, waiting for its own Ö4 approval. It lives
    /// beside the row and never in <see cref="Iban"/> until approved, so the approved value the money
    /// path reads does not move while a change is pending. All four are NULL together or set together.
    /// </summary>
    public string? PendingIban { get; set; }
    public string? PendingIbanProposedBy { get; set; }
    public DateTimeOffset? PendingIbanProposedAtUtc { get; set; }
    public string? PendingIbanReason { get; set; }

    /// <summary>
    /// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4): the account's short code, stored normalised
    /// (<see cref="Contracts.FinanceBankAccountCode"/>) and unique per company. NULL for a legacy account and for one
    /// proposed without a code; nothing backfills or invents one.
    /// </summary>
    public string? Code { get; set; }

    public int Status { get; set; }
    public long Version { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// API-30: a cash account (kasa) definition. No balance and no opening balance; it moves no money. Proposed
/// by one actor and decided (approved or rejected) once by a different actor: the database refuses a
/// decision by the proposer (<c>CK_CashAccounts_Decision</c>, binary collation). Status: 1 proposed,
/// 2 approved (active), 3 rejected, 4 passive. Nothing is deleted.
/// <para>
/// Passivation and reactivation (user decision on Issue #66, 13 November 2026) are the same two-person
/// flow: the <c>Change*</c> columns hold the LATEST state change of the account — its kind (1 passivation,
/// 2 reactivation), its state (1 pending, 2 approved, 3 rejected), who proposed it and who decided it. The
/// database refuses a change decided by its proposer and a passive account that no approved passivation
/// produced (<c>CK_CashAccounts_StateChange</c>). Earlier changes live in the audit trail and the command
/// records; the row keeps only the latest.
/// </para>
/// </summary>
internal sealed class CashAccountRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CurrencyId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public int Status { get; set; }
    public long Version { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public int? ChangeKind { get; set; }
    public int? ChangeStatus { get; set; }
    public string? ChangeProposedBy { get; set; }
    public DateTimeOffset? ChangeProposedAtUtc { get; set; }
    public string? ChangeDecidedBy { get; set; }
    public DateTimeOffset? ChangeDecidedAtUtc { get; set; }
    public string? ChangeRejectionReason { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// API-30: one accepted cash-account command attempt (ADR-011), kept beside the account rather than in
/// <see cref="FinanceCommandRow"/>, so the shared command table and its target check stay untouched.
/// (company, command, key hash) is its key; only the key's SHA-256 is kept. Append-only.
/// </summary>
internal sealed class CashAccountCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? CashAccountId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// API-85a (FNS-D27/D27a): one record of a company account's credit limit history. Kind: 1 Set (a currency
/// and an exact decimal amount text &gt; 0), 2 Remove ("no limit"; neither). Status: 1 proposed, 2 approved (the
/// account's effective record; at most one, <c>UX_PartyCreditLimits_Live</c>), 3 rejected, 4 superseded.
/// <para>
/// A direct record (<see cref="IsDirect"/>) is inserted approved by a holder of the approve authority in one
/// step (FNS-D27, FNS-D56/FNS-D57(3); no amount threshold, no second approval): its decider IS its proposer. A proposal is approved or rejected by a DIFFERENT actor (binary
/// collation, <c>CK_PartyCreditLimits_Decision</c>). An approved record takes the account's next revision
/// (<see cref="AccountRevision"/>, unique per account); <see cref="BaseRevision"/> is the account revision
/// the request named. Rows are never deleted; a newer approved record supersedes the previous one, and a
/// direct change supersedes a pending proposal.
/// </para>
/// </summary>
internal sealed class PartyCreditLimitRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public int Kind { get; set; }
    public Guid? CurrencyId { get; set; }
    public string? AmountText { get; set; }
    public int Status { get; set; }
    public bool IsDirect { get; set; }
    public long BaseRevision { get; set; }
    public long? AccountRevision { get; set; }
    public long Version { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// API-85a: one accepted credit-limit command attempt (ADR-011), kept beside the limit records like
/// <see cref="CashAccountCommandRow"/>. (company, command, key hash) is its key; only the key's SHA-256 is
/// kept. Append-only.
/// </summary>
internal sealed class PartyCreditLimitCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? PartyCreditLimitId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// API-85b (FNS-D57/D31): one revision of a collateral held for (received) or given to (API-84, later) a company
/// account. Direction: 1 received, 2 given. SourceKind: 1 Finance manual entry. Kind: 1 record, 2 change, 3 release
/// (a reverse record that repeats the previous values). Status: 1 effective (at most one per collateral,
/// <c>UX_PartyCollaterals_Live</c>), 2 superseded. <see cref="Revision"/> starts at 1 and grows by one per revision
/// (unique per collateral). The type is a Settings collateral type id with the catalog version it was recorded
/// against; the rate is never stored here (it is applied at read time). Rows are never deleted.
/// </summary>
internal sealed class PartyCollateralRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid CollateralId { get; set; }
    public long Revision { get; set; }
    public int Direction { get; set; }
    public int SourceKind { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public int Kind { get; set; }
    public Guid CollateralTypeId { get; set; }
    public string CollateralTypeVersion { get; set; } = string.Empty;
    public Guid? BankInstitutionId { get; set; }
    public string? BankSourceVersion { get; set; }
    public string? BankProofJson { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string? DocumentReference { get; set; }
    public string? ReleaseReason { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// API-85b: one accepted collateral command attempt (ADR-011), kept beside the collateral revisions like
/// <see cref="PartyCreditLimitCommandRow"/>. (company, command, key hash) is its key; only the key's SHA-256 is kept.
/// <see cref="PartyCollateralRowId"/> is the revision the command wrote (null only for a recorded refusal).
/// Append-only.
/// </summary>
internal sealed class PartyCollateralCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? PartyCollateralRowId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// One accepted command attempt (ADR-011): (company, command, key hash) is its key. The raw
/// Idempotency-Key is never stored, only its upper-case SHA-256 (§2). The actor, the canonical
/// payload hash, the answered result and the first correlation are kept, so the same key with the
/// same payload and actor replays that result, and another payload or actor is refused (§3–§4).
/// It names exactly one target: a draft or a bank account. Append-only.
/// </summary>
internal sealed class FinanceCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? DraftId { get; set; }
    public Guid? BankAccountId { get; set; }
    public Guid? ReversalProposalId { get; set; }
    public Guid? ManualBankPaymentId { get; set; }
    public Guid? FinanceAllocationId { get; set; }

    /// <summary>DEC-FIN-016: a customer cheque / note command's target (receive, status change, collection).</summary>
    public Guid? CustomerInstrumentId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// DEC-FIN-016 first release: a CUSTOMER cheque or promissory note in the company's portfolio. Its facts (kind, party,
/// serial, drawer, bank, dates, face value and currency) never change after the receipt; only its status moves, one
/// allowed step at a time (<see cref="GoymenERP.Modules.Finance.Contracts.CustomerInstrumentRules"/>), each step kept in
/// <see cref="CustomerInstrumentMovementRow"/>. Receiving it has NO money effect; its collection records one receipt
/// source (<see cref="CollectionSourceId"/>) with one money event, and that is the customer's only credit for it.
/// The face value is the exact text that passed the Settings profile's scale; no database decimal is a money scale.
/// </summary>
internal sealed class CustomerInstrumentRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public long Version { get; set; }
    public int Kind { get; set; }
    public int Status { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public string SerialNumber { get; set; } = string.Empty;
    public string Drawer { get; set; } = string.Empty;
    public string? BankName { get; set; }
    public string? BranchName { get; set; }
    public DateOnly DueOn { get; set; }
    public DateOnly ReceivedOn { get; set; }
    public Guid CurrencyId { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileVersion { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>The Finance bank account while at the bank for collection, and the one it was collected into.</summary>
    public Guid? TreasuryAccountId { get; set; }

    /// <summary>The business date of the latest status step (the receipt date until the first change).</summary>
    public DateOnly StatusChangedOn { get; set; }

    /// <summary>The recorded receipt source its collection created; set exactly once, with <c>Collected</c>.</summary>
    public Guid? CollectionSourceId { get; set; }

    /// <summary>P2-f1a: the supplier account it was endorsed to; set exactly once, with <c>Endorsed</c>, and kept after.</summary>
    public Guid? EndorseePartyId { get; set; }
    public Guid? EndorseeCompanyAccountId { get; set; }

    /// <summary>
    /// P2-f2: the opening date of an instrument recorded by the opening batch (its first movement's date); null for every
    /// instrument received in the ERP. <see cref="ReceivedOn"/> keeps the original receipt date from the file.
    /// </summary>
    public DateOnly? OpeningOn { get; set; }

    /// <summary>
    /// P2-f2: the status the opening recorded (1, 2, 4, 5 or 7), never changed afterwards; it tells what the instrument
    /// already did to its customer before the opening (<see cref="GoymenERP.Modules.Finance.Contracts.CustomerInstrumentOpening"/>).
    /// </summary>
    public int? OpeningStatus { get; set; }
    public string ReceivedBy { get; set; } = string.Empty;
    public DateTimeOffset ReceivedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// One append-only step of a customer instrument (DEC-FIN-016): the receipt (no previous status) and every later
/// status change, keyed by the instrument version it produced, so one version is one step even under a race.
/// </summary>
internal sealed class CustomerInstrumentMovementRow : IFinanceTenantRow
{
    /// <summary>FNS-D166: <see cref="GoymenERP.Modules.Finance.Contracts.FinanceOutgoingPurposeV1"/> as an int; null before it.</summary>
    public int? Purpose { get; set; }
    /// <summary>
    /// FNS-D150/D166: the part of this money in the advance account (customer 340 / supplier 159) at the end of its recording
    /// save, frozen once; "0" none; null unknown (not recorded yet, an unspecified purpose, or recorded before this field).
    /// </summary>
    public string? AdvanceAmountText { get; set; }

    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InstrumentId { get; set; }
    public long Version { get; set; }
    public int? FromStatus { get; set; }
    public int ToStatus { get; set; }
    public DateOnly OccurredOn { get; set; }
    public Guid? TreasuryAccountId { get; set; }
    public Guid? CollectionSourceId { get; set; }

    /// <summary>
    /// P2-f1a: the endorsee supplier account, only on a PARTY step — the endorsement (the customer's receivable and the
    /// supplier's debt close) and the dishonour of an endorsed instrument (both re-open). The party ledgers read it.
    /// </summary>
    public Guid? EndorseePartyId { get; set; }
    public Guid? EndorseeCompanyAccountId { get; set; }
    public string? Note { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    /// FNS-D276: the document that verifies the endorsee's collection, only on a settlement step (Endorsed →
    /// EndorsementSettled) and complete or absent; absent on an earlier (not verified) settlement and on every other step.
    /// <see cref="EvidenceReferenceKey"/> is the normalized kind + reference the company-wide reuse index holds.
    /// </summary>
    public int? EvidenceKind { get; set; }
    public string? EvidenceReference { get; set; }
    public string? EvidenceReferenceKey { get; set; }
    public DateOnly? EvidenceDocumentOn { get; set; }
    public string? EvidenceDescription { get; set; }
}

/// <summary>
/// FIN-S9 (FNS-D23): one cash, bank or party opening balance. A specialist proposes it (status 1) while the Settings opening
/// period is open; a manager other than the proposer approves (2) or rejects (3) it, once. <see cref="TargetId"/> is the
/// cash account, the bank account or the company account; <see cref="PartyId"/> and <see cref="Direction"/> (1 debit,
/// 2 credit) exist only for a party opening. The amount is exact decimal text &gt; 0. <see cref="OpeningPeriodVersion"/> is
/// the Settings period version the proposal was accepted under (the approval re-reads the period). It moves no money.
/// </summary>
internal sealed class OpeningBalanceRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int TargetKind { get; set; }
    public Guid TargetId { get; set; }
    public Guid? PartyId { get; set; }
    public Guid CurrencyId { get; set; }
    public int? Direction { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly AsOfDate { get; set; }
    public int Status { get; set; }
    public string OpeningPeriodVersion { get; set; } = string.Empty;
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public long Version { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>
    /// Q-04 B: the cash/bank opening batch (<see cref="FinanceTreasuryOpeningBatchRow"/>) whose approved line recorded this
    /// opening, and that line's source record id (DEC-MIG-001). Both NULL for an opening entered on the single-amount path.
    /// </summary>
    public Guid? SourceBatchId { get; set; }

    public string? SourceId { get; set; }
}

/// <summary>
/// FIN-S9 (FNS-D85): a reversal of an APPROVED opening balance: proposed by one person, approved or rejected by another
/// (status 1 proposed, 2 approved, 3 rejected). At most one pending or approved reversal per opening. Its approval marks the
/// opening reversed (status 4) and writes the reversal movement; a rejected one stays as history.
/// </summary>
internal sealed class OpeningBalanceReversalRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OpeningBalanceId { get; set; }
    public int Status { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string OpeningPeriodVersion { get; set; } = string.Empty;
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public long Version { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// FIN-S9 (FNS-D84, FNS-D85): the one recorded money fact of an opening balance — kind 1 the opening (written when the
/// opening is approved), kind 2 its reversal (written when the reversal is approved; the reverse side). The opening's
/// target, currency, direction and exact amount are copied; <see cref="OccurredOn"/> is the opening's AsOfDate (a
/// Europe/Istanbul business date). (company, opening, kind) is unique: a movement is never produced twice. Append-only.
/// </summary>
internal sealed class OpeningBalanceMovementRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OpeningBalanceId { get; set; }
    public int Kind { get; set; }
    public int TargetKind { get; set; }
    public Guid TargetId { get; set; }
    public Guid? PartyId { get; set; }
    public Guid CurrencyId { get; set; }
    public int? Direction { get; set; }
    public string AmountText { get; set; } = string.Empty;
    public DateOnly OccurredOn { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// FIN-S9: one accepted opening balance command attempt (ADR-011), like <see cref="CashAccountCommandRow"/>. (company,
/// command, key hash) is its key; only the key's SHA-256 is kept. <see cref="OpeningBalanceId"/> is the opening balance
/// the command wrote or decided (null only for a recorded refusal whose target does not exist). Append-only.
/// </summary>
internal sealed class OpeningBalanceCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? OpeningBalanceId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// FIN-SC47 (FNS-D87, FNS-D88): a credit account of one of the four groups (1 cash, 2 non-cash, 3 instrument and
/// factoring, 4 leasing). Proposed (1), then approved (2) or rejected (3) by another person; only the decision columns
/// ever change. The amount is exact decimal text as given.
/// </summary>
internal sealed class CreditAccountRow : IFinanceTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int CreditGroup { get; set; }
    public string LenderName { get; set; } = string.Empty;
    public string ContractReference { get; set; } = string.Empty;
    public Guid CurrencyId { get; set; }
    public string PrincipalAmountText { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public Guid? LenderPartyId { get; set; }
    public Guid? LenderCompanyPartyAccountId { get; set; }
    public long? LenderPartyVersion { get; set; }
    public long? LenderCompanyAccountVersion { get; set; }
    public string? SourceProfileJson { get; set; }
    public Guid? MoneyProfileId { get; set; }
    public long? MoneyProfileVersion { get; set; }
    public int? CurrencyScale { get; set; }
    public int Status { get; set; }
    public string ProposedBy { get; set; } = string.Empty;
    public DateTimeOffset ProposedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public long Version { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// FIN-SC47 (FNS-D93/FNS-D94): one line of a credit account's imported bank repayment plan, stored as given in the same
/// save as the proposal and never changed afterwards (append-only).
/// </summary>
internal sealed class CreditAccountInstallmentRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid CreditAccountId { get; set; }
    public int Sequence { get; set; }
    public DateOnly DueDate { get; set; }
    public string InstallmentText { get; set; } = string.Empty;
    public string PrincipalText { get; set; } = string.Empty;
    public string InterestText { get; set; } = string.Empty;
    public string BsmvText { get; set; } = string.Empty;
    public string KkdfText { get; set; } = string.Empty;
    public string? ChargesJson { get; set; }
    public string? VatText { get; set; }
}

/// <summary>ADR-011: the idempotency record of a credit account command (a terminal refusal included).</summary>
internal sealed class CreditAccountCommandRow : IFinanceTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public Guid? CreditAccountId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>Organization's company, referenced by identity only (the table is Organization's, not migrated here).</summary>
internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// E-35 / FNS-D211: the rejection of a recorded cash receipt by its approver, with the reversal it wrote in the same save.
/// One decision by one person (no proposal, no third person); the rejecter is never the recorder (FNS-D204). Immutable:
/// never updated or deleted. Readers find a rejected receipt's reversal here as they find an approved reversal proposal.
/// </summary>
internal sealed class ReceiptRejectionRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid OriginalSourceId { get; set; }
    public Guid ReversalSourceId { get; set; }
    public DateOnly OccurredOn { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RecordedBy { get; set; } = string.Empty;
    public string RejectedBy { get; set; } = string.Empty;
    public DateTimeOffset RejectedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}
