using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPurchaseInvoiceCostStoreV1
{
    private readonly HashSet<Guid> firstCostFencedLabels = [];

    private async Task<FirstCostReceiptPlan> PrepareFirstCostAsync(
        InventoryPurchaseInvoiceCostProjectionV1 source, InventoryPurchaseInvoiceCostReceiptV1 share,
        Guid movementId, Guid rootLabelId, Guid receiptLocationId, string receiptQuantityKg, MovementCostStampRow stamp,
        ReceiptCostBasis basis, CancellationToken token, ExactCostRatio? remainingPieceShareKg = null)
    {
        if (firstCostPrerequisites is null) throw Unavailable("purchase_invoice_cost_first_recognition_pending");
        var pending = await db.PendingMovementCosts.AsNoTracking().SingleOrDefaultAsync(x => x.MovementId == movementId
            && x.LineNumber == 1 && x.CurrencyId == Tl, token);
        var acceptedKg = decimal.Parse(receiptQuantityKg, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (pending is null || pending.LabelId != rootLabelId || pending.ProductId != share.ProductId
            || pending.QuantityKg != acceptedKg || stamp.UnitCostPerKg is not null || stamp.UnitCostRatioJson is not null
            || stamp.Amount is not null || acceptedKg <= 0m)
            throw Unavailable("purchase_invoice_cost_first_source_unavailable");
        var lineage = await InventoryCostLineageReader.ReadAsync(db, source.CompanyId, share.ProductId, rootLabelId, token);
        RequireCompany(source.CompanyId);
        if (await new LateDifferenceParts(db, company).IsAwayAsync([.. lineage.Labels.Where(x => x.RootShare.Sign > 0).Select(x => x.LabelId).Append(rootLabelId).Distinct()], token))
            throw new LateDifferenceParts.GoodsAwayException(share.ProductId);
        if (lineage.Outcome != InventoryCostLineageOutcome.Value || lineage.RemainingKg is null
            || lineage.NetShippedKg is null || lineage.NetShippedKg.Sign < 0
            || lineage.RemainingKg.Add(lineage.NetShippedKg).CompareTo(basis.EligibleKg) != 0)
            throw Unavailable("purchase_invoice_cost_first_physical_source_unavailable");
        if (lineage.Labels.Where(x => x.RootShare.Sign > 0).SelectMany(x => x.Positions)
            .Any(x => x.QuantityKg > 0m && (x.Owner.Kind != StockPartyKind.Company || x.Owner.Id != source.CompanyId)))
            throw Unavailable("purchase_invoice_cost_first_owner_unavailable");
        foreach (var label in lineage.Labels.Where(x => x.RootShare.Sign > 0).OrderBy(x => x.LabelId))
        {
            var actual = await db.Labels.SingleAsync(x => x.Id == label.LabelId, token);
            if (db.Entry(actual).Property(row => row.Version).OriginalValue != label.Version
                || actual.ProductId != share.ProductId || actual.ProductVersion != label.ProductVersion)
                throw Unavailable("purchase_invoice_cost_first_physical_source_changed");
            if (firstCostFencedLabels.Add(label.LabelId))
            {
                actual.Version = checked(actual.Version + 1);
                actual.UpdatedAtUtc = clock.GetUtcNow();
            }
        }
        var costClasses = await InventoryCostClasses.ReadAsync(db, source.CompanyId, lineage.Labels.Select(x => x.LabelId), token);
        var physical = lineage.Labels.Where(x => x.RootShare.Sign > 0)
            .SelectMany(label => label.Positions.Where(x => x.QuantityKg > 0m).Select(x => new
            {
                x.LocationId,
                Included = x.Owner.Kind == StockPartyKind.Company && x.Owner.Id == source.CompanyId
                    && x.Custodian.Kind == StockPartyKind.Company && x.Custodian.Id == source.CompanyId,
                Quantity = label.RootShare.Multiply(x.QuantityKg)
            }).Select(x => new { At = new FirstCostPlace(x.LocationId, x.Included ? costClasses[label.LabelId] : InventoryCostClasses.NotChosen), x.Included, x.Quantity }))
            .GroupBy(x => (x.At, x.Included)).ToArray();
        // Separate custody classes at one location cannot be conflated into a cost-pool share.
        var places = physical.Select(x => x.Key.At.LocationId).Distinct().ToArray();
        if (physical.Select(x => (x.Key.At.LocationId, x.Key.Included)).Distinct().Count() != places.Length)
            throw Unavailable("purchase_invoice_cost_first_position_ambiguous");
        var prerequisites = await firstCostPrerequisites.ReadAsync(source.CompanyId, source.InvoiceDate,
            places, token);
        RequireCompany(source.CompanyId);
        if (prerequisites is null) throw Unavailable("purchase_invoice_cost_first_profile_unavailable");
        var profile = prerequisites.Profile;
        if (profile is null || profile.CompanyId != source.CompanyId || profile.CurrencyId != Tl
            || profile.Operation != "accounting.journal-amount.v1" || profile.Profile is not { Version: > 0 } identity
            || identity.ProfileId == Guid.Empty || profile.Scale is < 0 or > 28 || !profile.IsActive
            || profile.EffectiveFrom > source.InvoiceDate || profile.EffectiveThrough is { } through && through < source.InvoiceDate
            || prerequisites.LocationCodes.Count != places.Length
            || places.Any(place => !prerequisites.LocationCodes.ContainsKey(place)))
            throw Unavailable("purchase_invoice_cost_first_profile_unavailable");
        var rootKg = basis.Cohort?.PendingRootKg ?? basis.EligibleKg;
        var purchaseQuantity = basis.Cohort?.PendingQuantity ?? basis.EligibleQuantity;
        var remainingKg = basis.Cohort?.PendingStockKg ?? lineage.RemainingKg;
        if (rootKg.Sign <= 0 || purchaseQuantity.Sign <= 0) throw Unavailable("purchase_invoice_cost_first_pending_source_unavailable");
        var stockFraction = lineage.RemainingKg.Sign == 0 ? ExactCostRatio.Of(0m) : remainingKg.Divide(lineage.RemainingKg);
        var netShippedKg = rootKg.Subtract(remainingKg);
        var stockShares = physical.Select(x => new PurchaseFirstCostStockShare(x.Key.At.Key,
            prerequisites.LocationCodes[x.Key.At.LocationId], share.InvoiceLineNo,
            x.Aggregate(ExactCostRatio.Of(0m), (sum, position) => sum.Add(position.Quantity)).Multiply(stockFraction)))
            .Where(x => x.RootQuantityKg.Sign > 0).ToArray();
        // ALS-D122/D123/D124 (switch on, piece share without an explicit return source): the current remaining share; otherwise as before.
        var invoicedKg = remainingPieceShareKg ?? PurchaseInvoiceKilogramShare.Of(rootKg, share.MatchedQuantity, purchaseQuantity);
        var physicalSource = new InventoryPurchaseFirstCostPhysicalSourceV1(PurchaseFirstCostAllocationCalculator.Version,
            source.CompanyId, share.AcceptanceId, share.InvoiceLineId, share.InvoiceLineNo, movementId, rootLabelId,
            share.ProductId, share.MatchedQuantity, share.AcceptedQuantity,
            basis.Cohort is null ? "receipt-root-proportional" : "explicit-supplier-return-source",
            Ratio(lineage.RemainingKg), Ratio(lineage.NetShippedKg), lineage.Labels.Where(x => x.RootShare.Sign > 0)
                .Select(label => new InventoryPurchaseFirstCostLabelV1(label.LabelId, label.Version, checked(label.Version + 1),
                    label.ProductVersion, Ratio(label.RootShare), label.Positions.Select(position =>
                        new InventoryPurchaseFirstCostPhysicalPositionV1(position.Owner.Kind, position.Owner.Id,
                            position.Custodian.Kind, position.Custodian.Id, position.LocationId, position.Block, position.QuantityKg)).ToArray(),
                    InventoryCostClasses.NameOf(costClasses[label.LabelId]))).ToArray(),
            lineage.Shipments.Select(shipment => new InventoryPurchaseFirstCostShipmentV1(shipment.ShipmentId, shipment.MovementId,
                shipment.LineNumber, shipment.LoadingInstructionLineId, shipment.LabelId, shipment.ProductId, shipment.ProductVersion,
                shipment.LocationId, shipment.QuantityKg, Ratio(shipment.RootShare), Ratio(shipment.NetRootQuantityKg),
                shipment.Returns.Select(item => new InventoryPurchaseFirstCostReturnV1(item.ReturnId, item.MovementId,
                    item.LineNumber, item.SourceIssueMovementId, item.QuantityKg, item.RecordedAtUtc)).ToArray(), shipment.RecordedAtUtc,
                WeighingEntryKg: shipment.WeighingEntryKg)).ToArray(),
            basis.Reversals.Count == 0 ? null : basis.Reversals,
            basis.Cohort is null ? null : new(Ratio(rootKg), Ratio(remainingKg), Ratio(purchaseQuantity), basis.Cohort.Preview));
        var physicalJson = JsonSerializer.Serialize(physicalSource, Json);
        var consumedKg = netShippedKg.Multiply(invoicedKg).Divide(rootKg);
        var consumedExact = share.TlNetShare.Value().Multiply(netShippedKg).Divide(rootKg);
        return new(share, profile, new(share.AcceptanceId, movementId, rootLabelId, receiptLocationId,
            share.MatchedQuantity, share.AcceptedQuantity, Ratio(ExactCostRatio.Of(acceptedKg)), Ratio(invoicedKg),
            share.TlNetShare, Ratio(consumedKg), Ratio(consumedExact), physicalJson,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(physicalJson)))),
            new(share.TlNetShare.Value(), rootKg, invoicedKg, netShippedKg, stockShares),
            physical.ToDictionary(x => x.Key.At.Key, x => (x.Key.At, x.Key.Included)), HasFullyReturnedShipmentWitness(lineage));
    }

    // The input is the owner reader's reconciled snapshot, not a client-supplied quantity or inferred shipment.
    internal static bool HasFullyReturnedShipmentWitness(InventoryCostLineageSnapshot lineage) =>
        lineage.Outcome == InventoryCostLineageOutcome.Value && lineage.NetShippedKg is { Sign: 0 }
        && lineage.Shipments.Any(shipment => shipment.QuantityKg > 0m && shipment.RootShare.Sign > 0
            && shipment.NetRootQuantityKg.Sign == 0 && shipment.Returns.Any(returned => returned.QuantityKg > 0m
                && returned.SourceIssueMovementId == shipment.MovementId));

    private sealed record FirstCostReceiptPlan(InventoryPurchaseInvoiceCostReceiptV1 Share, MoneyProfileV1 Profile,
        InventoryPurchaseFirstCostReceiptV1 Receipt, PurchaseFirstCostReceiptShare Allocation,
        IReadOnlyDictionary<string, (FirstCostPlace At, bool Included)> Included, bool HasFullyReturnedShipmentWitness);

    /// <summary>One cost pool of the product; goods of ours held by others have none and count without a class.</summary>
    private sealed record FirstCostPlace(Guid LocationId, int CostClass)
    {
        public string Key => CostClass == InventoryCostClasses.NotChosen ? LocationId.ToString("D") : FormattableString.Invariant($"{LocationId:D}/{CostClass}");
    }

    private async Task<InventoryPurchaseFirstCostRecognitionV1> RecognizeFirstCostLineAsync(
        InventoryPurchaseInvoiceCostProjectionV1 source, IReadOnlyList<FirstCostReceiptPlan> plans, CancellationToken token)
    {
        var first = plans[0]; var profile = first.Profile;
        if (plans.Any(x => x.Share.InvoiceLineId != first.Share.InvoiceLineId || x.Share.InvoiceLineNo != first.Share.InvoiceLineNo
            || x.Share.ProductId != first.Share.ProductId || x.Profile != profile))
            throw Unavailable("purchase_invoice_cost_first_line_source_conflict");
        var locations = plans.SelectMany(x => x.Included).GroupBy(x => x.Key).ToArray();
        if (locations.Any(x => x.Select(value => value.Value).Distinct().Count() != 1))
            throw Unavailable("purchase_invoice_cost_first_position_ambiguous");
        var includedByLocation = locations.ToDictionary(x => x.Key, x => x.First().Value);
        var codes = plans.SelectMany(x => x.Allocation.Stock).GroupBy(x => x.Key)
            .ToDictionary(x => x.Key, x => x.First().LocationCode);
        var split = PurchaseFirstCostAllocationCalculator.AllocateLine(plans.Select(x => x.Allocation).ToArray(), profile.Scale);
        var positions = new List<InventoryPurchaseFirstCostPositionV1>();
        foreach (var allocated in split.Stock)
        {
            var (place, included) = includedByLocation[allocated.Key];
            var location = place.LocationId;
            var actualEffect = ExactCostRatio.Of(0m); long version = 0;
            if (included)
            {
                var pool = await InventoryStore.ReadCostPoolAsync(db, company, location, first.Share.ProductId, Tl, place.CostClass, token);
                RequireCompany(source.CompanyId);
                if (!pool.IsConsistent) throw Unavailable("purchase_invoice_cost_first_pool_unavailable");
                var before = pool.ExactPosition ?? new ExactAverageCostPool(ExactCostRatio.Of(0m), 0m);
                var after = before.Add(allocated.InvoicedQuantityKg, allocated.TlValue);
                if (after.AverageCostPerKg >= 100_000_000_000_000m) throw Unavailable("purchase_invoice_cost_pool_overflow");
                version = await InventoryStore.WriteCostPoolAsync(db, company, clock, location, first.Share.ProductId, Tl, pool, after, token);
                actualEffect = after.Value.Subtract(before.Value);
            }
            positions.Add(new(location, codes[allocated.Key], Ratio(allocated.InvoicedQuantityKg), Ratio(allocated.TlValue),
                Ratio(actualEffect), Ratio(included ? actualEffect.Subtract(allocated.TlValue) : ExactCostRatio.Of(0m)), version, included,
                InventoryCostClasses.NameOf(place.CostClass)));
        }
        var invoiceValue = plans.Aggregate(ExactCostRatio.Of(0m), (sum, x) => sum.Add(x.Allocation.InvoiceTlValue));
        return new(PurchaseFirstCostAllocationCalculator.Version, first.Share.InvoiceLineId, first.Share.InvoiceLineNo,
            first.Share.ProductId, Ratio(split.InvoicedQuantityKg), Ratio(invoiceValue), Ratio(split.ConsumedQuantityKg),
            split.ConsumedTlAmount, Ratio(split.ConsumedExactTlAmount), Ratio(split.ConsumedRoundingResidue), profile.CurrencyId,
            profile.Profile.ProfileId, profile.Profile.Version, profile.Scale, source.InvoiceDate,
            plans.OrderBy(x => x.Share.AcceptanceId).Select(x => x.Receipt).ToArray(), positions);
    }
}
