using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>
/// Goods that went back to the supplier before any invoice billed them, in the purchase unit of their order line. <see cref="Quantity"/> is
/// what no closed invoice has used yet when a closure is asked, and what THIS invoice used of it in the recorded closure.
/// </summary>
public sealed record PurchaseInvoiceReturnedGoods(Guid SupplierReturnId, Guid AcceptanceId, Guid OrderId, Guid OrderLineId,
    Guid ProductId, Guid UnitId, decimal Quantity);

/// <summary>
/// ALS-D157: <see cref="GoodsReturned"/> — everything the invoice bills went back, nothing is owed for it and it closes;
/// <see cref="CorrectedInvoiceExpected"/> — a part went back: it stays open until the supplier's invoice of the rest is checked (ALS-D168).
/// </summary>
public enum PurchaseInvoiceClosureKind { GoodsReturned = 1, CorrectedInvoiceExpected = 2 }

/// <summary>
/// Why the invoice makes no debt, on which returns, and who recorded that. <see cref="PreviousInvoiceId"/>: this invoice came as the
/// correction of that waiting one and was wrong again; the two share their returns. <see cref="Correction"/>: the documents linked to a
/// waiting invoice and its settlement. <see cref="Waited"/>: the invoice first waited for a corrected one, then the rest went back too.
/// </summary>
public sealed record PurchaseInvoiceClosure(PurchaseInvoiceClosureKind Kind, string Reason, string ClosedBy, DateTimeOffset ClosedAtUtc,
    IReadOnlyList<PurchaseInvoiceReturnedGoods> Returns,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? PreviousInvoiceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseInvoiceCorrection? Correction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseInvoiceClosure? Waited = null);

public sealed partial class PurchaseIncomingInvoice
{
    /// <summary>ALS-D157: the invoice bills goods that already went back; no approval may turn them into a debt.</summary>
    public const string ReturnedGoodsBilled = "purchasing_invoice_returned_goods_billed";

    /// <summary>ALS-D157: a return explains an invoice once; the whole of it closed another invoice.</summary>
    public const string ReturnAlreadyUsed = "purchasing_invoice_return_already_used";

    /// <summary>ALS-D157: the named earlier invoice does not wait for a correction these returns belong to, or a later one already took its place.</summary>
    public const string PreviousNotAwaitingCorrection = "purchasing_invoice_previous_not_awaiting_correction";

    /// <summary>ALS-D157: the goods went back from another receipt than the one the invoice bills.</summary>
    public const string ReturnOfOtherReceipt = "purchasing_invoice_return_of_other_receipt";

    /// <summary>The record of a return does not say whether its goods had an invoice; what is still to be invoiced is then not known.</summary>
    public const string ReturnedGoodsSourceUnknown = "purchasing_invoice_return_source_unknown";

    public PurchaseInvoiceClosure? Closure { get; private set; }

    /// <summary>
    /// A quantity above the matched receipts is a difference somebody may approve, except for goods of the same order line that went
    /// back unbilled. Up to the company's own amount tolerance it stays an ordinary (weighing) difference.
    /// </summary>
    private static void RequireNoReturnedGoods(PurchaseInvoiceLine line, IReadOnlyCollection<PurchaseInvoiceReceiptMatch> shares,
        decimal matched, PurchaseInvoiceVariancePolicy policy)
    {
        var returned = shares.GroupBy(share => share.OrderLineId).Sum(group => group.Max(share => share.ReturnedOnOrderLine ?? 0m));
        var billed = Math.Min(line.Quantity - matched, returned);
        if (billed > 0m && decimal.Round(line.Amounts.Net / line.Quantity * billed, 12) > policy.AmountTolerance)
            throw new PurchasingRuleException(ReturnedGoodsBilled, "Fatura, tedarikçiye geri gönderilmiş malı da içeriyor; bu mal için borç yazılamaz.");
    }

    /// <summary>
    /// ALS-D157, ALS-D168: records that an unmatched invoice bills returned goods. Nothing is owed and nothing goes to Finance. The person
    /// who recorded the invoice cannot do it. What follows comes from the returns, never from the caller: all of it went back, it closes;
    /// a part stayed, it stays open and waits for a corrected one. With an earlier waiting invoice a corrected one is always expected.
    /// A waiting invoice closes here only when the rest of its goods went back too.
    /// </summary>
    public void CloseForReturnedGoods(long expectedVersion, IEnumerable<PurchaseInvoiceReturnedGoods> returns, string closedBy, string reason,
        DateTimeOffset now, Guid? previousInvoiceId = null)
    {
        RequireVersion(expectedVersion);
        var waited = Status == PurchaseIncomingInvoiceStatus.AwaitingCorrection ? Closure : null;
        if (waited is null) RequireStatus(PurchaseIncomingInvoiceStatus.Recorded);
        else previousInvoiceId ??= waited.PreviousInvoiceId;
        ArgumentNullException.ThrowIfNull(returns);
        var actor = Actor(closedBy); var goods = returns.ToArray();
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000) throw new ArgumentException("Kapatma gerekçesi zorunludur.");
        if (actor == RecordedBy) throw new PurchasingRuleException(MakerChecker, "Faturayı kaydeden kişi kapatamaz.");
        if (previousInvoiceId == Guid.Empty || previousInvoiceId == Id)
            throw new PurchasingRuleException(PreviousNotAwaitingCorrection, "Seçilen önceki fatura düzeltilmiş fatura beklemiyor.");
        if (goods.Length == 0 || goods.Any(item => item is null || item.SupplierReturnId == Guid.Empty || item.AcceptanceId == Guid.Empty
                || item.OrderId == Guid.Empty || item.OrderLineId == Guid.Empty || item.Quantity <= 0m)
            || goods.Select(item => item.SupplierReturnId).Distinct().Count() != goods.Length
            || goods.Any(item => !Lines.Any(line => IsGoods(line) && line.ProductId == item.ProductId && line.UnitId == item.UnitId)))
            throw new PurchasingRuleException(SourceMismatch, "Seçilen iade bu faturanın malına ait değil.");
        // Only what the invoice bills is used; the rest of a return stays free for the invoice that bills it.
        var billed = Lines.Where(IsGoods).GroupBy(line => (line.ProductId, line.UnitId)).ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        for (var index = 0; index < goods.Length; index++)
        {
            var key = (goods[index].ProductId, goods[index].UnitId); var used = Math.Min(goods[index].Quantity, billed[key]);
            if (used <= 0m) throw new PurchasingRuleException(SourceMismatch, "Faturanın malından çok iade seçildi.");
            goods[index] = goods[index] with { Quantity = used }; billed[key] -= used;
        }

        var all = (previousInvoiceId is null || waited is not null) && Lines.All(IsGoods) && billed.Values.All(left => left == 0m);
        if (waited is not null && (!all || previousInvoiceId != waited.PreviousInvoiceId))
            throw new PurchasingRuleException(StateConflict, "Fatura düzeltilmiş fatura bekliyor; malının tamamı iade edilmeden kapatılamaz.");
        Closure = new(all ? PurchaseInvoiceClosureKind.GoodsReturned : PurchaseInvoiceClosureKind.CorrectedInvoiceExpected, reason.Trim(), actor,
            now.ToUniversalTime(), Array.AsReadOnly(goods), previousInvoiceId, Waited: waited);
        Status = all ? PurchaseIncomingInvoiceStatus.Closed : PurchaseIncomingInvoiceStatus.AwaitingCorrection; Version = checked(Version + 1);
    }

    private static bool IsGoods(PurchaseInvoiceLine line) => line.ServiceTypeId is null && line.LinePurpose is not ("expense" or "service");
}
