namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>Every Sales table row is a tenant row of the company that owns the draft (ADR-002).</summary>
internal interface ISalesTenantRow
{
    Guid CompanyId { get; }
}

/// <summary>Organization's company, referenced by id only; the table is Organization's (excluded from Sales's migrations).</summary>
internal sealed class OrganizationCompanyReference
{
    public Guid Id { get; set; }
}

/// <summary>
/// One row per company: the technical draft-number counter. Bumped with every stored draft, so
/// two drafts racing for a number cannot both commit (concurrency token). Not an official document
/// sequence (Ö8): no gap-free guarantee is given or claimed.
/// </summary>
internal sealed class DraftNumberRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public long Next { get; set; }
    public long Version { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}

/// <summary>
/// The stored draft header with its owner snapshots. Its lines are append-only; the header changes
/// only along the internal approval axis (SALES-A1: <see cref="ApprovalState"/> and the approval
/// facts, with the version and the update time) — nothing else moves.
/// </summary>
internal sealed class DraftRow : ISalesTenantRow
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string DocumentNo { get; set; } = string.Empty;
    public int Kind { get; set; }
    public int State { get; set; }
    public int Revision { get; set; }
    public long Version { get; set; }
    public byte[] RowVersion { get; set; } = [];

    /// <summary>SALES-A1: 1 Preparing, 2 PendingApproval, 3 Approved, 4 Rejected; D2: 5 Withdrawn (<c>InternalApprovalState</c>); the facts follow the state (check constraint).</summary>
    public int ApprovalState { get; set; }
    public string? SubmittedBy { get; set; }
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAtUtc { get; set; }
    public string? RejectionReason { get; set; }
    public bool CustomerAcceptanceRequired { get; set; }
    public int? CustomerAcceptedRevision { get; set; }
    public string? CustomerAcceptedBy { get; set; }
    public DateTimeOffset? CustomerAcceptedAtUtc { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public DateOnly? RequestedDeliveryDate { get; set; }
    public string? Note { get; set; }

    public Guid? DeliveryAddressId { get; set; }
    public string? DeliveryAddressVersion { get; set; }
    public Guid? ContactId { get; set; }
    public string? ContactVersion { get; set; }
    public Guid? ResponsibleId { get; set; }
    public string? ResponsibleVersion { get; set; }
    public Guid? PaymentTermsId { get; set; }
    public string? PaymentTermsVersion { get; set; }
    public Guid? SourceStrategyId { get; set; }
    public string? SourceStrategyVersion { get; set; }
    public Guid? PackageId { get; set; }
    public string? PackageVersion { get; set; }

    /// <summary>API-04 (SAT-D27): the Identity user who is the order's sales owner; null = none. Set or changed only by a header revision.</summary>
    public Guid? SalesOwnerUserId { get; set; }

    /// <summary>API-04 (DEC-SAL-008): the order's due terms as JSON (<c>SalesDueTermsJson</c>); null = none. Set or changed only by a header revision.</summary>
    public string? DueTermsJson { get; set; }

    /// <summary>MOD-03 → Sales (SAT-D140/D147): the order's buyer tax situation as JSON (<c>SalesTaxJson</c>); null = written before the tax wiring.</summary>
    public string? BuyerTaxJson { get; set; }

    /// <summary>SAT-D175 (EK25): the "fason" flag of an incoming subcontract service order; written once at create, never changed.</summary>
    public bool IsSubcontractService { get; set; }

    /// <summary>YOL-D259: the old system's order number this order carries over (null on a normal order).</summary>
    public string? LegacyOrderNo { get; set; }

    public string MoneyOperation { get; set; } = string.Empty;
    public Guid MoneyProfileId { get; set; }
    public string MoneyProfileVersion { get; set; } = string.Empty;
    public DateOnly MoneyEffectiveOn { get; set; }
    public bool MoneyIsActive { get; set; }
    public DateOnly MoneyEffectiveFrom { get; set; }
    public DateOnly? MoneyEffectiveThrough { get; set; }
    public int MoneyScale { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    /// No 162: the quote this order was converted from and the quote revision whose price/quantity snapshot it carries; null
    /// for an order created directly. Written once with the order (UX_Drafts_SourceQuoteId: one order per quote), never changed.
    /// </summary>
    public Guid? SourceQuoteId { get; set; }
    public int? SourceQuoteRevision { get; set; }
}

/// <summary>One stored line with the Product and Settings owners' snapshots as answered. Append-only.</summary>
internal sealed class DraftLineRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int LineNo { get; set; }
    public Guid LineId { get; set; }

    public Guid ProductId { get; set; }
    public string ProductVersion { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public DateOnly ProductEffectiveOn { get; set; }

    public Guid? StockUnitCompanyId { get; set; }
    public Guid? StockUnitId { get; set; }
    public Guid? StockUnitProfileId { get; set; }
    public string? StockUnitProfileVersion { get; set; }
    public Guid SalesUnitCompanyId { get; set; }
    public Guid SalesUnitId { get; set; }
    public Guid SalesUnitProfileId { get; set; }
    public string SalesUnitProfileVersion { get; set; } = string.Empty;
    public Guid OrderUnitBindingCompanyId { get; set; }
    public Guid OrderUnitBindingUnitId { get; set; }
    public Guid OrderUnitBindingProfileId { get; set; }
    public string OrderUnitBindingProfileVersion { get; set; } = string.Empty;

    public Guid OrderUnitCompanyId { get; set; }
    public Guid OrderUnitId { get; set; }
    public string OrderUnitCode { get; set; } = string.Empty;
    public string OrderUnitDimensionCode { get; set; } = string.Empty;
    public Guid OrderUnitProfileId { get; set; }
    public string OrderUnitProfileVersion { get; set; } = string.Empty;
    public bool OrderUnitIsKilogram { get; set; }
    public int OrderUnitProfileScale { get; set; }
    public int OrderUnitScale { get; set; }
    public bool OrderUnitIsActive { get; set; }
    public DateOnly OrderUnitEffectiveFrom { get; set; }
    public DateOnly? OrderUnitEffectiveThrough { get; set; }

    public decimal Quantity { get; set; }
    public string QuantityText { get; set; } = string.Empty;
    public DateOnly? RequestedDeliveryDate { get; set; }
    public string? Note { get; set; }
    public string? UnitPrice { get; set; }
    public Guid? PriceUnitId { get; set; }
    public string? DiscountPercent { get; set; }
    /// <summary>AT-018 / AT-021: the line's price-list reference and visible adjustments (JSON), null when it has none.</summary>
    public string? PricingJson { get; set; }

    /// <summary>MOD-03 → Sales (SAT-D93/D139): the line's tax snapshot (JSON, <c>SalesTaxJson</c>); null = none ("kaynak yok").</summary>
    public string? TaxJson { get; set; }

    /// <summary>SAT-D176 (EK25): the Product owner's item type confirmed for a subcontract service order's line ("Service"); null otherwise.</summary>
    public string? ItemType { get; set; }

    /// <summary>SAT-D167 (EK24): the revision a line revision added this line in; null = the line came with the create. Written once.</summary>
    public int? AddedInRevision { get; set; }

    /// <summary>SAT-D167: the revision a line revision removed (passivated) this line in; null while active. Null → value once.</summary>
    public int? RemovedInRevision { get; set; }

    /// <summary>SAT-D167: for a line removed by a product change, the replacing line's id; set together with the removal only.</summary>
    public Guid? ReplacedByLineId { get; set; }

    /// <summary>
    /// SAT-D211 (EK36): the revision whose rejection reverted this line's removal (the line is active again); set only together
    /// with that reinstatement (RemovedInRevision R → null, ReinstatedInRevision → R).
    /// </summary>
    public int? ReinstatedInRevision { get; set; }
    /// <summary>SAT-D556: the line's certificate request (one of the four shared codes; older rows read "NotSpecified").</summary>
    public string CertificateRequest { get; set; } = GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified;
}

/// <summary>One requested delivery slice of a line. Append-only.</summary>
internal sealed class DraftDeliverySliceRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int LineNo { get; set; }
    public int SliceNo { get; set; }
    public Guid SliceId { get; set; }
    public Guid OrderUnitId { get; set; }
    public decimal Quantity { get; set; }
    public string QuantityText { get; set; } = string.Empty;
    public DateOnly RequestedDeliveryDate { get; set; }
}

