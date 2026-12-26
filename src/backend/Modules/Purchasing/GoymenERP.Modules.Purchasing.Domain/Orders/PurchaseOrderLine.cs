using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

public enum PurchaseOrderLineKind
{
    /// <summary>The first commitment as ordered; may be broken down into technical lines.</summary>
    General = 1,

    /// <summary>A slice carved out of a general line; its quantity is already counted there.</summary>
    Technical = 2,
}

/// <summary>
/// One line of a purchase order. For a general line <see cref="Quantity"/> is the first
/// commitment and <see cref="TechnicalQuantity"/> the part already moved into technical lines,
/// so its own commitment is the difference. For a technical line the quantity is the slice.
/// Accepted and remaining are shares (§7.2), never physical stock.
/// <para>
/// Every share bound is decided by <see cref="PurchaseOrder"/>; the checks in this class are a
/// second, defensive guard and report <see cref="PurchasingRuleCodes.InternalInvariant"/> so
/// they are never mistaken for the aggregate's rule.
/// </para>
/// </summary>
public sealed class PurchaseOrderLine
{
    private bool closureReopenedByReceiptAdjustment;
    internal PurchaseOrderLine(Guid id, Guid productId, Guid unitId, Quantity quantity, PurchaseOrderLineKind kind,
        Guid? parentLineId, Guid? sourceRequestLineId, PurchaseOrderLinePrice? price = null, bool isService = false,
        string certificateRequest = MaterialCertificateRequestsV1.NotSpecified, bool certificateFromRequest = false)
    {
        Price = price;
        IsService = isService;
        CertificateRequest = certificateRequest;
        CertificateFromRequest = certificateFromRequest;
        Id = id;
        ProductId = productId;
        UnitId = unitId;
        Quantity = quantity;
        Kind = kind;
        ParentLineId = parentLineId;
        SourceRequestLineId = sourceRequestLineId;
        TechnicalQuantity = Quantity.Zero(quantity.Unit);
        AcceptedQuantity = Quantity.Zero(quantity.Unit);
        CancelledQuantity = Quantity.Zero(quantity.Unit);
        ClosedQuantity = Quantity.Zero(quantity.Unit);
        DefinitiveReturnQuantity = Quantity.Zero(quantity.Unit);
        AcceptedExcessQuantity = Quantity.Zero(quantity.Unit);
        InvoicedServiceQuantity = Quantity.Zero(quantity.Unit);
    }

    public Guid Id { get; }
    public Guid ProductId { get; }

    /// <summary>The Settings unit this line is in (identity only); a technical line keeps its general line's unit.</summary>
    public Guid UnitId { get; }

