using GoymenERP.BuildingBlocks.Certificates;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

internal interface IPurchasingTenantRow
{
    Guid CompanyId { get; }
}

internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// The request header (talep, §7.2); only Status, Version, UpdatedAtUtc, SourcingVersion and the A1-1 decision facts
/// (SubmittedBy, Approved*, Rejected*, RejectionReason) and the A1-1b withdrawal facts (Withdrawn*, WithdrawalReason) move
/// after the first commit. SourcingVersion moves with every
/// order approval that binds to this request, so two approvals against the same request — or an approval and a
/// rejection (No.161 §1) — collide on the row version and the loser measures again. CreatedBy is the preparer and
/// SubmittedBy the submitter: the makers no decision may come from (ALS-D2); they are also the only actors a
/// withdrawal may come from (ALS-D46, ALS-D47).
/// </summary>
internal sealed class PurchaseRequestRow : IPurchasingTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public long SourcingVersion { get; set; }
    public DateOnly EffectiveOn { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string? SubmittedBy { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public string? RejectedBy { get; set; }
    public DateTimeOffset? RejectedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public string? WithdrawnBy { get; set; }
    public DateTimeOffset? WithdrawnAtUtc { get; set; }
    public string? WithdrawalReason { get; set; }
}

/// <summary>
/// One request line: the product (with the Product owner's answered version), the Settings unit and the exact quantity.
/// A1-2 (plan API-02): the optional source — SourceKind (1 Stock, 2 Sales, 3 Production) with the source record's opaque
/// identity (SourceDocumentId, SourceDocumentLineId); all three null for a manual line. Written once with the line.
/// </summary>
internal sealed class PurchaseRequestLineRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid RequestId { get; set; }
    public int LineNo { get; set; }
    public Guid LineId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductVersion { get; set; } = string.Empty;
    public Guid UnitId { get; set; }
    public bool UnitIsKilogram { get; set; }

    /// <summary>B2c-2: the quantity is a service measure (saat; <c>QuantityUnit.Measure</c>), never kilograms or whole pieces.</summary>
    public bool UnitIsMeasure { get; set; }
    public decimal Quantity { get; set; }
    public int? SourceKind { get; set; }
    public Guid? SourceDocumentId { get; set; }
    public Guid? SourceDocumentLineId { get; set; }

    /// <summary>ALS-D169: the material certificate the line asks for; written once with the line.</summary>
    public string CertificateRequest { get; set; } = MaterialCertificateRequestsV1.NotSpecified;
}

/// <summary>
/// The order header (the commitment towards one supplier); only Status, Version and UpdatedAtUtc move after the first commit,
/// and A1-3's cancellation facts (CancelledBy, CancelledAtUtc, CancellationReason) with the Approved → Cancelled move (No.161 §2).
/// A2a-1 (TEK-01): the order's currency as the Settings money profile snapshot (CurrencyId, CurrencyCode, MoneyProfileId,
/// MoneyProfileVersion, MoneyScale) — all five or none, written once with the order. A2a-1c (ALS-D72): UnitPriceScale, the profile's
/// unit-price scale for the purchasing order operation — only with a currency, null for an order recorded before A2a-1c or a profile
/// that answered none.
/// </summary>
internal sealed class PurchaseOrderRow : IPurchasingTenantRow
{
    /// <summary>ALS-D115: the append-only supplier/price history; null for an order never revised.</summary>
    public string? SupplierRevisionHistoryJson { get; set; }
    public string? CurrentPreparedBy { get; set; }
    public string? DocumentNumber { get; set; }
    public long? DocumentNumberFormatVersion { get; set; }
    public long? DocumentNumberSequence { get; set; }
    public DateTimeOffset? DocumentNumberCancelledAtUtc { get; set; }
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SupplierPartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid? SourceRequestId { get; set; }
    public int Status { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public DateOnly EffectiveOn { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string? CancelledBy { get; set; }
    public DateTimeOffset? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }

    /// <summary>A2a-5a (ALS-D3): the approver (never <see cref="CreatedBy"/>) and the approval time; null for a Draft and for an order approved before A2a-5a.</summary>
    public string? ApprovedBy { get; set; }
    public DateTimeOffset? ApprovedAtUtc { get; set; }
    public Guid? CurrencyId { get; set; }
    public string? CurrencyCode { get; set; }
    public Guid? MoneyProfileId { get; set; }
    public long? MoneyProfileVersion { get; set; }
    public int? MoneyScale { get; set; }
    public int? UnitPriceScale { get; set; }

    /// <summary>
    /// KLN-D130: the Draft's current rejection mark — the last rejection only (who, when, why); all three or none, never the
    /// preparer (binary comparison). Cleared by any later change or the preparer's resubmission.
    /// </summary>
    public string? RejectedBy { get; set; }
    public DateTimeOffset? RejectedAtUtc { get; set; }
    public string? RejectionReason { get; set; }

    /// <summary>KLN-D130: the append-only rejection/resubmission history the rebuild replays (a JSON array); null for an order never rejected.</summary>
    public string? ApprovalReturnHistoryJson { get; set; }

    /// <summary>ALS-D9: the append-only approved revisions the rebuild replays (a JSON array); null for an order never revised.</summary>
    public string? RevisionHistoryJson { get; set; }
}

/// <summary>
/// One order line with its shares as stored totals (§7.2, §13): Ordered is the first commitment, Technical the
/// part moved into technical lines, Accepted the accepted share, Cancelled (A1-3, No.161 §2) the unaccepted remainder
/// cancelled with the order, Closed (API-11, F-017 §3.6) the unaccepted remainder closed by a short-delivery closure (zero again
/// after an explicit reopening). DefinitiveReturned is a supplier return without replacement, not newly open supply;
/// committed = Ordered − Technical and remaining = committed − Accepted − Cancelled − Closed − DefinitiveReturned are derived
/// (master INV-006). The request binding (SourceRequestLineId) is the share this supplier takes.
/// A2a-1 (ALS-D5): the general line's manual price (UnitPrice, PriceUnitId, DiscountPercent or DiscountAmount), all null for a line
/// without a price ("fiyat bekliyor", ALS-D18) and always null on a technical line; written once with the line. A2a-2 (ALS-D38,
/// ALS-D75): the maturity surcharge (DeferralPercent or DeferralAmount), only beside a unit price above 0; written once with the price.
/// </summary>
internal sealed class PurchaseOrderLineRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid OrderId { get; set; }
    public int LineNo { get; set; }
    public Guid LineId { get; set; }
    public int Kind { get; set; }
    public Guid? ParentLineId { get; set; }
    public Guid? SourceRequestLineId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductVersion { get; set; } = string.Empty;
    public Guid UnitId { get; set; }
    public bool UnitIsKilogram { get; set; }

