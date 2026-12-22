namespace GoymenERP.Modules.Accounting.Application.Contracts;

// B-04b (KLN-D6, D10, D12, D14, D15, D17, D19; SAT-D208, D223, D226): the Accounting-owned, versioned acceptance port through
// which a FINALISED source document (first: a sales invoice) becomes ONE draft voucher in Accounting's own tables.
// The producing lane keeps the document "waiting for Accounting" until this port answers Admitted; Accounting never
// writes the producer's tables and the producer never writes Accounting's. Accounting does not recompute an amount: it
// uses the producer's line amounts (rounding and the last-line closing of KLN-D14 / SAT-D223 are the producer's
// deterministic calculator) and only checks that they are consistent and that the voucher balances.

/// <summary>The kinds of source document this port version accepts.</summary>
public static class AccountingSourceDocumentKindsV1
{
    /// <summary>A finalised sales invoice. Key: <c>sales-invoice-accounting:{invoiceId:D}:{finalizedVersion}</c>.</summary>
    public const string SalesInvoice = "sales-invoice";

    /// <summary>FNS-D105 / KLN-D6..D19: a finalised supplier invoice, never a goods receipt.</summary>
    public const string PurchaseInvoice = "purchase-invoice";

    /// <summary>AG-067: a finalised customer return invoice; its own document, never a new version of the returned sales invoice.</summary>
    public const string SalesReturnInvoice = "sales-return-invoice";

    // AG-078: a recorded Finance movement is one document per source id and version; it carries one amount and no VAT.
    public const string PartyCashReceipt = "party-cash-receipt";
    public const string PartyPayment = "party-payment";

    /// <summary>Only the taking back of a bank receipt; the receipt itself keeps the draft a person prepares from its source.</summary>
    public const string PartyBankReceipt = "party-bank-receipt";
    public const string CustomerInstrument = "customer-instrument";
    public const string GivenInstrument = "given-instrument";
    public const string PartyOffset = "party-offset";
    public const string PartyOffsetReversal = "party-offset-reversal";

    public const string CompanyCardSpend = "company-card-spend";

    /// <summary>AG-080: a finalised supplier return invoice; its own document, never a new version of the returned purchase invoice.</summary>
    public const string SupplierReturnInvoice = "supplier-return-invoice";

    public static bool IsFinanceMovement(string? kind) => kind is PartyCashReceipt or PartyPayment or PartyBankReceipt or CustomerInstrument or GivenInstrument
        or PartyOffset or PartyOffsetReversal or CompanyCardSpend;

    /// <summary>These are received and held with their content, but no side or account is chosen until their rule is decided.</summary>
    public static bool AwaitsPostingRule(string? kind) => kind is CompanyCardSpend or SupplierReturnInvoice;

    public static string SupplierReturnInvoiceKey(Guid returnInvoiceId, long finalizedVersion) =>
        FormattableString.Invariant($"{SupplierReturnInvoice}-accounting:{returnInvoiceId:D}:{finalizedVersion}");

    /// <summary>The source record names the key, not its event: a movement published again under a new event id is the same document.</summary>
    public static string FinanceMovementKey(string kind, Guid sourceId, long sourceVersion) =>
        FormattableString.Invariant($"{kind}-accounting:{sourceId:D}:{sourceVersion}");

    /// <summary>The idempotency key a producer must use for one finalised sales invoice version.</summary>
    public static string SalesInvoiceKey(Guid invoiceId, long finalizedVersion) =>
        FormattableString.Invariant($"sales-invoice-accounting:{invoiceId:D}:{finalizedVersion}");

    public static string PurchaseInvoiceKey(Guid invoiceId, long finalizedVersion) =>
        FormattableString.Invariant($"purchase-invoice-accounting:{invoiceId:D}:{finalizedVersion}");

    public static string SalesReturnInvoiceKey(Guid customerReturnId, long finalizedVersion) =>
        FormattableString.Invariant($"sales-return-invoice-accounting:{customerReturnId:D}:{finalizedVersion}");
}

/// <summary>KLN-D11: explicit source-line purpose; neither the account nor the purpose is inferred from a product name.</summary>
public static class AccountingPurchaseLinePurposesV1
{
    public const string ProductionInput = "production-input";
    public const string Resale = "resale";
    public const string Service = "service";
    public const string Expense = "expense";

    public static bool IsKnown(string? purpose) => purpose is ProductionInput or Resale or Service or Expense;
}

