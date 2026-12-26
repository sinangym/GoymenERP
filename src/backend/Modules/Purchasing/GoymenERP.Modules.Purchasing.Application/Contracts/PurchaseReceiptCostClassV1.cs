namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// URT-D128: the cost class the person receiving our own goods picks for a label: <see cref="Trade"/> is bought to be sold (153),
/// <see cref="Production"/> is bought to be used in production (150). Not picked is null: the member is left out of the request and
/// of its hash, the receipt is taken and the cost waits; the class is never guessed here. The codes are Inventory's
/// (<c>InventoryAccountClassV1</c>); the semi-finished and finished classes come from production and are refused at a receipt.
/// </summary>
public static class PurchaseReceiptCostClassV1
{
    public const string Trade = "Trade";
    public const string Production = "Production";
    public const int MaxLength = 16;
    public static IReadOnlyList<string> All { get; } = [Trade, Production];

    /// <summary>Exactly a code, or null for "not picked"; an empty text or another spelling is neither.</summary>
    public static bool Valid(string? value) => value is null or Trade or Production;
}