/// <summary>
/// The ADR-011 attempt record: (company, command name, uppercase SHA-256 of the trimmed idempotency
/// key) is the attempt identity — the raw key is never stored; the canonical request hash is its
/// content, and the actor is stored to be compared, never only kept. Written with the draft in the
/// same save; a replay reads it first. Append-only.
/// </summary>
internal sealed class DraftAttemptRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public string CommandName { get; set; } = string.Empty;
    public string IdempotencyKeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public string ActorId { get; set; } = string.Empty;

    /// <summary>1 = a stored draft (<see cref="DraftId"/> set); 2 = a recorded terminal refusal (<see cref="RefusalJson"/> set) — ADR-011 §7.</summary>
    public int Outcome { get; set; }
    public Guid? DraftId { get; set; }
    public string? RefusalJson { get; set; }
    public string? ResultJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
}

/// <summary>
/// K3 Head B (Sinan 5748258299): an APPROVED revision archived the moment its price or discount was
/// changed — the approval facts, the money profile it was approved under, who archived it and when.
/// Written in the same save as the draft's advance to the next revision. Append-only, never changed.
/// </summary>
internal sealed class DraftRevisionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string SubmittedBy { get; set; } = string.Empty;
    public DateTimeOffset SubmittedAtUtc { get; set; }
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAtUtc { get; set; }
    public Guid MoneyProfileId { get; set; }
    public string MoneyProfileVersion { get; set; } = string.Empty;
    public int MoneyScale { get; set; }
    public DateTimeOffset ArchivedAtUtc { get; set; }
    public string ArchivedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>DEC-SAL-002: why this approved revision was superseded (the quantity revision's reason); null when a price revision archived it.</summary>
    public string? Reason { get; set; }
}

