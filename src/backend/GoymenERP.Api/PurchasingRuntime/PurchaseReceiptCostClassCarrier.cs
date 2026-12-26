using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// URT-D128: Inventory's receipt contract in this tree does not carry the cost class yet. Until it does, a receipt with a class is
/// refused whole rather than taken with the class silently dropped; one without a class is unchanged. The Purchasing README lists the
/// lines that replace this file.
/// </summary>
internal static class PurchaseReceiptCostClassCarrier
{
    internal static void RequireNone(string? costClass)
    {
        if (costClass is not null) throw new PurchasingServiceException(422, PurchaseGoodsReceiptCodesV1.CostClassUnavailable);
    }
}