/// <summary>
/// The four amounts of one invoice, as exact decimal text (dot separator, no sign, no grouping). Payable is
/// net + VAT − withholding (KLN-D6); the producer states it, Accounting only checks it.
/// </summary>
public sealed record AccountingSourceDocumentTotalsV1(string Net, string Vat, string Withholding, string Payable);

/// <summary>
/// One invoice line, in the FUNCTIONAL currency (TL equivalent at the invoice's own fixed rate, SAT-D226 — Accounting
/// never fetches a rate). <paramref name="VatRateCode"/> is the line's VAT-rate group (an exemption or 0% is its own
/// group, SAT-D223). <paramref name="ItemType"/>, <paramref name="LinePurpose"/> and <paramref name="IsExport"/> are the
/// optional selectors the posting account mapping uses to pick the revenue account (KLN-D7, D11, D18).
/// </summary>
public sealed record AccountingSourceDocumentLineV1(
    int LineNumber,
    string? ItemType,
    string? LinePurpose,
    bool? IsExport,
    string? VatRateCode,
    string Net,
    string Vat,
    string Withholding,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccountingSourceDocumentQuantityProofV1? QuantityProof = null);

/// <summary>
/// AG-078: what only a Finance movement carries. <paramref name="TreasuryKind"/> is <c>cash</c> or <c>bank</c> with its exact account for
/// a receipt or payment and <c>card</c> for a card spend; <paramref name="Step"/> is an instrument's status step. <paramref name="ReversesSourceId"/> names the source a
/// counter record takes back. The owner profile is audit evidence only, never a mapping key.
/// </summary>
public sealed record AccountingFinanceDocumentV1(
    string? TreasuryKind,
    Guid? TreasuryAccountId,
    string? Step,
    Guid? ReversesSourceId,
    string? ReversesSourceVersion,
    string? OwnerProfileId,
    string? OwnerProfileVersion,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccountingFinanceCardSpendV1? Card = null);

/// <summary>AG-078: what a company card paid: an expense item, or a supplier's payable. Kept so its rule can be applied later.</summary>
public sealed record AccountingFinanceCardSpendV1(string Kind, Guid? ExpenseItemId, Guid? PayablePartyId, Guid? PayableOpenItemId);

/// <summary>
/// One admission offer. <paramref name="CompanyId"/> and <paramref name="ActorId"/> are the caller's server context (the owner
/// fences them against its own context). <paramref name="SourceActorId"/> is the user who FINALISED the document
/// (KLN-D10, tracked as the source actor; KLN-D17: that user cannot approve the voucher). <paramref name="SourceDocumentId"/> is the
/// stable id the producer generated once at finalisation. The idempotency key is
/// <see cref="AccountingSourceDocumentKindsV1.SalesInvoiceKey"/>; the same key with a different document content is refused,
/// never replayed. <paramref name="ExchangeRate"/> is the invoice's single fixed rate for a foreign-currency invoice and null for
/// a TL invoice; <paramref name="DocumentTotals"/> are in the invoice currency and <paramref name="FunctionalTotals"/> in TL
/// (equal when the rate is null). The correlation ids and the actor are the call's context, not the document's content.
/// </summary>
public sealed record AccountingSourceDocumentAdmissionRequestV1(
    Guid CompanyId,
    string ActorId,
    string CorrelationId,
    string? CausationId,
    string IdempotencyKey,
    string DocumentKind,
    Guid SourceDocumentId,
    Guid InvoiceId,
    long FinalizedVersion,
    Guid SourceActorId,
    Guid PartyId,
    Guid CurrencyId,
    string? ExchangeRate,
    DateOnly DocumentDate,
    DateOnly? DueDate,
    AccountingSourceDocumentTotalsV1 DocumentTotals,
    AccountingSourceDocumentTotalsV1 FunctionalTotals,
    IReadOnlyList<AccountingSourceDocumentLineV1> Lines,
    string? OfficialInvoiceNo = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccountingFinanceDocumentV1? Finance = null);

/// <summary>What Accounting answered. Only <see cref="Admitted"/> moves the producer's ledger to admitted.</summary>
public enum AccountingSourceDocumentAdmissionOutcomeV1
{
    /// <summary>Accounting could not answer (fail-closed: no authority measurement, a failed read or a lost race). Nothing is known; re-drive.</summary>
    Unavailable = 0,

    /// <summary>One draft voucher exists for the key (first admission or replay).</summary>
    Admitted = 1,