    /// <summary>B2c-2: the quantity is a service measure (saat; <c>QuantityUnit.Measure</c>); only on a service line.</summary>
    public bool UnitIsMeasure { get; set; }

    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09, Issue #1189 7560369948 item 4): the line buys a service (HZM) card — no goods receipt, no stock
    /// entry, no theoretical kg; the incoming invoice binds it directly (<c>InvoiceServiceLineBindings</c>). Written once.
    /// </summary>
    public bool IsService { get; set; }
    public decimal Ordered { get; set; }
    public decimal Technical { get; set; }
    public decimal Accepted { get; set; }
    public decimal Cancelled { get; set; }
    public decimal Closed { get; set; }
    public decimal DefinitiveReturned { get; set; }
    public bool ReceiptClosureRevived { get; set; }

    /// <summary>AG-177 (ALS-D114): the accepted quantity above the commitment that the overdelivery rule let through; zero otherwise.</summary>
    public decimal AcceptedExcess { get; set; }
    public decimal? UnitPrice { get; set; }
    public Guid? PriceUnitId { get; set; }
    public decimal? DiscountPercent { get; set; }
    public decimal? DiscountAmount { get; set; }
    public decimal? DeferralPercent { get; set; }
    public decimal? DeferralAmount { get; set; }

    /// <summary>
    /// AK-3 (SAT-D437): the theoretical kg per piece recorded at the first approval, with the Product owner's evidence fingerprint;
    /// both or neither, only on a piece (UnitIsKilogram = 0) general line. Written once, never backfilled.
    /// </summary>
    public decimal? TheoreticalKilogramsPerUnit { get; set; }
    public string? TheoreticalKilogramsSourceVersion { get; set; }

    /// <summary>ALS-D169: the material certificate the line asks the supplier for; written once with the line.</summary>
    public string CertificateRequest { get; set; } = MaterialCertificateRequestsV1.NotSpecified;
    public bool CertificateFromRequest { get; set; }
}

/// <summary>ADR-011 attempt record (the Sales shape): the key hash, the content hash, the actor, the outcome and the result (a request, an order or a refusal).</summary>
internal sealed class PurchaseAttemptRow : IPurchasingTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;
    public int Outcome { get; set; }
    public Guid? RequestId { get; set; }
    public Guid? OrderId { get; set; }
    /// <summary>The immutable API-44/API-60 result; success and refusal share this attempt's unique key.</summary>
    public Guid? ReceiptAdjustmentId { get; set; }
    public Guid? ReceiptAdjustmentBatchId { get; set; }
    public string? RefusalJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}
