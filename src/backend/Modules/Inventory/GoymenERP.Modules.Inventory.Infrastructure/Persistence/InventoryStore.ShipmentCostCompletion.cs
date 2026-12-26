using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>What brought the missing cost: the user, and the command or event it came with.</summary>
internal sealed record ShipmentCostCompletionCause(string CompletedBy, string CorrelationId, string? CausationId, DateTimeOffset OccurredAtUtc);

public sealed partial class InventoryStore
{
    /// <param name="Reopened">Null for a shipment that never had a cost.</param>
    private sealed record WaitingShipment(ShipmentCostBasisRow Basis, MovementRow Movement, MovementLineRow Line, MovementCostStampRow Stamp,
        ShipmentCostCorrectionRow? Reopened)
    {
        public bool OfProduction => Movement.SourceKind == InventoryManufacturingRealizationContractV1.InputIssueSourceKind;
    }

    private const decimal AverageLimit = 100_000_000_000_000m;

    /// <summary>
    /// SAT-D534: gives every waiting shipment of these products whose stock now has all its costs the average of the day of its sale.
    /// Called in the transaction that recorded the cost, after its own pool effects and before the save. A shipment that cannot be
    /// completed stays on the waiting list; it never stops the invoice or the production cost. A production issue that waited gets its cost
    /// the same way (ASSUMPTION-URTD125-2).
    /// </summary>
    internal static async Task<IReadOnlyList<ShipmentCostCompletionRow>> CompleteWaitingShipmentsAsync(InventoryDbContext context,
        ICompanyContext company, TimeProvider clock, IReadOnlyCollection<Guid> productIds, ShipmentCostCompletionCause cause,
        CancellationToken token)
    {
        var companyId = company.CompanyId;
        var waiting = await (from basis in context.ShipmentCostBases.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on basis.MovementId equals movement.Id
            join line in context.MovementLines.AsNoTracking() on basis.MovementId equals line.MovementId
            join stamp in context.MovementCostStamps.AsNoTracking()
                on new { line.MovementId, line.LineNumber } equals new { stamp.MovementId, stamp.LineNumber }
            where basis.BasisJson != null && productIds.Contains(line.ProductId)
                && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                && !context.ShipmentCostCompletions.Any(done => done.MovementId == basis.MovementId)
                && !context.Movements.Any(back => back.SourceId == basis.MovementId
                    && (back.Kind == (int)StockMovementKind.DefiniteShipmentReversal
                        || back.Kind == (int)StockMovementKind.Return && back.SourceKind == InventoryCustomerReturnContractV1.SourceKind))
            select new WaitingShipment(basis, movement, line, stamp, null)).ToListAsync(token);
        // SAT-D544: sold at the cost of an invoice that was cancelled since; nothing of that cost is left in the stock or in the sale.
        waiting.AddRange((await (from correction in context.ShipmentCostCorrections.AsNoTracking()
            join movement in context.Movements.AsNoTracking() on correction.MovementId equals movement.Id
            join line in context.MovementLines.AsNoTracking() on correction.MovementId equals line.MovementId
            join stamp in context.MovementCostStamps.AsNoTracking()
                on new { line.MovementId, line.LineNumber } equals new { stamp.MovementId, stamp.LineNumber }
            where correction.BasisJson != null && productIds.Contains(line.ProductId)
                && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                && !context.ShipmentCostCorrections.Any(later => later.MovementId == correction.MovementId && later.Sequence > correction.Sequence)
                && !context.Movements.Any(back => back.SourceId == correction.MovementId
                    && (back.Kind == (int)StockMovementKind.DefiniteShipmentReversal
                        || back.Kind == (int)StockMovementKind.Return && back.SourceKind == InventoryCustomerReturnContractV1.SourceKind))
            select new { correction, movement, line, stamp }).ToListAsync(token)).Select(row => new WaitingShipment(
                new ShipmentCostBasisRow { CompanyId = companyId, MovementId = row.movement.Id, BasisJson = row.correction.BasisJson },
                row.movement, row.line, row.stamp, row.correction)));
        var completed = new List<ShipmentCostCompletionRow>();
        foreach (var shipment in waiting.OrderBy(row => row.Movement.OccurredAtUtc).ThenBy(row => row.Movement.Id))
        {
            // The rest of the goods may have changed its class since (URT-D128); the late cost follows the goods.
            var costClass = (await InventoryCostClasses.ReadAsync(context, companyId, [shipment.Line.LabelId], token))[shipment.Line.LabelId];
            var pool = await ReadCostPoolAsync(context, company, shipment.Line.LocationId, shipment.Line.ProductId,
                SettingsCurrencyIdentitiesV1.TurkishLira, costClass, token);
            var basis = JsonSerializer.Deserialize<StoredShipmentCostBasis>(shipment.Basis.BasisJson!, CostJson)!;
            if (!pool.IsConsistent || basis.Unpriced.Any(part => pool.UnpricedRoots.Any(root => root.MovementId == part.MovementId)))
            {
                continue;
            }

            var returned = shipment.OfProduction ? await ReturnedFromProductionAsync(context, shipment, token) : new(0m, ExactCostRatio.Of(0m));
            var leftKg = shipment.Line.QuantityKg - returned?.QuantityKg ?? 0m;
            if (leftKg <= 0m)
            {
                continue;
            }

            InventoryIssueCostCurrencyV1? currency = null;
            var units = new Dictionary<(Guid, int), ExactCostRatio>();
            var recognized = ExactCostRatio.Of(0m);
            var rounding = ExactCostRatio.Of(0m);
            foreach (var part in basis.Unpriced)
            {
                if (await ReadLateCostAsync(context, companyId, part, shipment.Movement.Id, token) is { } cost)
                {
                    units.Add((part.MovementId, part.LineNumber), cost.Unit);
                    recognized = recognized.Add(cost.RecognizedShare);
                    rounding = rounding.Add(cost.RecognizedShare).Subtract(cost.ChargedShare);
                    if (cost.MadeLabelId == shipment.Line.LabelId) currency = cost.MadeCurrency;
                }
            }

            var poolValueOut = shipment.Reopened is null && shipment.Stamp.PoolEffectJson is { } effect
                ? JsonSerializer.Deserialize<MovementPoolEffect>(effect, CostJson)!.RecordedValue.Value().Multiply(-1m) : ExactCostRatio.Of(0m);
            poolValueOut = poolValueOut.Subtract(returned!.PoolValue);
            if (poolValueOut.Sign < 0)
            {
                continue;
            }

            var result = ShipmentCostCompletionCalculator.Calculate(basis.ToBasis(), units, leftKg,
                shipment.Basis.WeighingEntryKg, poolValueOut, recognized,
                pool.ExactPosition ?? new ExactAverageCostPool(ExactCostRatio.Of(0m), 0m), shipmentCancelled: false);
            if (result is not { Status: ShipmentCostCompletionStatus.Completed, UnitCost: < AverageLimit and var unit, Applied: { } applied }
                || applied.Position.AverageCostPerKg >= AverageLimit)
            {
                continue;
            }

            // What no stock can carry any more stays with the goods in production; nothing of it is lost and none of it is sold.
            var issueUnit = applied.UnabsorbedDifference.Sign == 0 ? unit
                : ExactCostRatio.Of(unit).Add(applied.UnabsorbedDifference.Divide(leftKg)).Round(8);
            if (shipment.OfProduction && issueUnit < 0m)
            {
                continue;
            }

            var version = applied.AbsorbedDifference.Sign == 0 ? pool.Version
                : await WriteCostPoolAsync(context, company, clock, shipment.Line.LocationId, shipment.Line.ProductId,
                    SettingsCurrencyIdentitiesV1.TurkishLira, pool, applied.Position, token);
            var row = new ShipmentCostCompletionRow
            {
                CompanyId = companyId,
                MovementId = shipment.Movement.Id,
                Id = Guid.NewGuid(),
                UnitCostPerKg = unit,
                ResultJson = JsonSerializer.Serialize(new StoredShipmentCostCompletion(StoredShipmentCostCompletion.CurrentFormat,
                    Ratio(result.ShipmentValue!), Ratio(result.WeighingEntryValue!), Ratio(poolValueOut), Ratio(recognized),
                    Ratio(result.PoolDifference!), Ratio(applied.AbsorbedDifference), Ratio(applied.UnabsorbedDifference),
                    Ratio(applied.RecordedPoolValueEffect), Ratio(result.CostOfSalesAdjustment!), version, Ratio(rounding),
                    shipment.OfProduction ? new(leftKg, issueUnit, shipment.Stamp.EntryCurrencyStatus == (int)InventoryIssueCostCurrencyStatusV1.Unreadable
                        ? currency : null) : null,
                    costClass == shipment.Stamp.CostClass ? null : costClass), CostJson),
                CompletedBy = cause.CompletedBy,
                CorrelationId = cause.CorrelationId,
                CompletedAtUtc = clock.GetUtcNow(),
                OfProduction = shipment.OfProduction,
            };
            if (shipment.Reopened is { } reopened)
            {
                context.ShipmentCostCorrections.Add(new ShipmentCostCorrectionRow
                {
                    CompanyId = companyId, MovementId = row.MovementId, Sequence = reopened.Sequence + 1, Id = row.Id,
                    Kind = (int)ShipmentCostCorrectionKind.CostGiven, UnitCostPerKg = unit,
                    CostOfSalesAdjustmentJson = JsonSerializer.Serialize(Ratio(result.CostOfSalesAdjustment!), CostJson),
                    ResultJson = row.ResultJson, RecordedBy = row.CompletedBy, CorrelationId = row.CorrelationId, CausationId = cause.CausationId,
                    RecordedAtUtc = row.CompletedAtUtc,
                });
            }
            else
            {
                context.ShipmentCostCompletions.Add(row);
            }

            if (shipment.OfProduction)
            {
                await InventoryProductionCostEvents.ReviseMaterialCostAsync(context, row.MovementId, ExactCostRatio.Of(issueUnit),
                    new(row.CompletedBy, string.Empty, [], cause.CorrelationId, cause.CausationId, string.Empty, string.Empty), row.CompletedAtUtc, token);
                completed.Add(row);
                continue;
            }

            Announce(context, row, shipment.Movement, cause);
            if (shipment.Basis.WeighingEntryMovementId is { } entryId)
            {
                AnnounceWeighingValue(context, row, shipment.Movement, shipment.Line, shipment.Stamp, entryId, shipment.Basis.WeighingEntryKg,
                    result.WeighingEntryValue!, Math.Max(version, 1), cause);
            }

            completed.Add(row);
        }

        return completed;

        static InventoryExactCostRatioV1 Ratio(ExactCostRatio value) => InventoryExactCostRatioV1.From(value);
    }

