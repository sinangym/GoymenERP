using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryPurchaseInvoiceCancellationCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>SAT-D544: a cancelled invoice whose goods were sold in the meantime. Only goods that can be followed one by one take this way.</summary>
public sealed partial class InventoryPurchaseInvoiceCancellationParticipant
{
    /// <param name="Receipts">Label to the receipt that brought it.</param>
    /// <param name="AfterInvoice">In the order they left, at the average that contained the invoice.</param>
    private sealed record SoldGoods(Guid ProductId, Guid LocationId, int CostClass, IReadOnlyDictionary<Guid, ReceivedLine> Receipts,
        IReadOnlyList<SoldLine> AfterInvoice, IReadOnlyList<SoldLine> BeforeInvoice, bool InStockAtInvoice);

    private sealed record ReceivedLine(Guid MovementId, int LineNumber, decimal Kilograms);

    private sealed record SoldLine(MovementRow Movement, MovementLineRow Line, MovementCostStampRow Stamp);

    private async Task<SoldGoods> TraceKnownAsync(InventoryPurchaseInvoiceCostApplicationResultV1 applied,
        InventoryPurchaseInvoiceCostPositionResultV1 position, CancellationToken token)
    {
        var receipts = applied.Receipts.Where(row => row.ProductId == position.ProductId && row.LocationId == position.LocationId
            && row.CostClass == position.CostClass).ToArray();
        RequireOneCost(receipts.Select(row => row.PreviouslyRecognizedTlValue.Value().Divide(row.InvoicedKg.Value())));
        RequireOneCost(receipts.Select(row => row.InvoiceTlValue.Value().Divide(row.InvoicedKg.Value())));
        if ((applied.InitialRecognitions ?? []).Any(line => line.ProductId == position.ProductId))
        {
            throw Refused(409, Codes.CostMixed);
        }

        return await TraceAsync(position.ProductId, position.LocationId, InventoryCostClasses.Of(position.CostClass), [.. receipts.Select(row => row.MovementId).Distinct()],
            position.PoolVersion, token);
    }

    private async Task<SoldGoods> TraceFirstCostAsync(InventoryPurchaseInvoiceCostApplicationResultV1 applied, Guid productId, Guid locationId, int costClass,
        IReadOnlyList<InventoryPurchaseFirstCostReceiptV1> receipts, CancellationToken token)
    {
        RequireOneCost(receipts.Select(row => row.InvoiceTlValue.Value().Divide(row.InvoicedPhysicalKg.Value())));
        var positions = applied.InitialRecognitions!.Where(line => line.ProductId == productId).SelectMany(line => line.Positions).ToArray();
        // A receipt that is only partly invoiced, or goods that lay elsewhere at the invoice, have no single cost of their own.
        if (applied.Receipts.Any(row => row.ProductId == productId)
            || receipts.GroupBy(row => row.AcceptanceId).Any(group => group.Sum(row => row.MatchedQuantity) != group.First().AcceptedQuantity)
            || positions.Any(row => !row.IncludedInCompanyPool)
            || positions.Any(row => applied.InitialRecognitions!.SelectMany(line => line.Receipts).All(item => item.ReceiptLocationId != row.LocationId)))
        {
            throw Refused(409, Codes.CostMixed);
        }

        var here = positions.Where(row => row.LocationId == locationId && InventoryCostClasses.Of(row.CostClass) == costClass).Select(row => (long?)row.PoolVersion).Max();
        return await TraceAsync(productId, locationId, costClass, [.. receipts.Select(row => row.ReceiptMovementId).Distinct()], here, token);
    }

