using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// URT-D128: the purpose class Inventory froze on the receipts, positions and labels of its cost event (<c>costClass</c>, absent when nobody
/// chose one). Accounting reads the key by itself, item by item beside Inventory's own records, so an event without classes is read exactly
/// as before. A class this reader does not know is carried as it came; its cost then waits in sight and is never refused.
/// </summary>
public static partial class AccountingPurchaseInvoiceCostSourceV1
{
    private sealed record Classed(string? CostClass);
    private sealed record ClassedRecognition(IReadOnlyList<Classed?>? Positions);
    private sealed record ClassedEvent(IReadOnlyList<Classed?>? Receipts, IReadOnlyList<Classed?>? Positions,
        IReadOnlyList<ClassedRecognition?>? InitialRecognitions);
    private sealed record ClassedPhysicalSource(IReadOnlyList<Classed?>? Labels);

    private static T ReadClasses<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, Json) ?? throw Invalid(); }
        catch (JsonException) { throw Invalid(); }
    }

    /// <summary>Only a value that cannot be a class name at all is a broken event.</summary>
    private static string? ClassAt(IReadOnlyList<Classed?>? items, int index)
    {
        var value = items is not null && index < items.Count ? items[index]?.CostClass : null;
        return value is null || AccountingInventoryCostClassV1.IsWellFormed(value) ? value : throw Invalid();
    }

    /// <summary>
    /// One acceptance is one receipt; when its goods were divided between classes it comes as one share for each class and warehouse, and
    /// every share repeats the acceptance's whole matched and accepted quantity. Without a class a repeated acceptance is a broken event.
    /// </summary>
    private static void RequireReceiptShares(IReadOnlyList<InventoryPurchaseInvoiceCostReceiptResultV1> receipts,
        (Guid ProductId, Guid LocationId, string? CostClass)[] keys, HashSet<(Guid, Guid)> receiptIds)
    {
        foreach (var shares in receipts.Select((receipt, index) => (Receipt: receipt, Key: keys[index]))
            .GroupBy(share => (share.Receipt.InvoiceLineId, share.Receipt.AcceptanceId)))
        {
            receiptIds.Add(shares.Key);
            if (shares.Count() > 1 && (shares.All(share => share.Key.CostClass is null)
                || shares.Select(share => share.Key).Distinct().Count() != shares.Count()
                || shares.Select(share => (share.Key.ProductId, share.Receipt.InvoiceLineNo, share.Receipt.MatchedQuantity, share.Receipt.AcceptedQuantity)).Distinct().Count() != 1))
                throw Invalid();
        }
    }

    /// <summary>One invoice line has one rounded cost. Its class is that of the labels the goods left from; more than one is named as mixed.</summary>
    private static void AddShippedClasses(InventoryPurchaseFirstCostPhysicalSourceV1 physical, ClassedPhysicalSource classes, HashSet<string> shipped)
    {
        var byLabel = physical.Labels.Select((label, index) => (label.LabelId, Class: ClassAt(classes.Labels, index)))
            .ToDictionary(item => item.LabelId, item => item.Class);
        foreach (var shipment in physical.Shipments.Where(item => Value(item.NetRootQuantityKg).Sign > 0))
            shipped.Add(AccountingInventoryCostClassV1.Canonical(byLabel.GetValueOrDefault(shipment.LabelId)) ?? string.Empty);
    }

    /// <summary>
    /// Two classes of one product and warehouse that are the same goods for Accounting (bought ready-made and trade) are one cost: the
    /// amounts add up, both proofs stay. When they cancel out nothing is left to book, as for a single position without a difference.
    /// </summary>
    private static void AddPosition(List<AccountingInventoryCostComponentV1> components, AccountingInventoryCostComponentV1 added)
    {
        var at = components.FindIndex(component => component.ComponentKey == added.ComponentKey);
        if (at < 0) { components.Add(added); return; }
        var total = AccountingInventoryCostAmountsV1.Add(components[at].SignedTlAmount, added.SignedTlAmount);
        var proof = JsonSerializer.Serialize(new { sameCost = new[] { components[at].SourceProofJson, added.SourceProofJson }
            .Select(part => JsonSerializer.Deserialize<JsonElement>(part)) }, Json);
        if (AccountingInventoryCostAmountsV1.TryRead(total, out var numerator, out _) && numerator.IsZero) components.RemoveAt(at);
        else components[at] = added with { SignedTlAmount = total, SourceProofJson = proof,
            SourceProofSha256 = AccountingInventoryCostSourceValidationV1.Sha256(proof) };
    }

    private static string? LineClass(HashSet<string> shipped) => shipped.Count > 1 ? AccountingInventoryCostClassV1.Mixed
        : shipped.SingleOrDefault() is { Length: > 0 } single ? single : null;
}
