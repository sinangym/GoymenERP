using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore
{
    private static InventoryTransferBaseBucketSelection[]? BaseTransferSelections(IReadOnlyList<InventoryTransferBaseBucketInputV2>? items, StockBaseUnitBindingV1 binding)
    {
        if (items is null) return null;
        if (items.Count is < 1 or > 2 || items.Any(x => x is null || x.Sequence is < 1 or > 2)
            || !items.Select(x => x.Sequence).SequenceEqual(items.Select(x => x.Sequence).Distinct().Order()))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        return items.Select(x => new InventoryTransferBaseBucketSelection(x.Sequence, BaseTransferQuantity(x.ReceivedQuantity, binding))).ToArray();
    }
    private static InventoryTransferBaseBucketSelection[]? ReadBaseAcceptedSelections(InventoryTransferAcceptanceRow row, StockBaseUnitBindingV1 binding)
    {
        if (row.AcceptedBucketsJson is null) return null;
        try
        {
            var raw = JsonSerializer.Deserialize<InventoryTransferBaseBucketInputV2[]>(row.AcceptedBucketsJson, Json)
                ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            var selections = BaseTransferSelections(raw, binding)!;
            if (selections.Sum(x => x.Quantity) != row.AcceptedBaseQuantity) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            return selections;
        }
        catch (Exception error) when (error is JsonException or InventoryTransferException or OverflowException)
        { throw TransferError(503, InventoryTransferCodesV1.Unavailable, error); }
    }
    private static InventoryTransferBaseBucketViewV2[] BaseBucketViews(BaseTransferFrame frame, InventoryTransferLineRow line)
    {
        var binding = BaseTransferBinding(line); var buckets = frame.Buckets.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence).ToArray();
        var totals = new Dictionary<int, decimal>();
        foreach (var accepted in frame.Accepted.Where(x => x.LineId == line.LineId).OrderBy(x => x.Sequence))
        {
            var selected = ReadBaseAcceptedSelections(accepted, binding) ?? (buckets.Length == 1
                ? [new InventoryTransferBaseBucketSelection(1, accepted.AcceptedBaseQuantity!.Value)]
                : buckets.Select(x => new InventoryTransferBaseBucketSelection(x.Sequence, x.BaseQuantity!.Value)).ToArray());
            foreach (var item in selected) totals[item.Sequence] = checked(totals.GetValueOrDefault(item.Sequence) + item.Quantity);
        }
        return buckets.Select(x => new InventoryTransferBaseBucketViewV2(x.Sequence, ((BlockState)x.Block).ToString(),
            BaseTransferText(x.BaseQuantity!.Value), BaseTransferText(totals.GetValueOrDefault(x.Sequence)),
            BaseTransferText(frame.Header.Status == (int)InventoryTransferStatus.DispatchCancelled ? 0m : x.BaseQuantity!.Value - totals.GetValueOrDefault(x.Sequence)))).ToArray();
    }
}
