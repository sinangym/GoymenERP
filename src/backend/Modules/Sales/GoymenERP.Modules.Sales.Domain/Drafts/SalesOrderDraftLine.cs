using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Sales.Domain.Quantities;

namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// One requested delivery slice of a line: a client-owned stable identity, the line's unit, a
/// positive quantity and a date-only requested delivery date. A slice is a plan, never a delivery.
/// </summary>
public sealed record DeliverySlice(Guid SliceId, Quantity Quantity, string QuantityText, DateOnly RequestedDeliveryDate);

/// <summary>
/// One line of a sales order draft: the product as the Product owner answered it, the order unit
/// as the Settings owner answered it, the exact ordered quantity, and the optional requested
/// delivery plan. Built only through <see cref="SalesOrderDraft.AddLine"/>, which is the single
/// authority for every rule; the checks kept here are a second guard that reports
/// <see cref="SalesRuleCodes.InternalInvariant"/>.
/// </summary>
public sealed class SalesOrderDraftLine
{
    private readonly List<DeliverySlice> slices;

    public SalesOrderDraftLine(Guid id, int lineNo, ProductSnapshot product, UnitProfileSnapshot orderUnit,
        Quantity quantity, string quantityText, DateOnly? requestedDeliveryDate, string? note,
        CommercialDraftFields commercial, IReadOnlyList<DeliverySlice> slices, SalesLineTaxSnapshot? tax = null, string? itemType = null,
        string? certificateRequest = null)
    {
        Id = Identity.Require(id, nameof(id));
        LineNo = lineNo >= 1 ? lineNo : throw new ArgumentOutOfRangeException(nameof(lineNo));
        Product = product ?? throw new ArgumentNullException(nameof(product));
        OrderUnit = orderUnit ?? throw new ArgumentNullException(nameof(orderUnit));
        if (quantity.IsZero)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satır miktarı sıfır olamaz (iç değişmez).");
        }

