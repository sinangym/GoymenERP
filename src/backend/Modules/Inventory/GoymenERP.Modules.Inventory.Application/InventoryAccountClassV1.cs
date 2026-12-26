namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// The accounting class of one label: which stock account its lira belong to. Bought goods read it from their invoice and store nothing, so
/// a cancelled invoice takes its class back by itself; an output of production is given one. It changes no cost and stops no movement.
/// </summary>
public static class InventoryAccountClassV1
{
    /// <summary>Bought to be sold as it is (153).</summary>
    public const string Trade = "Trade";

    /// <summary>
    /// Finished goods somebody else made, bought to be sold. URT-D128: the same class and the same average as <see cref="Trade"/> (153); it is
    /// taken from a caller only and is stored and told as Trade.
    /// </summary>
    public const string FinishedPurchased = "FinishedPurchased";

    /// <summary>Bought as production input (150).</summary>
    public const string Production = "Production";

    /// <summary>Our own output that goes on to another line or order (151).</summary>
    public const string SemiFinished = "SemiFinished";

    /// <summary>Our own output, ready for sale (152).</summary>
    public const string FinishedProduced = "FinishedProduced";

    /// <summary>Not known, or two different classes on one label. Nothing stops; Accounting shows it and waits.</summary>
    public const string Unknown = "Unknown";

    public static string OfPurpose(string? linePurpose) => linePurpose switch
    {
        "resale" => Trade,
        "production-input" => Production,
        _ => Unknown,
    };

    public static bool IsOutputClass(string? accountClass) => accountClass is SemiFinished or FinishedProduced;

    /// <summary>
    /// What the product card says about an output: only sellable is finished, only production input is semi-finished. Both, neither or a
    /// mark nobody decided says nothing.
    /// </summary>
    public static string? OfCard(bool? sellable, bool? productionInput) => (sellable, productionInput) switch
    {
        (true, false) => FinishedProduced,
        (false, true) => SemiFinished,
        _ => null,
    };

    /// <summary>One class only when everything has that same class.</summary>
    public static string Common(IEnumerable<string> classes) => classes.Distinct(StringComparer.Ordinal).ToArray() is [var only] ? only : Unknown;

    /// <summary>Goods of two known classes; an unknown one does not stand in the way.</summary>
    public static bool Conflict(IEnumerable<string> classes) =>
        classes.Where(value => value != Unknown).Distinct(StringComparer.Ordinal).Skip(1).Any();
}