    /// <summary>
    /// Every kilogram that was at the location since the first of these receipts must come from them and may only have been sold. The
    /// average's version chain then proves that the sales after the invoice are the only thing that changed it. A null
    /// <paramref name="invoiceVersion"/> means that nothing was left when the invoice came.
    /// </summary>
    private async Task<SoldGoods> TraceAsync(Guid productId, Guid locationId, int costClass, IReadOnlyCollection<Guid> receiptMovementIds,
        long? invoiceVersion, CancellationToken token)
    {
        var owner = (int)StockPartyKind.Company;
        var lines = await (from line in context.MovementLines.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on line.MovementId equals movement.Id
            join label in context.Labels.AsNoTracking() on line.LabelId equals label.Id
            where label.CostClass == costClass && line.LocationId == locationId && line.ProductId == productId && line.OwnerKind == owner && line.OwnerId == company.CompanyId
                && line.CustodianKind == owner && line.CustodianId == company.CompanyId
            select new { Line = line, Movement = movement }).ToListAsync(token);
        var received = lines.Where(row => receiptMovementIds.Contains(row.Movement.Id)).ToArray();
        if (received.Length != receiptMovementIds.Count || received.Any(row => row.Movement.Kind != (int)StockMovementKind.Receipt)
            || received.Select(row => row.Line.LabelId).Distinct().Count() != received.Length)
        {
            throw Refused(409, Codes.CostMixed);
        }

        var receipts = received.ToDictionary(row => row.Line.LabelId, row => new ReceivedLine(row.Movement.Id, row.Line.LineNumber, row.Line.QuantityKg));
        var began = received.Min(row => row.Movement.RecordedAtUtc);
        var others = lines.Where(row => !receipts.ContainsKey(row.Line.LabelId)).ToArray();
        if (others.Any(row => row.Movement.RecordedAtUtc >= began)
            || others.Sum(row => row.Line.Direction == (int)StockDirection.In ? row.Line.QuantityKg : -row.Line.QuantityKg) != 0m)
        {
            throw Refused(409, Codes.CostMixed);
        }

        var left = lines.Where(row => receipts.ContainsKey(row.Line.LabelId) && !receiptMovementIds.Contains(row.Movement.Id)
            && row.Movement.Kind is not ((int)StockMovementKind.Block or (int)StockMovementKind.Release)).ToArray();
        if (left.Any(row => row.Movement.Kind != (int)StockMovementKind.Issue || row.Line.Direction != (int)StockDirection.Out
            || row.Movement.SourceKind != StockMovementSourceKinds.DefiniteShipment))
        {
            throw Refused(409, Codes.GoodsLeft);
        }

        var balances = await context.Balances.AsNoTracking().Where(row => row.LocationId == locationId && row.ProductId == productId
            && row.OwnerKind == owner && row.OwnerId == company.CompanyId && row.CustodianKind == owner && row.CustodianId == company.CompanyId
            && row.QuantityKg != 0m && context.Labels.Any(label => label.Id == row.LabelId && label.CostClass == costClass)).Select(row => new { row.LabelId, row.QuantityKg }).ToListAsync(token);
        if (balances.Any(row => !receipts.ContainsKey(row.LabelId))
            || receipts.Any(receipt => balances.Where(row => row.LabelId == receipt.Key).Sum(row => row.QuantityKg)
                != receipt.Value.Kilograms - left.Where(row => row.Line.LabelId == receipt.Key).Sum(row => row.Line.QuantityKg)))
        {
            throw Refused(409, Codes.CostMixed);
        }

        var movementIds = left.Select(row => row.Movement.Id).ToArray();
        var stamps = await context.MovementCostStamps.AsNoTracking().Where(row => movementIds.Contains(row.MovementId) && row.CurrencyId == Tl)
            .ToListAsync(token);
        if (stamps.Count != left.Length)
        {
            throw Refused(503, Codes.Unavailable);
        }

        var sold = left.Select(row => new SoldLine(row.Movement, row.Line, stamps.Single(stamp => stamp.MovementId == row.Movement.Id
            && stamp.LineNumber == row.Line.LineNumber))).ToArray();
        var after = sold.Where(row => invoiceVersion is { } from && row.Stamp.Status == (int)InventoryMovementCostStampStatusV1.Known
            && row.Stamp.LedgerVersion >= from).OrderBy(row => row.Stamp.LedgerVersion).ToArray();
        if (invoiceVersion is { } version)
        {
            var pool = await InventoryStore.ReadCostPoolAsync(context, company, locationId, productId, Tl, costClass, token);
            if (pool is not { IsConsistent: true, ExactPosition: { } position })
            {
                throw Refused(503, Codes.Unavailable);
            }

            // A sale is stamped with the version it found and leaves the next one.
            if (after.Where((row, index) => row.Stamp.LedgerVersion != version + index || row.Stamp.UnitCostPerKg != position.AverageCostPerKg).Any()
                || pool.Version != version + after.Length
                || position.QuantityKg.CompareTo(ExactCostRatio.Of(balances.Sum(row => row.QuantityKg))) != 0)
            {
                throw Refused(409, Codes.StockCostChanged);
            }
        }

        return new(productId, locationId, costClass, receipts, after, [.. sold.Except(after)], invoiceVersion is not null);
    }

    private static void RequireOneCost(IEnumerable<ExactCostRatio> units)
    {
        ExactCostRatio? one = null;
        foreach (var unit in units)
        {
            if (one is not null && one.CompareTo(unit) != 0)
            {
                throw Refused(409, Codes.CostMixed);
            }

            one = unit;
        }
    }