        Quantity = quantity;
        QuantityText = string.IsNullOrWhiteSpace(quantityText)
            ? throw new ArgumentException("Miktar metni boş olamaz.", nameof(quantityText))
            : quantityText;
        RequestedDeliveryDate = requestedDeliveryDate;
        Note = note;
        Commercial = commercial ?? throw new ArgumentNullException(nameof(commercial));
        Tax = tax;
        ItemType = itemType;
        // SAT-D556: a line stored before the field (or added without a choice) reads "Belirtilmedi"; an unknown code is an invariant error.
        CertificateRequest = certificateRequest ?? MaterialCertificateRequestsV1.NotSpecified;
        if (!MaterialCertificateRequestsV1.IsKnown(CertificateRequest))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satırın sertifika talebi tanınmıyor (iç değişmez).");
        }
        ArgumentNullException.ThrowIfNull(slices);
        this.slices = [.. slices];
        var planned = this.slices.Aggregate(Quantity.Zero(quantity.Unit), (sum, slice) => sum.Add(slice.Quantity));
        if (planned.IsGreaterThan(quantity))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Dilimler satır miktarını aşıyor (iç değişmez).");
        }
    }

    /// <summary>The client-owned line identity, generated once when the line was added and kept across retries (#257, R3).</summary>
    public Guid Id { get; }

    public int LineNo { get; }

    public ProductSnapshot Product { get; }

    /// <summary>
    /// B2c-1/B2c-2b (SINAN-CEVAP on Issue #1189 7560369948, 7567469098): a service (HZM) line — the Product owner named no stock
    /// unit. It moves no stock, has no margin, floor or discount-exception control and needs no dispatch.
    /// </summary>
    public bool IsServiceLine => Product.StockUnit is null;

    public UnitProfileSnapshot OrderUnit { get; }

    /// <summary>The exact ordered quantity in the order unit's dimension; extra decimals were refused, never rounded.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>The quantity text exactly as the client sent it (#257: lossless text retained verbatim).</summary>
    public string QuantityText { get; private set; }

    /// <summary>The line's requested delivery date; DEC-SAL-003 lets a delivery-schedule update move it (dates only).</summary>
    public DateOnly? RequestedDeliveryDate { get; private set; }

    public string? Note { get; }

    public CommercialDraftFields Commercial { get; private set; }

    /// <summary>
    /// SAT-D556: which material certificate the line asks for (<see cref="MaterialCertificateRequestsV1"/>): taken from the
    /// quote line, chosen on an order without a quote, changed only by a revision with its reason (the archived revision keeps the
    /// old value). It never blocks a shipment; the dispatch shows it read-only.
    /// </summary>
    public string CertificateRequest { get; private set; }

    internal void ReplaceCertificateRequest(string certificateRequest) =>
        CertificateRequest = MaterialCertificateRequestsV1.IsKnown(certificateRequest)
            ? certificateRequest
            : throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satırın sertifika talebi tanınmıyor (iç değişmez).");

    /// <summary>
    /// MOD-03 → Sales (SAT-D93/D139/D140): the line's tax as the Settings line tax port resolved it (or the salesperson changed it
    /// with a reason, SAT-D97); null for a line written before the tax wiring or when no tax port answered — "kaynak yok", never 0.
    /// </summary>
    public SalesLineTaxSnapshot? Tax { get; private set; }

    /// <summary>
    /// SAT-D176 (EK25): the Product owner's item type of the line's product as it was confirmed when the line was added — always
    /// <see cref="SalesOrderDraft.ServiceItemType"/> on a subcontract service order, null on every other order (not read there).
    /// </summary>
    public string? ItemType { get; }

    /// <summary>
    /// SAT-D167 (EK24): the commercial revision a line revision ADDED this line in (null = the line came with the create). A
    /// replacement line of a product change is such an added line.
    /// </summary>
    public int? AddedInRevision { get; private set; }

    /// <summary>
    /// SAT-D167 (EK24): the revision in which a line revision REMOVED this unshipped line — the line is never deleted, it goes passive
    /// (out of the order's lines, totals, risk, tax, shipping and every consumer read); null while the line is active.
    /// </summary>
    public int? RemovedInRevision { get; private set; }

    /// <summary>SAT-D167: for a line removed by a product change, the line that replaced it; null otherwise.</summary>
    public Guid? ReplacedByLineId { get; private set; }

    /// <summary>Whether a line revision removed the line (passive).</summary>
    public bool IsRemoved => RemovedInRevision is not null;

    /// <summary>
    /// SAT-D211 (EK36): the revision whose REJECTION brought this line back — its removal in that revision was reverted (the line
    /// is active again, ships under the last approved / accepted revision and leaves only by a later revision's own unshipped
    /// check); null when no rejection reinstated it. The latest reinstatement is kept.
    /// </summary>
    public int? ReinstatedInRevision { get; private set; }

    /// <summary>The aggregate records the revision a line revision added this line in (once).</summary>
    internal void MarkAdded(int revision)
    {
        if (AddedInRevision is not null || revision < 0)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satırın eklendiği revizyon yalnız bir kez kaydedilir (iç değişmez).");
        }

        AddedInRevision = revision;
    }

    /// <summary>The aggregate passivates the line (once); its rules ran first.</summary>
    internal void MarkRemoved(int revision, Guid? replacedByLineId)
    {
        if (IsRemoved || revision < 0 || replacedByLineId == Guid.Empty || replacedByLineId == Id)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satır yalnız bir kez pasif olur (iç değişmez).");
        }

        RemovedInRevision = revision;
        ReplacedByLineId = replacedByLineId;
    }

    /// <summary>SAT-D211: the aggregate reverts the line's removal in <paramref name="revision"/> (that revision was rejected).</summary>
    internal void Reinstate(int revision)
    {
        if (RemovedInRevision != revision)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Yalnız o revizyonda pasif olan satır geri döner (iç değişmez).");
        }

        RemovedInRevision = null;
        ReplacedByLineId = null;
        ReinstatedInRevision = revision;
    }

    /// <summary>The store's rebuild of a recorded reinstatement (SAT-D211): an active line, its revision recorded.</summary>
    internal void RestoreReinstated(int revision)
    {
        if (IsRemoved || revision < 0 || ReinstatedInRevision is not null)
        {
            throw new InvalidOperationException("Kayıtlı geri dönüş satırla uyuşmuyor.");
        }

        ReinstatedInRevision = revision;
    }

    /// <summary>The aggregate replaces the tax snapshot (a commercial revision or a buyer situation change); its rules ran first.</summary>
    internal void ReplaceTax(SalesLineTaxSnapshot? tax)
    {
        if (tax is not null && tax.ProductId != Product.ProductId)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Vergi anlık görüntüsü başka ürünün (iç değişmez).");
        }

        Tax = tax;
    }

    /// <summary>The aggregate's commercial revision replaces the fields; the rules were applied by the aggregate first.</summary>
    internal void ReplaceCommercial(CommercialDraftFields commercial) =>
        Commercial = commercial ?? throw new ArgumentNullException(nameof(commercial));

    /// <summary>
    /// DEC-SAL-002: the aggregate's quantity revision replaces the ordered quantity and its verbatim text; the rules (Ö2 in
    /// the line's own unit, the plan still fitting) were applied by the aggregate first. The slices are NOT re-split: a
    /// plan above the new quantity is an internal invariant here.
    /// </summary>
    internal void ReplaceQuantity(Quantity quantity, string quantityText)
    {
        if (quantity.IsZero || quantity.Unit != Quantity.Unit || string.IsNullOrWhiteSpace(quantityText))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Satır miktarı sıfır, başka birimde ya da metinsiz olamaz (iç değişmez).");
        }

        var planned = slices.Aggregate(Quantity.Zero(quantity.Unit), (sum, slice) => sum.Add(slice.Quantity));
        if (planned.IsGreaterThan(quantity))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Dilimler yeni satır miktarını aşıyor (iç değişmez).");
        }

        Quantity = quantity;
        QuantityText = quantityText;
    }

    /// <summary>
    /// Partial delivery (user decision 2026-09-30): whether the undelivered remainder of this line was changed through an
    /// APPROVED remainder change — <see cref="LineRemainderState.Open"/> until then, <see cref="LineRemainderState.Revised"/>
    /// after a revised quantity, <see cref="LineRemainderState.Cancelled"/> after the remainder was cancelled (the quantity is
    /// then what the delivery owner had loaded; nothing more is loadable). Set only by the aggregate.
    /// </summary>
    public LineRemainderState Remainder { get; private set; } = LineRemainderState.Open;

    /// <summary>The aggregate's approved remainder change marks the line; a cancelled remainder is final.</summary>
    internal void MarkRemainder(LineRemainderState state)
    {
        if (state == LineRemainderState.Open || Remainder == LineRemainderState.Cancelled)
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "İptal edilmiş kalan yeniden açılmaz (iç değişmez).");
        }

        Remainder = state;
    }

    /// <summary>The requested delivery plan; empty means no slices planned, which is not a delivery.</summary>
    public IReadOnlyList<DeliverySlice> RequestedDeliverySlices => slices.AsReadOnly();

    /// <summary>
    /// DEC-SAL-003 (dates only): the line's date and the dates of its CURRENT slices, keyed by slice id. The caller (the
    /// aggregate) has already checked that <paramref name="sliceDates"/> names exactly this line's slices; the slice ids,
    /// order, quantities and texts stay as they were, so the plan's quantities are not re-split.
    /// </summary>
    internal void Reschedule(DateOnly? requestedDeliveryDate, IReadOnlyDictionary<Guid, DateOnly> sliceDates)
    {
        ArgumentNullException.ThrowIfNull(sliceDates);
        if (sliceDates.Count != slices.Count || slices.Any(slice => !sliceDates.ContainsKey(slice.SliceId)))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "Termin dilimleri satırın dilimleriyle uyuşmuyor (iç değişmez).");
        }

        RequestedDeliveryDate = requestedDeliveryDate;
        for (var index = 0; index < slices.Count; index++)
        {
            slices[index] = slices[index] with { RequestedDeliveryDate = sliceDates[slices[index].SliceId] };
        }
    }

    /// <summary>What the plan does not cover: the ordered quantity minus the slices (never negative, never "delivered").</summary>
    public Quantity UnplannedQuantity =>
        slices.Aggregate(Quantity, (left, slice) => left.Subtract(slice.Quantity));
}
