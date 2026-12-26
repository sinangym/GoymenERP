using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Domain.Returns;

/// <summary>
/// ALS-D170: how much of one supplier return was invoiced goods and how much had no invoice, written by a person from the documents.
/// </summary>
/// <param name="Quantity">All of the return, in the purchase unit; the two parts add up to it.</param>
/// <param name="FinalInvoiced">What finalised invoices had billed of the receipt when it was written. Another figure at the approval is another question.</param>
/// <param name="DispatchNo">The number on the return's dispatch note.</param>
/// <param name="InvoiceIds">The finalised invoices the invoiced part came from; none when it is zero.</param>
public sealed record PurchaseReturnShareClaim(Guid SupplierReturnId, Guid GoodsAcceptanceId, decimal Quantity, decimal Invoiced, decimal Uninvoiced,
    decimal FinalInvoiced, string DispatchNo, IReadOnlyList<Guid> InvoiceIds);

/// <summary>A finalised invoice's part of the receipt. <paramref name="LeftReturnOut"/>: its match already deducted this return, so it billed other goods.</summary>
public sealed record PurchaseReturnShareInvoice(Guid InvoiceId, string DocumentNo, DateOnly InvoiceDate, decimal Quantity, bool LeftReturnOut);

/// <summary>
/// What the documents still allow for one return. <paramref name="MaximumInvoiced"/>: billed before it and not taken by another return.
/// <paramref name="MaximumUninvoiced"/>: received, not billed and not taken by another return. Neither exceeds the return itself.
/// </summary>
public sealed record PurchaseReturnShareRoom(decimal Quantity, decimal MaximumInvoiced, decimal MaximumUninvoiced, IReadOnlyList<PurchaseReturnShareInvoice> Invoices)
{
    public decimal FinalInvoiced => Invoices.Sum(invoice => invoice.Quantity);

    /// <param name="accepted">What the receipt brought.</param>
    /// <param name="corrected">What was taken off it as never received; not a return.</param>
    /// <param name="othersInvoiced">What the other returns with a known source took of the invoiced goods, and <paramref name="othersUninvoiced"/> of the rest.</param>
    public static PurchaseReturnShareRoom Of(decimal quantity, decimal accepted, decimal corrected, IReadOnlyList<PurchaseReturnShareInvoice> invoices,
        decimal othersInvoiced, decimal othersUninvoiced)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        return new(quantity, Bound(invoices.Where(invoice => !invoice.LeftReturnOut).Sum(invoice => invoice.Quantity) - othersInvoiced),
            Bound(accepted - corrected - invoices.Sum(invoice => invoice.Quantity) - othersUninvoiced), invoices);

        decimal Bound(decimal value) => Math.Clamp(value, 0m, quantity);
    }

    /// <summary>Whether the claim is still possible. An invoice finalised later may take from the rest, never from what was approved.</summary>
    public bool Allows(PurchaseReturnShareClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return claim.Quantity == Quantity && claim.Invoiced >= 0m && claim.Uninvoiced >= 0m && claim.Invoiced + claim.Uninvoiced == Quantity
            && claim.Invoiced <= MaximumInvoiced && claim.Uninvoiced <= MaximumUninvoiced
            && claim.InvoiceIds.All(id => Invoices.Any(invoice => invoice.InvoiceId == id && !invoice.LeftReturnOut));
    }
}

/// <summary>
/// ALS-D170 (FNS-D281): only a return whose split and whose invoices do not say which goods went back is asked about. One person writes both
/// parts from the documents, another approves; it moves no stock and books nothing, the advance and the invoices read it.
/// </summary>
public static class PurchaseReturnShares
{
    public const string AlreadyKnown = "purchasing_return_share_already_known";
    public const string Exceeds = "purchasing_return_share_exceeds";
    public const string EvidenceMissing = "purchasing_return_share_evidence_missing";
    public const string Pending = "purchasing_return_share_pending";
    public const string NotPending = "purchasing_return_share_not_pending";
    public const string Changed = "purchasing_return_share_changed";
    public const string SamePerson = "purchasing_return_share_same_person";
    public const string ReturnInvoiced = "purchasing_return_share_return_invoiced";
    public const int ReasonMaximumLength = 1000;
    public const int DispatchNoMaximumLength = 64;

    public static PurchaseReturnShareClaim Claim(Guid returnId, Guid acceptanceId, PurchaseReturnShareRoom room, decimal invoiced, decimal uninvoiced,
        string dispatchNo, IReadOnlyList<Guid> invoiceIds)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(invoiceIds);
        // The invoiced part names its invoices and the other part names none: a bare figure is not evidence.
        if (string.IsNullOrWhiteSpace(dispatchNo) || dispatchNo.Trim().Length > DispatchNoMaximumLength || invoiced > 0m != invoiceIds.Count > 0
            || invoiceIds.Distinct().Count() != invoiceIds.Count)
            throw new PurchasingRuleException(EvidenceMissing, "İade irsaliyesi ve faturalı payın faturası seçilmelidir.");
        var claim = new PurchaseReturnShareClaim(returnId, acceptanceId, room.Quantity, invoiced, uninvoiced, room.FinalInvoiced, dispatchNo.Trim(), [.. invoiceIds.Order()]);
        var named = room.Invoices.Where(invoice => invoiceIds.Contains(invoice.InvoiceId)).Sum(invoice => invoice.Quantity);
        return room.Allows(claim) && invoiced <= named ? claim
            : throw new PurchasingRuleException(Exceeds, "Faturalı ve faturasız pay iadeye eşit olmalı, belgelerdeki miktarı aşmamalıdır.");
    }

    /// <param name="billedAgain">What living return invoices already bill of this return: it was invoiced goods.</param>
    public static void RequireStill(PurchaseReturnShareClaim claim, PurchaseReturnShareRoom room, decimal billedAgain)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(room);
        if (!IsStill(claim, room)) throw new PurchasingRuleException(Changed, "İstekten sonra kabulün faturası ya da iadesi değişti.");
        if (billedAgain > claim.Invoiced) throw new PurchasingRuleException(ReturnInvoiced, "Bu iadeye faturalı paydan fazla iade faturası hazırlanmış.");
    }

    public static bool IsStill(PurchaseReturnShareClaim claim, PurchaseReturnShareRoom room) => claim.FinalInvoiced == room.FinalInvoiced && room.Allows(claim);

    public static string RequireReason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= ReasonMaximumLength
        ? reason.Trim() : throw new ArgumentException("Gerekçe zorunludur.");
}
