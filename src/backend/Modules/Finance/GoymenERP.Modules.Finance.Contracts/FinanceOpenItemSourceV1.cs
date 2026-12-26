namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>
/// Canonical owner identity for approved external/official invoice-installment rows. A future
/// native invoice producer must reuse this identity instead of minting a second open item.
/// The carrier (CSV/Excel/native) is deliberately not part of the identity.
/// </summary>
public static class FinanceOpenItemSourceKinds
{
    /// <summary>A sales (outgoing) official invoice installment: a receivable (SAT-D85).</summary>
    public const string ApprovedOfficialInvoiceInstallment = "official.invoice-installment.v1";
    public const string OfficialInvoiceInstallmentDocument = "official-invoice-installment";

    /// <summary>
    /// A purchase (incoming) official invoice installment: a payable (MOD-15, MOD-04, ALS-D7). Reserved here so the
    /// direction is fixed by the kind; its producer (the Purchasing invoice finalisation port) comes with MOD-04.
    /// </summary>
    public const string ApprovedOfficialIncomingInvoiceInstallment = "official.incoming-invoice-installment.v1";

    // W5-MIGRASYON/CUTOVER P2-e (YOL-D52, YOL-D81): opening items from an approved open item opening batch. Each kind fixes
    // its direction (the database checks the pair): an unpaid invoice keeps its document's direction; an advance or an
    // overpayment not yet tied to an invoice runs the other way (a customer's advance is the company's debt to the
    // customer, Tekdüzen 340; an advance given to a supplier is the supplier's debt to the company, 159).

    /// <summary>An unpaid customer invoice at the opening date (Mikro 120): a receivable.</summary>
    public const string OpeningReceivableInvoice = "opening.receivable-invoice.v1";

    /// <summary>An unpaid supplier invoice at the opening date (Mikro 320): a payable.</summary>
    public const string OpeningPayableInvoice = "opening.payable-invoice.v1";

    /// <summary>An advance received from a customer, not yet tied to an invoice: a payable to the customer.</summary>
    public const string OpeningCustomerAdvance = "opening.customer-advance.v1";

    /// <summary>A customer's overpayment not yet tied to an invoice: a payable to the customer.</summary>
    public const string OpeningCustomerOverpayment = "opening.customer-overpayment.v1";

    /// <summary>An advance given to a supplier, not yet tied to an invoice: a receivable from the supplier.</summary>
    public const string OpeningSupplierAdvance = "opening.supplier-advance.v1";

    /// <summary>An overpayment to a supplier not yet tied to an invoice: a receivable from the supplier.</summary>
    public const string OpeningSupplierOverpayment = "opening.supplier-overpayment.v1";

    /// <summary>
    /// P2-e3 (YOL-D115, SINAN-CEVAP 7654029844): the receivable behind a customer cheque dishonoured or a note protested before
    /// the opening and still on hand (<c>KarsiliksizEvrak</c> in the open receivables file): its document number is the
    /// instrument's serial number and its due date the dishonour / protest day. A receivable, shown apart from invoice
    /// receivables, allocatable like any open receivable. The opening Bounced / Protested instrument itself writes no party row
    /// (documentary risk only); this item is the receivable, recorded once.
    /// </summary>
    public const string OpeningDishonouredInstrumentReceivable = "opening.dishonoured-instrument-receivable.v1";

    /// <summary>
    /// P2-f2 (SINAN-CEVAP 7591553851 item 2): the customer receivable an opening instrument had closed (in the portfolio, at
    /// the bank or endorsed at the opening), re-opened when that instrument is dishonoured or returned: a receivable with its
    /// due date and aging, allocatable like any open receivable. Written once, by the status change, from its movement.
    /// </summary>
    public const string OpeningInstrumentReopenedReceivable = "opening.instrument-reopened-receivable.v1";
}

public sealed record FinanceOpenItemSourceReference(
    Guid BatchId,
    string BatchVersion,
    string BatchChecksum);

public sealed record ApprovedFinanceOpenItemSourceRow(
    Guid OpenItemId,
    Guid SourceDocumentId,
    Guid SourceInstallmentId,
    string SourceVersion,
    string DocumentKind,
    Guid PartyId,
    Guid CompanyAccountId,
    Guid CurrencyId,
    string Amount,
    DateOnly? DueOn);

/// <summary>
/// Canonical output of the still-external approved-file adapter. This contract does not define a
/// file layout, parse a file, approve a mapping or grant authority.
/// </summary>
public sealed record ApprovedFinanceOpenItemSourceBatch(
    Guid BatchId,
    Guid CompanyId,
    string BatchVersion,
    string BatchChecksum,
    IReadOnlyList<ApprovedFinanceOpenItemSourceRow> Rows);

public interface IApprovedFinanceOpenItemSourcePort
{
    Task<ReadResult<ApprovedFinanceOpenItemSourceBatch>> GetApprovedAsync(
        FinanceContext context,
        FinanceOpenItemSourceReference source,
        CancellationToken cancellationToken);
}

/// <summary>
/// One company-scoped page of approved canonical batches that an authenticated user may select.
/// The page is produced by the trusted official-file adapter; it is not an upload contract and
/// does not let a browser assert that a file, mapping or invoice is approved.
/// </summary>
public sealed record ApprovedFinanceOpenItemSourcePage(
    Guid CompanyId,
    IReadOnlyList<ApprovedFinanceOpenItemSourceBatch> Items,
    string? NextCursor);

/// <summary>
/// Read side of the approved-file adapter. Implementations must return only batches whose actual
/// carrier checksum and mapping approval were verified outside Finance. Finance validates every
/// returned canonical batch again before exposing it and re-reads the selected batch on admission.
/// </summary>
public interface IApprovedFinanceOpenItemSourceCatalogPort
{
    Task<ReadResult<ApprovedFinanceOpenItemSourcePage>> ListApprovedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken);
}

/// <summary>
/// Host-owned fresh authority measurement. No permission string or grant is declared here; an
/// unmapped production composition must remain unavailable.
/// </summary>
public interface IFinanceOpenItemSourceAuthority
{
    Task<PermissionDecision> CheckAsync(
        FinanceContext context,
        Guid batchId,
        CancellationToken cancellationToken);
}

public sealed record FinanceOpenItemAdmissionResult(
    CommandOutcome Outcome,
    IReadOnlyList<Guid> OpenItemIds,
    bool IsReplay,
    string OriginalCorrelationId,
    IReadOnlyList<ValidationIssue> Issues,
    // YOL-D259: an invoice dated on or before the opening cut-off is refused; the company's live opening invoice lines of
    // the same Cari and side that could be the same document are listed so the producer can show them. Absent otherwise.
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<FinanceOpeningInvoiceCandidateV1>? OpeningCandidates = null);

/// <summary>YOL-D259: a live opening invoice line shown with a refused pre-cut-off admission (no Cari name, no TL value).</summary>
public sealed record FinanceOpeningInvoiceCandidateV1(Guid BatchId, int LineNumber, string DocumentNumber, DateOnly DocumentDate,
    string CurrencyCode, string OriginalAmount, string OutstandingAmount);

public interface IFinanceOpenItemSourceAdmissionService
{
    Task<FinanceOpenItemAdmissionResult> AdmitAsync(
        FinanceContext context,
        CommandMetadata metadata,
        FinanceOpenItemSourceReference source,
        CancellationToken cancellationToken);
}

public interface IFinanceOpenItemSourceSelectionService
{
    Task<ReadResult<ApprovedFinanceOpenItemSourcePage>> ListApprovedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken);
}
