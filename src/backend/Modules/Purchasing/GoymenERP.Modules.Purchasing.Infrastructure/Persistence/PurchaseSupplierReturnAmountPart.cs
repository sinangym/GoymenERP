using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// FNS-D277: one piece of a returned amount and the orders whose goods it is. With exactly one order it is proved to be that order's; with
/// several, or with none, it stays unproved: it is never divided between them.
/// </summary>
internal sealed record PurchaseSupplierReturnAmountPart(IReadOnlyCollection<Guid> Orders, decimal Amount)
{
    /// <summary>The lines of a return invoice as it was approved, and what its total says beyond them.</summary>
    internal static void Add(ICollection<PurchaseSupplierReturnAmountPart>? parts, PurchaseSupplierReturnInvoiceRow row, Guid companyId)
    {
        if (parts is null) return;
        var document = PurchaseSupplierReturnInvoiceStore.Read(row, companyId);
        var left = row.PayableAmount ?? throw PurchaseSupplierReturnPortion.Unreadable();
        foreach (var (line, amounts) in document.Lines.Zip(document.LineAmounts!))
        {
            parts.Add(new([.. line.Sources.Select(source => source.OrderId).Distinct()], amounts.Amounts.Payable));
            left -= amounts.Amounts.Payable;
        }

        if (left != 0m) parts.Add(new([], left));
    }
}