    /// <summary>Accounting did not create a voucher. <see cref="AccountingSourceDocumentAdmissionAnswerV1.Retryable"/> says whether the same key may succeed later.</summary>
    Refused = 2,
}

/// <summary>
/// The answer. <paramref name="Reason"/> is a stable code of at most
/// <see cref="AccountingSourceDocumentAdmissionAnswerV1.ReasonMaximumLength"/> characters
/// (<see cref="AccountingSourceDocumentAdmissionReasonsV1"/>). <paramref name="Retryable"/> is true for a refusal that is
/// waiting on Accounting's own configuration (an account mapping: "eşleme bekliyor") — the producer re-drives the SAME key
/// after Accounting has configured it; a content refusal is final for that key (a changed invoice is a new finalised
/// version). <paramref name="Parked"/> is true when Accounting durably holds the waiting document WITH its frozen content and can
/// retry it itself: the delivery is then complete and must not hold back the events behind it.
/// </summary>
public sealed record AccountingSourceDocumentAdmissionAnswerV1(
    AccountingSourceDocumentAdmissionOutcomeV1 Outcome,
    string Reason,
    Guid? VoucherDraftId,
    bool IsReplay,
    bool Retryable,
    bool Parked = false)
{
    public const int ReasonMaximumLength = 64;

    public static AccountingSourceDocumentAdmissionAnswerV1 Unavailable { get; } =
        new(AccountingSourceDocumentAdmissionOutcomeV1.Unavailable, AccountingSourceDocumentAdmissionReasonsV1.Unavailable,
            null, false, true);

    public static AccountingSourceDocumentAdmissionAnswerV1 Admitted(Guid voucherDraftId, bool isReplay) =>
        new(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, AccountingSourceDocumentAdmissionReasonsV1.Admitted,
            voucherDraftId, isReplay, false);

    public static AccountingSourceDocumentAdmissionAnswerV1 Refused(string reason, bool isReplay = false, bool retryable = false) =>
        new(AccountingSourceDocumentAdmissionOutcomeV1.Refused, reason, null, isReplay, retryable);
}

/// <summary>The stable reason codes (each at most 64 characters).</summary>
public static class AccountingSourceDocumentAdmissionReasonsV1
{
    public const string SourceCancelled = "source_invoice_cancelled";
    public const string Admitted = "admitted";
    public const string Unavailable = "unavailable";

    /// <summary>The caller's authority was not granted. A setup or grant gap, never an Accounting decision.</summary>
    public const string AuthorityDenied = "authority_denied";

    public const string RequestInvalid = "request_invalid";
    public const string DocumentKindUnsupported = "document_kind_unsupported";
    public const string IdempotencyKeyInvalid = "idempotency_key_invalid";

    /// <summary>The key (or the invoice version) was used with another document content.</summary>
    public const string IdempotencyConflict = "idempotency_conflict";

    public const string DocumentInvalid = "document_invalid";
    public const string AmountInvalid = "amount_invalid";
    public const string TotalsMismatch = "totals_mismatch";
    public const string ExchangeRateInvalid = "exchange_rate_invalid";
    public const string LineInvalid = "line_invalid";
    public const string WithholdingExceedsVat = "withholding_exceeds_vat";
    public const string MappingQueryInvalid = "mapping_query_invalid";
    public const string VoucherUnbalanced = "voucher_unbalanced";

    /// <summary>No active, effective or complete account mapping answers a line yet (eşleme bekliyor). Retryable.</summary>
    public const string MappingPending = "mapping_pending";

    /// <summary>
    /// The mapping separates export revenue and the document does not say whether the line is an export. The general (domestic) account is
    /// not used in its place. Retryable.
    /// </summary>
    public const string ExportUnknownPending = "export_unknown_pending";

    /// <summary>Two mapping rows answer equally specifically (eşleme bekliyor until configuration is fixed). Retryable.</summary>
    public const string MappingAmbiguous = "mapping_ambiguous";

    /// <summary>
    /// AG-067: a return's reported total differs from its own net + VAT - withholding (SAT-D292 (5) prorates each amount separately) and
    /// the rule for that difference is not decided. No voucher is made; retryable, so the same event can be admitted once it is.
    /// </summary>
    public const string ReturnTotalDifferencePending = "return_total_difference_pending";

    /// <summary>
    /// AG-067: the return carries no lines, so its VAT accounts cannot be selected and nothing is posted from its totals. Retryable: a
    /// later offer of the same return version that differs only by carrying the lines continues this waiting admission.
    /// </summary>
    public const string ReturnLinesPending = "return_lines_pending";