    public Quantity Quantity { get; }

    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4 "Mal kabul atlansın"; KIM-D67, KIM-D108, KIM-D125):
    /// the line buys a service (HZM) card. It has no goods receipt and no stock entry (<see cref="PurchaseOrder.RecordAcceptance"/>
    /// refuses it), is never future stock supply and needs no theoretical kg; the incoming invoice closes it. Set once with the line
    /// from the Product owner's answer, never changed.
    /// </summary>
    public bool IsService { get; }

    /// <summary>
    /// ALS-D169: the material certificate this line asks the supplier for (<see cref="MaterialCertificateRequestsV1"/>), written once
    /// with the line; a technical line carries its general line's.
    /// </summary>
    public string CertificateRequest { get; private set; }

    /// <summary>ALS-D169: nobody chose <see cref="CertificateRequest"/> on this order; it was taken from the bound request line.</summary>
    public bool CertificateFromRequest { get; private set; }

    /// <summary>ALS-D9: an approved revision chose it; it no longer comes from the request line.</summary>
    internal void ReviseCertificate(string code) => (CertificateRequest, CertificateFromRequest) = (code, false);

    /// <summary>AG-031 (ALS-D141): what a service or expense line is, chosen by the preparer; null while not chosen and on a goods line.</summary>
    public PurchaseOrderLineApprovalKind? ApprovalKind { get; private set; }

    /// <summary>AG-031: the department of a <see cref="PurchaseOrderLineApprovalKind.Department"/> line (identity only).</summary>
    public Guid? DepartmentId { get; private set; }

    /// <summary>AG-031 (ALS-D140): the line was rejected while the order's other lines were approved; its whole quantity is cancelled.</summary>
    public bool IsDropped { get; private set; }

    internal void Drop()
    {
        CancelRemainder();
        IsDropped = true;
    }

    internal void Classify(PurchaseOrderLineApprovalKind kind, Guid? departmentId) => (ApprovalKind, DepartmentId) = (kind, departmentId);

    public PurchaseOrderLineKind Kind { get; }
    public Guid? ParentLineId { get; }
    public Guid? SourceRequestLineId { get; }

    /// <summary>
    /// A2a-1 (ALS-D5, ALS-D18): the line's manual price in the order's currency, or null — "fiyat bekliyor". Written once with
    /// the line, then explicitly cleared/re-entered for a supplier revision (ALS-D115); a technical line never carries one (its quantity is priced on
    /// its general line).
    /// </summary>
    public PurchaseOrderLinePrice? Price { get; private set; }

    internal void ReplaceSupplierRevisionPrice(PurchaseOrderLinePrice? price) => Price = price;

    /// <summary>
    /// AK-3 (SAT-D437): the theoretical kg per piece recorded at the order's first approval; only a piece general line carries one,
    /// null before approval, on a kilogram line and on a technical slice (it reads its general line's).
    /// </summary>
    public PurchaseOrderLineTheoreticalKilograms? TheoreticalKilograms { get; private set; }

    /// <summary>True for a piece-unit general line, the only kind that needs a theoretical kg snapshot before approval.</summary>
    public bool NeedsTheoreticalKilograms => Kind == PurchaseOrderLineKind.General && Quantity.Unit == QuantityUnit.Piece && !IsService;

    internal void RecordTheoreticalKilograms(PurchaseOrderLineTheoreticalKilograms snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!NeedsTheoreticalKilograms || TheoreticalKilograms is not null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.TheoreticalKilogramsNotApplicable,
                "Teorik kg/adet yalnız henüz kaydı olmayan adetli genel satıra yazılır.");
        }

        TheoreticalKilograms = snapshot;
    }

    /// <summary>General lines only: the part already carved into technical lines.</summary>
    public Quantity TechnicalQuantity { get; private set; }

    public Quantity AcceptedQuantity { get; private set; }

    /// <summary>ALS-D91: an unmarked supplier return is no longer accepted and does not reopen future supply.</summary>
    public Quantity DefinitiveReturnQuantity { get; private set; }

    /// <summary>
    /// AG-177 (ALS-D114): the accepted quantity above this line's commitment that the overdelivery rule let through (silently, with a
    /// warning or by its own approval). Always exactly the amount by which the shares pass the commitment, so the remainder is
    /// zero while it is positive and undoing a receipt takes the excess back first.
    /// </summary>
    public Quantity AcceptedExcessQuantity { get; private set; }

    public bool ReceiptClosureRevived => closureReopenedByReceiptAdjustment;

    /// <summary>A1-3 (No.161 §2): the not-yet-accepted remainder cancelled with the order (zero until then).</summary>
    public Quantity CancelledQuantity { get; private set; }

    /// <summary>
    /// API-11 (ALIS_F017 v1 §2/§3.6, ALS-D10/D12/D87): the not-yet-accepted remainder closed with the line's short-delivery closure
    /// (eksik teslim kapanışı) — a separate axis from <see cref="CancelledQuantity"/>; an explicit API-11 reopening clears it.
    /// Receipt adjustment revival preserves this historic share and opens only the net undone acceptance.
    /// On a technical slice it is the slice's part of its general line's closure.
    /// </summary>
    public Quantity ClosedQuantity { get; private set; }

    /// <summary>API-11: the general line's current closure (who, when, why), or null while the line is open.</summary>
    public PurchaseOrderLineClosure? Closure { get; private set; }

    /// <summary>
    /// API-11: the general line's latest closure or reopening (who, when, why, which direction), or null when it has none; a technical
    /// slice has none. The store records each new one as the line's closure history and its outbox message.
    /// </summary>
    public PurchaseOrderLineClosureChange? LastClosureChange { get; private set; }

    /// <summary>API-11: true while the line (or, for a technical slice, its general line) is closed.</summary>
    public bool IsClosed => !closureReopenedByReceiptAdjustment && (Closure is not null || !ClosedQuantity.IsZero);

    /// <summary>What this line itself still commits to: ordered minus technical slices.</summary>
    public Quantity CommittedQuantity => Quantity.Subtract(TechnicalQuantity);

    /// <summary>
    /// Committed (plus the accepted excess, AG-177) minus accepted minus cancelled minus closed minus definitive returned: the future supply still expected
    /// on this line (master INV-006, ALIS_F017 v1 section2, API-11/API-44/API-60).
    /// </summary>
    public Quantity RemainingQuantity => CommittedQuantity.Add(AcceptedExcessQuantity).Subtract(AcceptedQuantity).Subtract(CancelledQuantity)
        .Subtract(ClosedQuantity).Subtract(DefinitiveReturnQuantity);

    /// <summary>
    /// SINAN-CEVAP 7581557712 (#1189, "Evet, faturasız kalan kapansın"): the quantity incoming invoices already bound to this service
    /// (HZM) line, given by the owner store under the order's line locks just before a remainder cancel or a line closure; zero
    /// otherwise and on a goods line. It is not stored on the line: the invoice bindings are its source.
    /// </summary>
    public Quantity InvoicedServiceQuantity { get; private set; }

    /// <summary>
    /// SINAN-CEVAP 7581557712: what a remainder cancel or a line closure moves — the remainder, less the invoiced part of a service
    /// line (6 of 10 saat invoiced → 4). The invoiced part stays committed, so the line ends complete at the invoiced quantity and its
    /// invoice cap (ordered − cancelled − closed) equals what was invoiced.
    /// </summary>
    public Quantity UninvoicedRemainder => RemainingQuantity.Subtract(InvoicedServiceQuantity);

    internal void BindInvoicedServiceQuantity(Quantity invoiced)
    {
        if (!IsService || Kind != PurchaseOrderLineKind.General || invoiced.Unit != Quantity.Unit || invoiced.IsGreaterThan(RemainingQuantity))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: faturalanan hizmet miktarı satırın kalanını aşıyor veya hizmet satırına ait değil.");
        }

        InvoicedServiceQuantity = invoiced;
    }

    /// <summary>
    /// A3 API-30 (ALS-D33): the line's current delivery schedule (termin dilimleri), empty until one is recorded; its slices sum to
    /// <see cref="Quantity"/>. Only <see cref="PurchaseOrder.SetLineDeliverySchedule"/> replaces it, always as a whole set.
    /// </summary>
    public IReadOnlyList<PurchaseOrderDeliverySlice> DeliverySchedule { get; private set; } = [];

    /// <summary>AG-177: the order version that recorded the current schedule (the slice rows' version); zero while there is none.</summary>
    public long DeliveryScheduleVersion { get; private set; }

    internal void ReplaceDeliverySchedule(IReadOnlyList<PurchaseOrderDeliverySlice> slices, long scheduleVersion)
    {
        if (Kind != PurchaseOrderLineKind.General || slices.Count == 0
            || slices.Aggregate(Quantity.Zero(Quantity.Unit), (sum, slice) => sum.Add(slice.Quantity)).Value != Quantity.Value)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: termin dilimleri genel satırın sipariş miktarına eşit değil.");
        }

        DeliverySchedule = slices.ToArray();
        DeliveryScheduleVersion = scheduleVersion;
    }

    internal void AddTechnicalSlice(Quantity slice)
    {
        var next = TechnicalQuantity.Add(slice);
        if (next.Add(AcceptedQuantity).Add(CancelledQuantity).Add(ClosedQuantity).Add(DefinitiveReturnQuantity).IsGreaterThan(Quantity))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: teknik kırılımlar ve kabul edilen pay ilk taahhüdü aşıyor.");
        }

        TechnicalQuantity = next;
    }

    /// <summary>Adds the share; <paramref name="excess"/> is the part above the remainder that the aggregate already let through.</summary>
    internal void AddAcceptedShare(Quantity accepted, Quantity? excess = null)
    {
        var next = AcceptedQuantity.Add(accepted);
        var nextExcess = excess is { } above ? AcceptedExcessQuantity.Add(above) : AcceptedExcessQuantity;
        if (next.Add(CancelledQuantity).Add(ClosedQuantity).Add(DefinitiveReturnQuantity).IsGreaterThan(CommittedQuantity.Add(nextExcess)))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: kabul edilen pay taahhüdü aşıyor.");
        }

        AcceptedQuantity = next;
        AcceptedExcessQuantity = nextExcess;
        TightenAcceptedExcess();
    }

    /// <summary>The excess the given shares leave above the commitment; zero when they fit.</summary>
    internal Quantity ExcessOver(Quantity accepted, Quantity returned)
    {
        var shares = accepted.Add(CancelledQuantity).Add(ClosedQuantity).Add(returned);
        return shares.IsGreaterThan(CommittedQuantity) ? shares.Subtract(CommittedQuantity) : Quantity.Zero(Quantity.Unit);
    }

    /// <summary>The excess is never kept beyond what the shares use, so a reopened or undone share returns to the remainder once.</summary>
    private void TightenAcceptedExcess() => AcceptedExcessQuantity = ExcessOver(AcceptedQuantity, DefinitiveReturnQuantity);

    /// <summary>A1-3: the line's whole remainder becomes its cancelled share (zero when nothing remains); only the aggregate calls it.</summary>
    internal void CancelRemainder()
    {
        // ALS-D92: after revival only the newly opened remainder is cancelled again.
        // SINAN-CEVAP 7581557712: a service line's invoiced part is not cancelled.
        CancelledQuantity = CancelledQuantity.Add(UninvoicedRemainder);
    }

    /// <summary>
    /// API-11: the line's whole remainder becomes its closed share (zero allowed on a technical slice whose remainder is already
    /// gone); a general line also records <paramref name="closure"/>, a technical slice passes null. Only the aggregate calls it.
    /// </summary>
    internal void CloseRemainder(PurchaseOrderLineClosure? closure)
    {
        if (IsClosed || (closure is null) != (Kind == PurchaseOrderLineKind.Technical))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: satır zaten kapalı veya kapanış kaydı satır türüyle uyuşmuyor.");
        }

        // SINAN-CEVAP 7581557712: a service line's invoiced part is not closed.
        ClosedQuantity = ClosedQuantity.Add(UninvoicedRemainder);
        Closure = closure;
        closureReopenedByReceiptAdjustment = false;
        if (closure is not null)
        {
            LastClosureChange = new PurchaseOrderLineClosureChange(true, closure.ClosedBy, closure.ClosedAtUtc, closure.Reason);
        }
    }

    /// <summary>
    /// API-11 reopening (ALS-D10): the closed share returns to the remainder and the closure record is cleared; a general line records
    /// <paramref name="reopening"/>, a technical slice passes null. Released future allocations do not come back (ALIS_F017 v1 §3.6,
    /// author reading, closed direction). Only the aggregate calls it.
    /// </summary>
    internal void Reopen(PurchaseOrderLineClosureChange? reopening)
    {
        var general = Kind == PurchaseOrderLineKind.General;
        if ((general && (!IsClosed || reopening is null || reopening.Closed)) || (!general && reopening is not null))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: kapalı olmayan satır yeniden açılamaz veya yeniden açma kaydı satır türüyle uyuşmuyor.");
        }

        ClosedQuantity = Quantity.Zero(Quantity.Unit);
        TightenAcceptedExcess();
        Closure = null;
        closureReopenedByReceiptAdjustment = false;
        if (reopening is not null)
        {
            LastClosureChange = reopening;
        }
    }

    internal void ApplyReceiptAdjustment(Quantity undone, Quantity newlyAccepted, bool definitiveReturn)
    {
        var accepted = AcceptedQuantity.Subtract(undone).Add(newlyAccepted);
        var returned = definitiveReturn ? DefinitiveReturnQuantity.Add(undone) : DefinitiveReturnQuantity;
        ApplyReceiptAdjustmentTotals(accepted, returned);
    }

    internal void ApplyReceiptAdjustmentTotals(Quantity accepted, Quantity returned)
    {
        // AG-177: a correction keeps at most the excess already let through; it never adds a new one.
        if (ExcessOver(accepted, returned).IsGreaterThan(AcceptedExcessQuantity))
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: kabul düzeltmesinin payları taahhüdü aşıyor.");
        AcceptedQuantity = accepted;
        DefinitiveReturnQuantity = returned;
        TightenAcceptedExcess();
    }

    internal void ReviveReceiptClosure() => closureReopenedByReceiptAdjustment = true;
}
