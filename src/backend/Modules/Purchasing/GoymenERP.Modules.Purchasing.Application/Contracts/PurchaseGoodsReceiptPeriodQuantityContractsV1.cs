namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// YOL-D143 / S-22 ("İrsaliye satış/alış/fark"): how the purchase owner answered one period read. Only <see cref="Found"/> carries
/// lines; the consumer reads anything else as fail-closed (never as an empty list).
/// </summary>
public enum PurchaseGoodsReceiptPeriodQuantityOutcomeV1
{
    /// <summary>The owner cannot answer (a stored record breaks its own shape): fail-closed.</summary>
    Unavailable = 0,

    /// <summary>No resolved company context, or another company than the resolved one was asked: nothing was read.</summary>
    Denied = 1,

    /// <summary>The company's facts of the period (an empty list is a recorded "nothing").</summary>
    Found = 2,

    /// <summary>More facts than one read may return (<see cref="PurchaseGoodsReceiptPeriodQuantityRulesV1.MaximumLines"/>): refused, never cut.</summary>
    TooManyLines = 3,
}

/// <summary>What one fact of the period is.</summary>
public enum PurchaseGoodsReceiptPeriodQuantityKindV1
{
    /// <summary>A goods receipt (mal kabul) share — an original receipt or the replacement receipt of a correction.</summary>
    Accepted = 1,

    /// <summary>
    /// The quantity a receipt correction took back from an earlier receipt (ALC-S6 adjustment, not a supplier return): the receipt
    /// document itself was corrected. A supplier return (tedarikçiye iade) is its own outgoing document and is not a fact here.
    /// </summary>
    Corrected = 2,
}

/// <summary>Technical bounds of the period read (not business thresholds).</summary>
public static class PurchaseGoodsReceiptPeriodQuantityRulesV1
{
    /// <summary>
    /// ASSUMPTION-PUR-RECEIPT-PERIOD-LINES (uygulama ayrıntısı, geri alınabilir): the most receipt and correction facts one period
    /// read returns. A period with more is refused as a whole (<see cref="PurchaseGoodsReceiptPeriodQuantityOutcomeV1.TooManyLines"/>).
    /// </summary>
    public const int MaximumLines = 20000;

    /// <summary>
    /// ASSUMPTION-PUR-RECEIPT-PERIOD-SPAN (technical): the longest instant window one read accepts — a 366-day business period plus a
    /// day for the business time zone's offset on both ends.
    /// </summary>
    public static readonly TimeSpan MaximumWindow = TimeSpan.FromDays(368);
}

/// <summary>
/// YOL-D143 / S-22 (#1189 7871425141: the purchase side starts from the goods receipt date): the company's goods receipt
/// (mal kabul) shares whose receipt time falls in [<c>fromInclusiveUtc</c>, <c>toExclusiveUtc</c>), and the receipt corrections
/// recorded in the same window, each in its order line's unit with the recorded weighed kilograms of a piece receipt (null on a
/// kilogram line, on a correction and on earlier rows). Nothing is converted, priced or summed here. Supplier returns are not
/// facts of this read (their own outgoing document, read by <see cref="ReadRecordedSupplierReturnsAsync"/>); the supplier's
/// dispatch-note number/date (E-38/ALS-D152) is not in the schema yet. Unordered receipts (siparişsiz mal kabul,
/// <c>UnorderedAcceptances</c>, DEC-PUR-001) are not read yet: only receipts against a purchase order line are facts of this read.
/// <para>
/// A company-scoped system read for the report centre: NO authority of its own (the consumer measures its own names before and
/// after asking), creates nothing and reads only Purchasing's own company-filtered tables. The asked company must be the
/// server-resolved company (else <see cref="PurchaseGoodsReceiptPeriodQuantityOutcomeV1.Denied"/> before any read).
/// </para>
/// </summary>
public interface IPurchaseGoodsReceiptPeriodQuantityReadPortV1
{
    Task<PurchaseGoodsReceiptPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc, DateTimeOffset toExclusiveUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// YOL-D143 (#1189 7874171352: returns enter the report in their own columns): the company's RECORDED returns to supplier
    /// (tedarikçiye iade, ALC-S5 — the return document whose goods left stock: recorded at once on the invoice cost, or after its
    /// cost exception was approved; a pending or rejected return is never a fact) whose recording time falls in
    /// [<c>fromInclusiveUtc</c>, <c>toExclusiveUtc</c>) — the decision time of an approved exception, else the request time. Each
    /// carries its order line's unit and the quantity the owner recorded in that unit: the receipt undo quantity of a
    /// receipt-adjusting return (the same figure as its supplier-return receipt adjustment), or on a kilogram line the returned
    /// kilograms; null when the return recorded no quantity in the line's unit (a non-adjusting return of a piece or metre line:
    /// never inferred from kilograms). The returned stock kilograms are always given. The same company rules, bounds and outcomes as
    /// <see cref="ReadAsync"/>; nothing is converted or summed.
    /// </summary>
    Task<PurchaseSupplierReturnPeriodQuantityAnswerV1> ReadRecordedSupplierReturnsAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
        DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default);
}

/// <summary>The owner's answer for the recorded supplier returns of a window (recording time, return id order).</summary>
public sealed record PurchaseSupplierReturnPeriodQuantityAnswerV1(
    PurchaseGoodsReceiptPeriodQuantityOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<PurchaseSupplierReturnPeriodQuantityLineV1> Lines);

/// <summary>
/// One recorded supplier return: its id, the goods receipt it returns from, the order and line, the recording time, the product,
/// the line unit, the quantity recorded in that unit (positive, or null when none was recorded in it) and the returned stock
/// kilograms (positive).
/// </summary>
public sealed record PurchaseSupplierReturnPeriodQuantityLineV1(
    Guid ReturnId,
    Guid GoodsAcceptanceId,
    Guid PurchaseOrderId,
    Guid PurchaseOrderLineId,
    DateTimeOffset RecordedAtUtc,
    Guid ProductId,
    Guid UnitId,
    decimal? Quantity,
    decimal QuantityKg);

/// <summary>The owner's answer: its outcome, the company it read under and the facts (time, kind, id order).</summary>
public sealed record PurchaseGoodsReceiptPeriodQuantityAnswerV1(
    PurchaseGoodsReceiptPeriodQuantityOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<PurchaseGoodsReceiptPeriodQuantityLineV1> Lines);

/// <summary>
/// One fact: its kind, its own id (the receipt's acceptance id, or the correction's adjustment id), the receipt it belongs to, the
/// order and line, the recorded time, the product, the line unit and the exact quantity in that unit (always positive; a
/// correction's quantity is what it took back), and the recorded weighed kilograms of a piece receipt (null when none is recorded).
/// </summary>
public sealed record PurchaseGoodsReceiptPeriodQuantityLineV1(
    PurchaseGoodsReceiptPeriodQuantityKindV1 Kind,
    Guid FactId,
    Guid AcceptanceId,
    Guid PurchaseOrderId,
    Guid PurchaseOrderLineId,
    DateTimeOffset OccurredAtUtc,
    Guid ProductId,
    Guid UnitId,
    decimal Quantity,
    decimal? QuantityKg);