    /// <summary>
    /// AG-067: the last partial return carries a negative rounding residue (for example 0.05 VAT returned as 6 x 0.01 leaves -0.01) and
    /// the rule for booking it is not decided. No voucher is made; retryable.
    /// </summary>
    public const string ReturnResiduePending = "return_residue_pending";

    /// <summary>
    /// FNS-D150: a sale or customer return with withheld VAT has no approved counter account for the withheld part yet. No voucher is
    /// made with the withheld VAT left out; retryable.
    /// </summary>
    public const string WithholdingCounterPending = "withholding_counter_pending";

    /// <summary>AG-078: Finance has no documented TL amount for a foreign-currency movement; none is estimated. Retryable.</summary>
    public const string FinanceTlPending = "finance_tl_pending";

    /// <summary>
    /// AG-078: a counter record of a Finance movement. Its counter voucher follows the original's own reversal path, so no second one is
    /// made here; the record stays visible. Retryable.
    /// </summary>
    public const string FinanceReversalPending = "finance_reversal_pending";

    /// <summary>AG-078/AG-080: the sides and accounts of this document kind are not decided. Held with its content; retryable.</summary>
    public const string PostingRulePending = "posting_rule_pending";
}

public enum AccountingSourceDocumentAuthorityDecisionV1
{
    /// <summary>No measurement is composed. Fail closed.</summary>
    Unavailable = 0,
    Denied = 1,
    Allowed = 2,
}

/// <param name="Decision">The fresh measurement.</param>
/// <param name="PermissionCode">The permission that was measured (audit envelope); no grant is declared here.</param>
/// <param name="RoleCodes">The caller's role codes for the audit envelope.</param>
public sealed record AccountingSourceDocumentAuthorityAnswerV1(
    AccountingSourceDocumentAuthorityDecisionV1 Decision,
    string PermissionCode,
    IReadOnlyCollection<string> RoleCodes)
{
    public static AccountingSourceDocumentAuthorityAnswerV1 Unavailable { get; } =
        new(AccountingSourceDocumentAuthorityDecisionV1.Unavailable, string.Empty, []);

    public static AccountingSourceDocumentAuthorityAnswerV1 Denied { get; } =
        new(AccountingSourceDocumentAuthorityDecisionV1.Denied, string.Empty, []);
}

/// <summary>
/// Host-owned fresh authority measurement for one admission (the Finance <c>IFinanceInvoiceOpenItemAdmissionAuthorityV1</c>
/// pattern): for a sales invoice the host measures the PRODUCER's finalisation permission (e.g. <c>sales.invoices.finalize</c>)
/// company-wide for the caller. No permission string and no grant is declared by Accounting here, and an unmapped
/// composition stays unavailable (the port answers <see cref="AccountingSourceDocumentAdmissionOutcomeV1.Unavailable"/>).
/// </summary>
public interface IAccountingSourceDocumentAdmissionAuthorityV1
{
    Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(
        Guid companyId,
        string actorId,
        string documentKind,
        Guid sourceDocumentId,
        CancellationToken cancellationToken);
}

/// <summary>
/// The Accounting side of B-04b. It writes ONE draft voucher (and its lines) to Accounting's own tables and never anything of
/// the producer. Declared in <c>Application.Contracts</c> and versioned (V1): the producer's host adapts its own
/// port to this one; Sales' code does not reference Accounting. Synchronous and idempotent.
/// <list type="bullet">
/// <item>The same key and content never produces a second voucher: it replays the first answer.</item>
/// <item>A missing, inactive, not-yet-effective or ambiguous account mapping is fail-closed: no voucher, a retryable
/// <see cref="AccountingSourceDocumentAdmissionOutcomeV1.Refused"/> with the waiting row visible to Accounting
/// ("eşleme bekliyor"). The account is never guessed.</item>
/// <item>A date without an OPEN period still admits the draft (KLN-D15: not refused); it carries no period until one
/// is open and the approval binds it ("dönem bekliyor").</item>
/// <item>A content refusal is recorded once and replayed for the key (the content of a finalised version is immutable).</item>
/// </list>
/// Not an HTTP surface; no permission is registered and no grant is made here.
/// </summary>
public interface IAccountingSourceDocumentAdmissionPortV1
{
    Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitAsync(
        AccountingSourceDocumentAdmissionRequestV1 request,
        CancellationToken cancellationToken = default);
}
