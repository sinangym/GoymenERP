using GoymenERP.Modules.Inventory.Domain.Costing;

namespace GoymenERP.Modules.Inventory.Application;

public static partial class InventoryPurchaseInvoiceCostSourceReaderV1
{
    private static InventoryPurchaseInvoiceCostProjectionV1 ReadUnorderedShares(InventoryPurchaseInvoiceCostSourceV1 source, bool isTl)
    {
        var ids = new HashSet<Guid>(); var numbers = new HashSet<int>();
        var claims = new HashSet<(Guid InvoiceLineId, Guid AcceptanceId, Guid AcceptanceLineId)>();
        var total = ExactCostRatio.Of(0m); var functionalTotal = ExactCostRatio.Of(0m);
        var result = new List<InventoryPurchaseInvoiceUnorderedReceiptCostV1>();
        foreach (var line in source.Lines!)
        {
            if (line is null || line.LineId == Guid.Empty || !ids.Add(line.LineId) || line.LineNo < 1 || !numbers.Add(line.LineNo)
                || !Text(line.ItemType, 128) || line.Net is null or < 0m
                || (isTl ? line.FunctionalNet is not null : line.FunctionalNet is null or < 0m)
                || line.LinePurpose is not ("production-input" or "resale" or "service" or "expense")) throw UnorderedPending();
            total = total.Add(ExactCostRatio.Of(line.Net.Value));
            var net = ExactCostRatio.Of(isTl ? line.Net.Value : line.FunctionalNet!.Value);
            functionalTotal = functionalTotal.Add(net);
            if (line.LinePurpose is "service" or "expense")
            {
                if (line.GoodsCostSource is not null || line.UnorderedGoodsCostSource is not null || line.UnorderedGoodsCostShares is not null) throw UnorderedPending();
                continue; // Never distribute service/expense net into material valuation.
            }
            if (line.GoodsCostSource is not null || line.UnorderedGoodsCostSource is not null || line.QuantityProof is not { } proof
                || line.UnorderedGoodsCostShares is not { Count: > 0 and <= 10000 } shares
                || proof.Quantity <= 0m || proof.SourceLineId != line.LineId || proof.ProductId == Guid.Empty || proof.UnitId == Guid.Empty
                || proof.UnitProfileId == Guid.Empty || proof.UnitProfileVersion < 1 || proof.QuantityScale is < 0 or > 28
                || decimal.Round(proof.Quantity, proof.QuantityScale) != proof.Quantity) throw UnorderedPending();
            var quantity = ExactCostRatio.Of(0m);
            foreach (var share in shares)
            {
                if (share is null || share.ReviewId == Guid.Empty || share.ReviewSha256 is not { Length: 64 } || !share.ReviewSha256.All(char.IsAsciiHexDigit)
                    || share.SourceInvoiceVersion < 1 || share.SourceInvoiceVersion >= source.Version
                    || share.AcceptanceId == Guid.Empty || share.AcceptanceLineId == Guid.Empty
                    || !claims.Add((line.LineId, share.AcceptanceId, share.AcceptanceLineId)) || share.AcceptanceVersion < 1
                    || share.ReceiptId == Guid.Empty || share.MovementId == Guid.Empty || share.LabelId == Guid.Empty
                    || !long.TryParse(share.LabelVersion, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var version)
                    || version < 1 || share.LabelVersion != version.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    || !Text(share.ProductVersion, 128) || share.ProductId != proof.ProductId || share.UnitId != proof.UnitId
                    || share.UnitProfileId != proof.UnitProfileId || share.UnitProfileVersion != proof.UnitProfileVersion || share.QuantityScale != proof.QuantityScale
                    || share.AcceptedQuantity is not > 0m || share.MatchedQuantity <= 0m || share.MatchedQuantity > share.AcceptedQuantity
                    || decimal.Round(share.MatchedQuantity, proof.QuantityScale) != share.MatchedQuantity
                    || decimal.Round(share.AcceptedQuantity.Value, proof.QuantityScale) != share.AcceptedQuantity) throw UnorderedPending();
                quantity = quantity.Add(ExactCostRatio.Of(share.MatchedQuantity));
                result.Add(new(line.LineId, line.LineNo, share,
                    InventoryExactCostRatioV1.From(net.Multiply(share.MatchedQuantity).Divide(proof.Quantity))));
            }
            if (quantity.CompareTo(ExactCostRatio.Of(proof.Quantity)) != 0) throw UnorderedPending();
        }
        foreach (var group in result.GroupBy(x => (x.Source.AcceptanceId, x.Source.AcceptanceLineId)))
        {
            var first = group.First().Source;
            var claimed = ExactCostRatio.Of(0m);
            foreach (var item in group)
            {
                if (!SameUnorderedReceipt(first, item.Source)) throw UnorderedPending();
                claimed = claimed.Add(ExactCostRatio.Of(item.Source.MatchedQuantity));
            }
            if (claimed.CompareTo(ExactCostRatio.Of(first.AcceptedQuantity!.Value)) > 0) throw UnorderedPending();
        }
        if (result.Count == 0 || total.CompareTo(ExactCostRatio.Of(source.Net!.Value)) != 0
            || functionalTotal.CompareTo(ExactCostRatio.Of(isTl ? source.Net!.Value : source.FunctionalNet!.Value)) != 0) throw UnorderedPending();
        return new(source.CompanyId, source.InvoiceId, source.Version, source.AdmissionId, source.InvoiceDate,
            source.FinalizedBy!, source.OfficialDocument!, [], result.OrderBy(x => x.Source.AcceptanceId).ThenBy(x => x.Source.AcceptanceLineId).ThenBy(x => x.InvoiceLineNo).ThenBy(x => x.InvoiceLineId).ToArray());
    }

    private static bool SameUnorderedReceipt(InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 first,
        InventoryPurchaseInvoiceUnorderedGoodsCostSourceV1 next) => first.AcceptanceLineId == next.AcceptanceLineId
        && first.AcceptanceVersion == next.AcceptanceVersion && first.ReceiptId == next.ReceiptId
        && first.MovementId == next.MovementId && first.LabelId == next.LabelId && first.LabelVersion == next.LabelVersion
        && first.ProductId == next.ProductId && first.ProductVersion == next.ProductVersion && first.UnitId == next.UnitId
        && first.UnitProfileId == next.UnitProfileId && first.UnitProfileVersion == next.UnitProfileVersion
        && first.QuantityScale == next.QuantityScale && first.AcceptedQuantity == next.AcceptedQuantity;
}