    private async Task<InventoryPurchaseInvoiceCancellationPositionV1> ReturnToPreviousCostAsync(PurchaseInvoiceCostApplicationRow application,
        InventoryPurchaseInvoiceCostPositionResultV1 position, SoldGoods goods, List<InventoryShipmentCostCorrectionV1> corrections,
        InventoryCommandMetadata metadata, DateTimeOffset now, CancellationToken token)
    {
        var pool = await PoolAsync(position, token);
        var before = pool.ExactPosition!;
        var back = CancelledInvoiceCostCalculator.ReturnToPreviousCost(before, position.RecordedPoolValueEffect.Value(),
            [.. goods.AfterInvoice.Select(row => row.Line.QuantityKg)]);
        foreach (var (sale, adjustment) in goods.AfterInvoice.Zip(back.CostOfSalesAdjustments))
        {
            corrections.Add(await CorrectAsync(application, sale, sale.Stamp.UnitCostPerKg!.Value, back.PreviousUnitCost, adjustment, null,
                metadata, now, token));
        }

        var version = await InventoryStore.WriteCostPoolAsync(context, company, clock, goods.LocationId, goods.ProductId, Tl, pool, back.Position, token);
        return new(goods.ProductId, goods.LocationId, InventoryExactCostRatioV1.From(back.StockValueEffect), before.AverageCostPerKg,
            back.PreviousUnitCost, version, position.CostClass);
    }

    /// <summary>The goods lose their only cost: what is left waits, and so does everything that was sold with it.</summary>
    private async Task<InventoryPurchaseInvoiceCancellationPositionV1?> WithdrawFirstCostAsync(PurchaseInvoiceCostApplicationRow application,
        SoldGoods goods, List<InventoryShipmentCostCorrectionV1> corrections, InventoryCommandMetadata metadata, DateTimeOffset now,
        CancellationToken token)
    {
        foreach (var sale in goods.BeforeInvoice)
        {
            // Sold without a cost and priced by this invoice; what the invoice charged itself is undone with its own event.
            var last = await InventoryStore.LastCorrectionAsync(context, sale.Movement.Id, token);
            if (last is { Waits: true }) continue;
            var completion = last?.ResultJson is not null ? last.AsCompletion()
                : last is null ? await context.ShipmentCostCompletions.AsNoTracking().SingleOrDefaultAsync(row => row.MovementId == sale.Movement.Id, token) : null;
            if (completion is null)
            {
                if (last is null && sale.Stamp.Status != (int)InventoryMovementCostStampStatusV1.Known) continue;
                throw Refused(409, Codes.StockCostChanged);
            }

            var basis = last is null
                ? await context.ShipmentCostBases.AsNoTracking().Where(row => row.MovementId == sale.Movement.Id).Select(row => row.BasisJson).SingleAsync(token)
                : await context.ShipmentCostCorrections.AsNoTracking().Where(row => row.MovementId == sale.Movement.Id && row.BasisJson != null)
                    .OrderByDescending(row => row.Sequence).Select(row => row.BasisJson).FirstAsync(token);
            corrections.Add(await CorrectAsync(application, sale, completion.UnitCostPerKg, null,
                StoredShipmentCostCompletion.Read(completion.ResultJson, Json).CostOfSalesAdjustment.Value().Multiply(-1m), basis, metadata, now, token));
        }

        var stock = goods.Receipts.ToDictionary(row => row.Key, row => row.Value.Kilograms
            - goods.BeforeInvoice.Where(sale => sale.Line.LabelId == row.Key).Sum(sale => sale.Line.QuantityKg));
        var before = CancelledInvoiceCostCalculator.StockBeforeSales(stock,
            [.. goods.AfterInvoice.Select(sale => (sale.Line.LabelId, sale.Line.QuantityKg))]);
        foreach (var (sale, left) in goods.AfterInvoice.Zip(before))
        {
            var unit = sale.Stamp.UnitCostPerKg!.Value;
            corrections.Add(await CorrectAsync(application, sale, unit, null, ExactCostRatio.Of(unit).Multiply(-sale.Line.QuantityKg),
                BasisOf(goods, left), metadata, now, token));
        }

        if (!goods.InStockAtInvoice)
        {
            return null;
        }

        var pool = await InventoryStore.ReadCostPoolAsync(context, company, goods.LocationId, goods.ProductId, Tl, goods.CostClass, token);
        var position = pool.ExactPosition!;
        if (position.QuantityKg.Sign == 0)
        {
            return null;
        }

        var version = await InventoryStore.WriteCostPoolAsync(context, company, clock, goods.LocationId, goods.ProductId, Tl, pool,
            new ExactAverageCostPool(ExactCostRatio.Of(0m), 0m), token);
        return new(goods.ProductId, goods.LocationId, InventoryExactCostRatioV1.From(position.Value.Multiply(-1m)), position.AverageCostPerKg, 0m, version,
            InventoryCostClasses.NameOf(goods.CostClass));
    }