/// <summary>
/// API-04 (DEC-SAL-002): the header of an archived approved revision as it was approved — customer (party + account), currency,
/// delivery address and contact references, sales owner and due terms. One per archived revision (the migration backfilled the
/// archives written before it from the then never-revised header). Append-only, never changed.
/// </summary>
internal sealed class DraftRevisionHeaderRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public Guid PartyId { get; set; }
    public Guid CompanyAccountId { get; set; }
    public Guid CurrencyId { get; set; }
    public Guid? DeliveryAddressId { get; set; }
    public string? DeliveryAddressVersion { get; set; }
    public Guid? ContactId { get; set; }
    public string? ContactVersion { get; set; }
    public Guid? SalesOwnerUserId { get; set; }
    public string? DueTermsJson { get; set; }

    /// <summary>MOD-03 → Sales: the buyer tax situation the revision was approved with (JSON); null = archived before the tax wiring.</summary>
    public string? BuyerTaxJson { get; set; }

    /// <summary>SAT-D175 (EK25): the order's "fason" flag as the revision was approved (false for every archive before the flag).</summary>
    public bool IsSubcontractService { get; set; }
}

/// <summary>A line of an archived approved revision: identity, quantity text and the commercial fields exactly as they were. Append-only.</summary>
internal sealed class DraftRevisionLineRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public int LineNo { get; set; }
    public Guid LineId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductVersion { get; set; } = string.Empty;
    public Guid OrderUnitId { get; set; }
    public string QuantityText { get; set; } = string.Empty;
    public string? UnitPrice { get; set; }
    public Guid? PriceUnitId { get; set; }
    public string? DiscountPercent { get; set; }
    /// <summary>AT-018 / AT-021: the line's price-list reference and visible adjustments (JSON), null when it has none.</summary>
    public string? PricingJson { get; set; }

    /// <summary>MOD-03 → Sales: the line's tax snapshot as it was approved (JSON); null = none.</summary>
    public string? TaxJson { get; set; }
    /// <summary>SAT-D556: the line's certificate request (one of the four shared codes; older rows read "NotSpecified").</summary>
    public string CertificateRequest { get; set; } = GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified;
}