    internal static AuditEventDraft CompletionAudit(ShipmentCostCompletionRow row, string actorType, string actor, string permission,
        IReadOnlyCollection<string> roles, string channel, string? clientIp, string? userAgent, string? causation, string key) =>
        new(row.CompanyId, InventoryShipmentCostCompletedOutboxV1.SourceOperation, InventoryShipmentCostCompletedOutboxV1.AggregateType,
            row.Id.ToString("D"), "Completed", null, 1, actorType, actor, permission, roles, "{}", row.ResultJson,
            row.OfProduction ? "Eksik maliyet geldi; üretime çıkışın maliyeti çıkış günü ortalamasıyla tamamlandı."
                : "Eksik maliyet geldi; sevkin maliyeti satış günü ortalamasıyla tamamlandı.", null, AuditAiInvolvement.None, null, channel, clientIp,
            userAgent, row.CorrelationId, causation, key);

    private static void Announce(InventoryDbContext context, ShipmentCostCompletionRow row, MovementRow shipment, ShipmentCostCompletionCause cause)
    {
        var eventId = Guid.NewGuid();
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            Id = eventId,
            CompanyId = row.CompanyId,
            EventType = InventoryShipmentCostCompletedOutboxV1.EventType,
            SchemaVersion = InventoryShipmentCostCompletedOutboxV1.SchemaVersion,
            SourceOperation = InventoryShipmentCostCompletedOutboxV1.SourceOperation,
            AggregateType = InventoryShipmentCostCompletedOutboxV1.AggregateType,
            AggregateId = row.Id,
            AggregateVersion = 1,
            Sequence = 1,
            PayloadJson = JsonSerializer.Serialize(new InventoryShipmentCostCompletedV1(eventId, row.CompanyId, shipment.SourceId,
                row.MovementId, row.Id, InventoryWeighingDifferenceOutbox.BusinessDate(shipment.OccurredAtUtc),
                InventoryWeighingDifferenceOutbox.BusinessDate(row.CompletedAtUtc)), CostJson),
            OccurredAtUtc = cause.OccurredAtUtc,
            CorrelationId = cause.CorrelationId,
            CausationId = cause.CausationId,
            RecordedAtUtc = row.CompletedAtUtc,
        });
    }

    private static void AnnounceWeighingValue(InventoryDbContext context, ShipmentCostCompletionRow row, MovementRow shipment, MovementLineRow line,
        MovementCostStampRow stamp, Guid entryId, decimal entryKg, ExactCostRatio value, long ledgerVersion, ShipmentCostCompletionCause cause)
    {
        var eventId = Guid.NewGuid();
        var companyId = row.CompanyId;
        context.OutboxMessages.Add(InventoryWeighingDifferenceOutbox.Row(eventId, companyId,
            InventoryWeighingDifferenceOutboxV1.ValuedEventType, InventoryShipmentCostCompletedOutboxV1.SourceOperation, entryId, 1,
            JsonSerializer.Serialize(new InventoryWeighingDifferenceEntryValuedV1(eventId, companyId, entryId, 1, 1, shipment.SourceId,
                line.ProductId, line.LabelId, Domain.Quantities.Kilograms.Of(entryKg).ToString(), stamp.CurrencyId,
                InventoryExactCostRatioV1.From(ExactCostRatio.Of(row.UnitCostPerKg)), InventoryExactCostRatioV1.From(value),
                row.UnitCostPerKg, InventoryExactCostRatioV1.ScalarOf(value), stamp.RecordedAtUtc, ledgerVersion,
                InventoryWeighingDifferenceOutbox.BusinessDate(shipment.OccurredAtUtc), row.Id, shipment.RecordedBy, row.CompletedBy,
                InventoryWeighingDifferenceOutbox.BusinessDate(row.CompletedAtUtc)), CostJson),
            cause.OccurredAtUtc, row.CompletedAtUtc,
            new InventoryCommandMetadata(row.CompletedBy, string.Empty, [], cause.CorrelationId, cause.CausationId, string.Empty, string.Empty)));
    }

    /// <param name="Unit">The cost per kg of the entry's part that had none when the shipment left.</param>
    /// <param name="RecognizedShare">
    /// What that late cost itself already charged to the cost of sales for this shipment, before its one money rounding: the rounding
    /// remainder was left in the stock then and stays there.
    /// </param>
    /// <param name="ChargedShare">The same share of the amount that was really charged, after that rounding.</param>
    /// <param name="MadeLabelId">The production output whose own closing gave the cost, with the currency its goods carry since then.</param>
    private sealed record LateCost(ExactCostRatio Unit, ExactCostRatio RecognizedShare, ExactCostRatio ChargedShare,
        Guid? MadeLabelId = null, InventoryIssueCostCurrencyV1? MadeCurrency = null);

    private sealed record ReturnedFromProduction(decimal QuantityKg, ExactCostRatio PoolValue);

    /// <summary>
    /// What came back of a production issue before its cost, and what the priced stock got with it. Null when a return of the same goods
    /// does not say which issue it belongs to: then nobody can say how much of this one is still in production.
    /// </summary>
    private static async Task<ReturnedFromProduction?> ReturnedFromProductionAsync(InventoryDbContext context, WaitingShipment issue, CancellationToken token)
    {
        var returns = await (from movement in context.Movements.AsNoTracking()
            join line in context.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
            join stamp in context.MovementCostStamps.AsNoTracking()
                on new { line.MovementId, line.LineNumber } equals new { stamp.MovementId, stamp.LineNumber }
            where movement.SourceId == issue.Movement.SourceId && line.LabelId == issue.Line.LabelId
                && movement.SourceKind == InventoryManufacturingRealizationContractV1.InputReturnSourceKind
                && stamp.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            select new { line.QuantityKg, stamp.SourceIssueMovementId, stamp.PoolEffectJson }).ToListAsync(token);
        if (returns.Any(row => row.SourceIssueMovementId is null)) return null;
        var own = returns.Where(row => row.SourceIssueMovementId == issue.Movement.Id).ToArray();
        return new(own.Sum(row => row.QuantityKg), own.Where(row => row.PoolEffectJson is not null).Aggregate(ExactCostRatio.Of(0m), (sum, row) =>
            sum.Add(JsonSerializer.Deserialize<MovementPoolEffect>(row.PoolEffectJson!, CostJson)!.RecordedValue.Value())));
    }

    /// <summary>Null when neither an invoice nor a production cost gives the entry's cost; nothing is estimated.</summary>
    private static async Task<LateCost?> ReadLateCostAsync(InventoryDbContext context, Guid companyId, StoredShipmentCostBasisPart part,
        Guid shipmentMovementId, CancellationToken token)
    {
        var effects = await context.PurchaseInvoiceReceiptCostEffects.Where(row => row.MovementId == part.MovementId).ToListAsync(token);
        effects.AddRange(context.PurchaseInvoiceReceiptCostEffects.Local.Where(row => row.CompanyId == companyId
            && row.MovementId == part.MovementId && !effects.Contains(row)));
        effects.RemoveAll(row => part.CountedInvoiceEvents.Contains(row.SourceEventId));
        if (effects.Count > 0)
        {
            var zero = ExactCostRatio.Of(0m);
            var (value, kilograms, share, charged) = (zero, zero, zero, zero);
            foreach (var effect in effects)
            {
                var receipt = InventoryPurchaseInvoiceCostStoreV1.FirstCostReceipt(effect);
                value = value.Add(receipt.InvoiceTlValue.Value());
                kilograms = kilograms.Add(receipt.InvoicedPhysicalKg.Value());
                var exact = InvoiceShare(receipt, shipmentMovementId);
                share = share.Add(exact);
                charged = charged.Add(await ChargedInvoiceShareAsync(context, companyId, effect, exact, token));
            }

            return new(value.Divide(kilograms), share, charged);
        }

        var recognitions = await context.MovementCostRecognitions.Where(row => row.MovementId == part.MovementId
            && row.LineNumber == part.LineNumber && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).ToListAsync(token);
        recognitions.AddRange(context.MovementCostRecognitions.Local.Where(row => row.CompanyId == companyId && row.MovementId == part.MovementId
            && row.LineNumber == part.LineNumber && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira && !recognitions.Contains(row)));
        foreach (var generationId in recognitions.Select(row => row.GenerationId).OfType<Guid>())
        {
            var generation = context.ManufacturingCostGenerations.Local.SingleOrDefault(row => row.CompanyId == companyId && row.Id == generationId)
                ?? await context.ManufacturingCostGenerations.SingleOrDefaultAsync(row => row.Id == generationId, token);
            if (generation is not { State: (int)InventoryManufacturingCostGenerationStateV1.Recognized }) continue;
            var output = JsonSerializer.Deserialize<InventoryManufacturingCostGenerationResultV1>(generation.LastResultJson, CostJson)!
                .Outputs.Single(row => row.ReceiptMovementId == part.MovementId);
            if (output is not { OriginalTlAmount: { } amount, NetQuantityKg: > 0m }) return null;
            var unit = ExactCostRatio.Of(amount).Divide(output.NetQuantityKg);
            var madeCurrency = output.TlUnitCostPerKg is > 0m ? MadeHere(generation.Id, generation.Version) : null;
            if (output.ProductionConsumption is { } production
                && production.Issues.SingleOrDefault(row => row.MovementId == shipmentMovementId) is { } used)
            {
                var held = used.NetRootQuantityKg.Value();
                return new(unit, unit.Multiply(held), ExactCostRatio.Of(production.TlAmount).Multiply(held).Divide(production.NetRootQuantityKg.Value()),
                    output.LabelId, madeCurrency);
            }

            var shipped = output.ConsumedCostLineage?.Shipments.SingleOrDefault(row => row.MovementId == shipmentMovementId);
            if (shipped is null) return new(unit, ExactCostRatio.Of(0m), ExactCostRatio.Of(0m), output.LabelId, madeCurrency);
            var root = shipped.NetRootQuantityKg.Value();
            var whole = output.ConsumedCostLineage!.NetShippedRootQuantityKg.Value();
            return new(unit, unit.Multiply(root), whole.Sign == 0 ? ExactCostRatio.Of(0m)
                : ExactCostRatio.Of(output.ConsumedTlDifference ?? 0m).Multiply(root).Divide(whole));
        }

        return null;
    }

    private static ExactCostRatio InvoiceShare(InventoryPurchaseFirstCostReceiptV1 receipt, Guid shipmentMovementId)
    {
        var physical = JsonSerializer.Deserialize<InventoryPurchaseFirstCostPhysicalSourceV1>(receipt.PhysicalSourceJson, CostJson)!;
        return physical.Shipments.SingleOrDefault(row => row.MovementId == shipmentMovementId) is { NetRootQuantityKg: var net } && net.Value().Sign > 0
            ? receipt.ConsumedExactTlAmount.Value().Multiply(net.Value()).Divide(physical.NetShippedRootQuantityKg.Value())
            : ExactCostRatio.Of(0m);
    }

    /// <summary>The charged amount is rounded once for the whole invoice line; each shipment has its exact part of that amount.</summary>
    private static async Task<ExactCostRatio> ChargedInvoiceShareAsync(InventoryDbContext context, Guid companyId,
        PurchaseInvoiceReceiptCostEffectRow effect, ExactCostRatio exactShare, CancellationToken token)
    {
        if (exactShare.Sign == 0) return exactShare;
        var application = context.PurchaseInvoiceCostApplications.Local.SingleOrDefault(row => row.CompanyId == companyId
                && row.SourceEventId == effect.SourceEventId)
            ?? await context.PurchaseInvoiceCostApplications.SingleAsync(row => row.SourceEventId == effect.SourceEventId, token);
        var line = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(application.ResultJson, CostJson)!
            .InitialRecognitions!.Single(row => row.InvoiceLineId == effect.InvoiceLineId);
        return exactShare.Multiply(ExactCostRatio.Of(line.ConsumedTlAmount)).Divide(line.ConsumedExactTlAmount.Value());
    }

    internal const string CompletedShipmentLinesUnsupported = "inventory_shipment_cost_completion_lines_unsupported";

    /// <summary>What a kilogram of a completed shipment brings back when it returns.</summary>
    private async Task<ExactCostRatio> CompletedReturnUnitAsync(ShipmentCostCompletionRow row, CancellationToken token)
    {
        var stored = StoredShipmentCostCompletion.Read(row.ResultJson, CostJson);
        if (stored.ProductionIssue is { } issue) return ExactCostRatio.Of(issue.UnitCostPerKg);
        // The completed value is the value of the one line a shipment has; more lines would share it in a way nobody recorded.
        var lines = await dbContext.MovementLines.AsNoTracking().Where(line => line.MovementId == row.MovementId)
            .Select(line => line.QuantityKg).Take(2).ToListAsync(token);
        if (lines is not [var shippedKg])
            throw new InventoryStoreException(CompletedShipmentLinesUnsupported, "Maliyeti tamamlanan sevkin tek satırı yok; iade maliyeti hesaplanmadı.");
        return ShipmentCostCompletionCalculator.ReturnUnitCost(stored.ShipmentValue.Value(), stored.RoundingLeftInStock.Value(), shippedKg);
    }

    /// <summary>
    /// The completed cost of this shipment movement, or of its weighing-difference entry; goods that come back enter with it.
    /// </summary>
    private async Task<ShipmentCostCompletionRow?> CompletedCostAsync(Guid movementId, Guid currency, CancellationToken token)
    {
        if (currency != SettingsCurrencyIdentitiesV1.TurkishLira) return null;
        return await LastCorrectionAsync(dbContext, movementId, token) is { } correction
            ? correction.ResultJson is null ? null : correction.AsCompletion()
            : await (from completion in dbContext.ShipmentCostCompletions.AsNoTracking()
                join basis in dbContext.ShipmentCostBases.AsNoTracking() on completion.MovementId equals basis.MovementId
                where basis.MovementId == movementId || basis.WeighingEntryMovementId == movementId
                select completion).SingleOrDefaultAsync(token);
    }
}