    private static string BasisOf(SoldGoods goods, IReadOnlyDictionary<Guid, decimal> left)
    {
        var zero = InventoryExactCostRatioV1.From(ExactCostRatio.Of(0m));
        return JsonSerializer.Serialize(new StoredShipmentCostBasis(StoredShipmentCostBasis.CurrentFormat, left.Values.Sum(), zero, zero,
            [.. left.Select(row => new StoredShipmentCostBasisPart(goods.Receipts[row.Key].MovementId, goods.Receipts[row.Key].LineNumber,
                InventoryExactCostRatioV1.From(ExactCostRatio.Of(row.Value)), InventoryExactCostRatioV1.From(ExactCostRatio.Of(1m)), []))]), Json);
    }

    private async Task<InventoryShipmentCostCorrectionV1> CorrectAsync(PurchaseInvoiceCostApplicationRow application, SoldLine sale,
        decimal previousUnit, decimal? unit, ExactCostRatio adjustment, string? basisJson, InventoryCommandMetadata metadata, DateTimeOffset now,
        CancellationToken token)
    {
        var last = await InventoryStore.LastCorrectionAsync(context, sale.Movement.Id, token);
        var row = new ShipmentCostCorrectionRow
        {
            CompanyId = company.CompanyId,
            MovementId = sale.Movement.Id,
            Sequence = (last?.Sequence ?? 0) + 1,
            Id = Guid.NewGuid(),
            Kind = (int)ShipmentCostCorrectionKind.InvoiceCancelled,
            CancelledInvoiceEventId = application.SourceEventId,
            PreviousUnitCostPerKg = previousUnit,
            UnitCostPerKg = unit,
            CostOfSalesAdjustmentJson = JsonSerializer.Serialize(InventoryExactCostRatioV1.From(adjustment), Json),
            BasisJson = basisJson,
            RecordedBy = metadata.ActorId,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            RecordedAtUtc = now,
        };
        context.ShipmentCostCorrections.Add(row);
        return InventoryStore.CorrectionView(row, sale.Movement.SourceId, sale.Line.ProductId, sale.Movement.OccurredAtUtc, sale.Line.QuantityKg);
    }

    private void Announce(Guid eventId, InventoryPurchaseInvoiceCancellationRequestV1 request, PurchaseInvoiceCostApplicationRow application,
        InventoryPurchaseInvoiceCostApplicationResultV1 applied, IReadOnlyList<InventoryPurchaseInvoiceCancellationPositionV1> positions,
        IReadOnlyList<InventoryShipmentCostCorrectionV1> corrections, InventoryCommandMetadata metadata, DateTimeOffset now)
    {
        var stock = positions.Aggregate(ExactCostRatio.Of(0m), (sum, row) => sum.Add(row.PoolValueEffect.Value()));
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = eventId,
            CompanyId = company.CompanyId,
            EventType = InventoryPurchaseInvoiceCostReversedOutboxV1.EventType,
            SchemaVersion = InventoryPurchaseInvoiceCostReversedOutboxV1.SchemaVersion,
            SourceOperation = InventoryPurchaseInvoiceCostReversedOutboxV1.SourceOperation,
            AggregateType = InventoryPurchaseInvoiceCostReversedOutboxV1.AggregateType,
            AggregateId = request.InvoiceId,
            AggregateVersion = request.FinalizedInvoiceVersion,
            Sequence = 1,
            PayloadJson = JsonSerializer.Serialize(new InventoryPurchaseInvoiceCostReversedV1(eventId, company.CompanyId, request.CancellationId,
                request.InvoiceId, application.SourceEventId, request.CancelledOn, metadata.ActorId, InventoryExactCostRatioV1.From(stock),
                applied.CostDifferenceEventId, InventoryExactCostRatioV1.From(applied.UnabsorbedTlDifference.Value().Multiply(-1m)), corrections), Json),
            OccurredAtUtc = now,
            RecordedAtUtc = now,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
        });
    }
}