/// <summary>
/// DEC-SAL-003: one recorded delivery-schedule change of a draft (append-only). Schedule 0 is the draft's own rows as
/// created and is never written here; a change is the next number, with who changed it, when, the draft version it
/// produced and the header's requested date after it. Never modified, never deleted.
/// </summary>
internal sealed class DraftDeliveryScheduleRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int ScheduleNo { get; set; }
    public DateOnly? RequestedDeliveryDate { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public DateTimeOffset ChangedAtUtc { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// DEC-SAL-003: the complete dates of one recorded schedule, one row per line (<see cref="SliceNo"/> 0: the line's own
/// requested date, nullable) and one per existing slice (<see cref="SliceNo"/> &gt;= 1: the slice id and its date, the
/// quantity untouched). Append-only; the existing line and slice rows are never rewritten.
/// </summary>
internal sealed class DraftDeliveryScheduleDateRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int ScheduleNo { get; set; }
    public int LineNo { get; set; }
    public int SliceNo { get; set; }
    public Guid? SliceId { get; set; }
    public DateOnly? RequestedDeliveryDate { get; set; }
}

/// <summary>
/// Partial delivery (user decision 2026-09-30): one requested remainder change of a partly delivered line (append-only): its
/// number on the order, the revision it was asked against, the line (number + client id), the kind (1 Cancel / 2 Revise), the
/// line's quantity text when asked, the requested quantity (Revise only, the text verbatim), the reason, who asked and when,
/// the delivery owner's loaded / shipped / delivered totals at the request, and the draft version the request produced. The
/// decision is its own row (<see cref="DraftRemainderDecisionRow"/>): nothing here is ever rewritten.
/// </summary>
internal sealed class DraftRemainderChangeRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int ChangeNo { get; set; }
    public int Revision { get; set; }
    public int LineNo { get; set; }
    public Guid LineId { get; set; }
    public int Kind { get; set; }
    public string OrderedQuantityText { get; set; } = string.Empty;
    public decimal? RequestedQuantity { get; set; }
    public string? RequestedQuantityText { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string RequestedBy { get; set; } = string.Empty;
    public DateTimeOffset RequestedAtUtc { get; set; }
    public decimal LoadedQuantity { get; set; }
    public decimal ShippedQuantity { get; set; }
    public decimal DeliveredQuantity { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// Partial delivery: the decision on one remainder change (append-only, at most one per change): the outcome (2 Approved /
/// 3 Rejected), who decided and when, the rejection reason, and for an approval the line's resulting quantity (value + text)
/// and the delivery owner's totals read afresh at the approval; the draft version the decision produced.
/// </summary>
internal sealed class DraftRemainderDecisionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int ChangeNo { get; set; }
    public int Outcome { get; set; }
    public string DecidedBy { get; set; } = string.Empty;
    public DateTimeOffset DecidedAtUtc { get; set; }
    public string? Reason { get; set; }
    public decimal? ResultQuantity { get; set; }
    public string? ResultQuantityText { get; set; }
    public decimal? LoadedQuantity { get; set; }
    public decimal? ShippedQuantity { get; set; }
    public decimal? DeliveredQuantity { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// DEC-SAL-005 / AT-007: the recorded cancellation of an approved order (append-only, at most one per draft): the revision
/// cancelled, who, when, why, the draft version it produced, and the impact preview the user confirmed (its token and each
/// category's status, as JSON). Never modified, never deleted; the draft's other rows stay as they were.
/// </summary>
internal sealed class DraftCancellationRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string CancelledBy { get; set; } = string.Empty;
    public DateTimeOffset CancelledAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long DraftVersion { get; set; }
    public string ImpactToken { get; set; } = string.Empty;
    public string ImpactJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    /// B2c-3 (SINAN-CEVAP #1189 7592231410 item 4): the quantity of each service line on active invoices at the cancellation, as a
    /// JSON array of <c>{ lineId, quantity }</c> (exact invariant text) — only that part stays invoiceable. Null when none.
    /// </summary>
    public string? InvoicedServiceLinesJson { get; set; }
}

/// <summary>
/// SAT-D115 (EK14): one recorded customer rejection of an internally approved revision (append-only, at most one per revision):
/// the revision, who recorded it, when, why, the draft version it produced and the correlation. Never modified, never deleted;
/// the order continues on the revision the customer last accepted.
/// </summary>
internal sealed class DraftCustomerRejectionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string RejectedBy { get; set; } = string.Empty;
    public DateTimeOffset RejectedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// F-018 / plan S1 (FNS-D27(3), ASSUMPTION-SAT-RISK-1): one recorded credit limit warning of an order (append-only; at most one
/// per draft version): the order's revision, the draft version the warned submit / approve produced, the command, the outcome
/// (1 Over, 2 Unavailable), the category (1 OverLimit, 2 CreditLimitNotSet, 3 SourceUnavailable), who and when (UTC and the
/// Europe/Istanbul business day of the check), the risk read contract and the correlation. No amount. Never modified, never
/// deleted; retention follows the general audit policy.
/// </summary>
internal sealed class DraftRiskWarningRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public long DraftVersion { get; set; }
    public int Revision { get; set; }
    public string Command { get; set; } = string.Empty;
    public int Outcome { get; set; }
    public int Category { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public DateOnly CheckBusinessDay { get; set; }
    public string RiskSourceContract { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D30 / SAT-D213 (EK37): one recorded over-delivery approval of one order line (append-only; numbered per line): the line
/// (identity and position), its approval number, the realization basis revision and its measured quantity text, the shipped total
/// the approval covers (exact text of the line's order unit), who approved it, when, the draft version it produced and the
/// correlation. Never modified, never deleted; a larger shipped total needs the next approval (SAT-D213).
/// </summary>
internal sealed class DraftOverDeliveryApprovalRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public Guid LineId { get; set; }
    public int LineNo { get; set; }
    public int ApprovalNo { get; set; }
    public int BasisRevision { get; set; }
    public string Ordered { get; set; } = string.Empty;
    public string ApprovedShipped { get; set; } = string.Empty;
    public string ApprovedBy { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAtUtc { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D17 / SAT-D168 (EK24, EK37): one recorded closure of one order line with a shortfall (append-only; at most one per line):
/// the line (identity and position), the realization basis revision and its measured quantity text, the shipped total at the
/// closure and the remainder counted as cancelled (exact text of the line's order unit), the SAT-D15 band of the shortfall
/// (<see cref="GoymenERP.Modules.Sales.Domain.Drafts.DeliveryToleranceBand"/> as its number), who closed it, when, the draft
/// version it produced and the correlation. Never modified, never deleted; a closed line cannot ship again (SAT-D215).
/// </summary>
internal sealed class DraftLineClosureRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public Guid LineId { get; set; }
    public int LineNo { get; set; }
    public int BasisRevision { get; set; }
    public string Ordered { get; set; } = string.Empty;
    public string ShippedAtClosure { get; set; } = string.Empty;
    public string CancelledRemainder { get; set; } = string.Empty;
    public int Band { get; set; }
    public string ClosedBy { get; set; } = string.Empty;
    public DateTimeOffset ClosedAtUtc { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D252..SAT-D255 (EK50) / API-11: one recorded source plan of one order line at one save (append-only; the current plan of
/// a line is its row with the highest <see cref="DraftVersion"/>): the line (identity and position), the line quantity the parts
/// were balanced against, the locked (delivered at the save, attributed to no source) part, the stock part derived from the
/// Inventory allocation, the entered production / purchasing / subcontract parts (kilograms, decimal(18,3)), whether an open
/// linked supply warning was confirmed, who saved it, when, the draft version it produced and the correlation. Never modified,
/// never deleted.
/// </summary>
internal sealed class DraftSourcePlanLineRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public long DraftVersion { get; set; }
    public Guid LineId { get; set; }
    public int LineNo { get; set; }
    public decimal LineQuantity { get; set; }
    public decimal LockedQuantity { get; set; }
    public decimal StockQuantity { get; set; }
    public decimal ProductionQuantity { get; set; }
    public decimal PurchasingQuantity { get; set; }
    public decimal SubcontractQuantity { get; set; }
    public bool LinkedSupplyConfirmed { get; set; }
    public string SavedBy { get; set; } = string.Empty;
    public DateTimeOffset SavedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// No 30 / SAT-D12: the recorded force-closure of an approved order (append-only, at most one per draft): the revision closed,
/// who, when, why, the draft version it produced, the impact preview the user confirmed (its token and each category's status
/// and blocking flag, as JSON) and every line's closed remainder (ordered, shipped, closed remainder as exact text, as JSON).
/// Never modified, never deleted; the draft's other rows (its line quantities included) stay as they were.
/// </summary>
internal sealed class DraftForceClosureRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string ClosedBy { get; set; } = string.Empty;
    public DateTimeOffset ClosedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long DraftVersion { get; set; }
    public string ImpactToken { get; set; } = string.Empty;
    public string ImpactJson { get; set; } = string.Empty;
    public string LinesJson { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D538 (Soru 12): the recorded conversion of an approved credit order to cash (append-only, at most one per draft, never
/// undone): the revision converted, who, when, the required reason and the draft version it produced. Never modified, never
/// deleted (the migration's trigger refuses it); the draft's other rows stay as they were.
/// </summary>
/// <summary>
/// YOL-D259 (A8): one old order line's claim by one ERP order line. At most ONE active claim per (company, old order no, old line
/// no) — the filtered unique index is the race-free rule; the order's cancellation sets <see cref="IsActive"/> to false, the
/// only change the trigger allows (append-only otherwise).
/// </summary>
internal sealed class DraftLegacyLineClaimRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public Guid LineId { get; set; }
    public string LegacyOrderNo { get; set; } = string.Empty;
    public string LegacyLineNo { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTimeOffset ClaimedAtUtc { get; set; }
}

internal sealed class DraftCashConversionRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string ConvertedBy { get; set; } = string.Empty;
    public DateTimeOffset ConvertedAtUtc { get; set; }
    public string Reason { get; set; } = string.Empty;
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}

/// <summary>
/// SAT-D32: the recorded USER closure of a "kapanmaya hazır" order (append-only, at most one per draft): the revision closed,
/// who, when and the draft version it produced. No reason (SAT-D215) and no remainder. Never modified, never deleted; the
/// draft's other rows stay as they were. A draft carries this row OR a force-closure row, never both (the store's restore).
/// </summary>
internal sealed class DraftUserClosureRow : ISalesTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid DraftId { get; set; }
    public int Revision { get; set; }
    public string ClosedBy { get; set; } = string.Empty;
    public DateTimeOffset ClosedAtUtc { get; set; }
    public long DraftVersion { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
}
