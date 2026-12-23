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
    private const decimal AverageLimit = 100_000_000_000_000m;

    /// <summary>
    /// SAT-D534: gives every waiting shipment of these products whose stock now has all its costs the average of the day of its sale.
    /// Called in the transaction that recorded the cost, after its own pool effects and before the save. A shipment that cannot be
    /// completed stays on the waiting list; it never stops the invoice or the production cost.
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
            orderby movement.OccurredAtUtc, movement.Id
            select new { Basis = basis, Movement = movement, Line = line, Stamp = stamp }).ToListAsync(token);
        var completed = new List<ShipmentCostCompletionRow>();
        foreach (var shipment in waiting)
        {
            var pool = await ReadCostPoolAsync(context, company, shipment.Line.LocationId, shipment.Line.ProductId,
                SettingsCurrencyIdentitiesV1.TurkishLira, token);
            var basis = JsonSerializer.Deserialize<StoredShipmentCostBasis>(shipment.Basis.BasisJson!, CostJson)!;
            if (!pool.IsConsistent || basis.Unpriced.Any(part => pool.UnpricedRoots.Any(root => root.MovementId == part.MovementId)))
            {
                continue;
            }

            var units = new Dictionary<(Guid, int), ExactCostRatio>();
            var recognized = ExactCostRatio.Of(0m);
            foreach (var part in basis.Unpriced)
            {
                if (await ReadLateCostAsync(context, companyId, part, shipment.Movement.Id, token) is { } cost)
                {
                    units.Add((part.MovementId, part.LineNumber), cost.Unit);
                    recognized = recognized.Add(cost.RecognizedShare);
                }
            }

            var poolValueOut = shipment.Stamp.PoolEffectJson is { } effect
                ? JsonSerializer.Deserialize<MovementPoolEffect>(effect, CostJson)!.RecordedValue.Value().Multiply(-1m) : ExactCostRatio.Of(0m);
            var result = ShipmentCostCompletionCalculator.Calculate(basis.ToBasis(), units, shipment.Line.QuantityKg,
                shipment.Basis.WeighingEntryKg, poolValueOut, recognized,
                pool.ExactPosition ?? new ExactAverageCostPool(ExactCostRatio.Of(0m), 0m), shipmentCancelled: false);
            if (result is not { Status: ShipmentCostCompletionStatus.Completed, UnitCost: < AverageLimit and var unit, Applied: { } applied }
                || applied.Position.AverageCostPerKg >= AverageLimit)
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
                    Ratio(applied.RecordedPoolValueEffect), Ratio(result.CostOfSalesAdjustment!), version), CostJson),
                CompletedBy = cause.CompletedBy,
                CorrelationId = cause.CorrelationId,
                CompletedAtUtc = clock.GetUtcNow(),
            };
            context.ShipmentCostCompletions.Add(row);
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
            "Eksik maliyet geldi; sevkin maliyeti satış günü ortalamasıyla tamamlandı.", null, AuditAiInvolvement.None, null, channel, clientIp,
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
                row.MovementId, row.Id), CostJson),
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
                InventoryWeighingDifferenceOutbox.BusinessDate(shipment.OccurredAtUtc), row.Id, shipment.RecordedBy, row.CompletedBy), CostJson),
            cause.OccurredAtUtc, row.CompletedAtUtc,
            new InventoryCommandMetadata(row.CompletedBy, string.Empty, [], cause.CorrelationId, cause.CausationId, string.Empty, string.Empty)));
    }

    /// <param name="Unit">The cost per kg of the entry's part that had none when the shipment left.</param>
    /// <param name="RecognizedShare">What that late cost itself already charged to the cost of sales for this shipment.</param>
    private sealed record LateCost(ExactCostRatio Unit, ExactCostRatio RecognizedShare);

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
            var (value, kilograms, share) = (ExactCostRatio.Of(0m), ExactCostRatio.Of(0m), ExactCostRatio.Of(0m));
            foreach (var effect in effects)
            {
                var receipt = InventoryPurchaseInvoiceCostStoreV1.FirstCostReceipt(effect);
                value = value.Add(receipt.InvoiceTlValue.Value());
                kilograms = kilograms.Add(receipt.InvoicedPhysicalKg.Value());
                share = share.Add(await InvoiceShareAsync(context, companyId, effect, receipt, shipmentMovementId, token));
            }

            return new(value.Divide(kilograms), share);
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
            return new(ExactCostRatio.Of(amount).Divide(output.NetQuantityKg), ShareOf(ExactCostRatio.Of(output.ConsumedTlDifference ?? 0m),
                output.ConsumedCostLineage?.Shipments.SingleOrDefault(row => row.MovementId == shipmentMovementId)?.NetRootQuantityKg,
                output.ConsumedCostLineage?.NetShippedRootQuantityKg));
        }

        return null;
    }

    private static async Task<ExactCostRatio> InvoiceShareAsync(InventoryDbContext context, Guid companyId, PurchaseInvoiceReceiptCostEffectRow effect,
        InventoryPurchaseFirstCostReceiptV1 receipt, Guid shipmentMovementId, CancellationToken token)
    {
        var physical = JsonSerializer.Deserialize<InventoryPurchaseFirstCostPhysicalSourceV1>(receipt.PhysicalSourceJson, CostJson)!;
        if (physical.Shipments.SingleOrDefault(row => row.MovementId == shipmentMovementId) is not { } shipped)
        {
            return ExactCostRatio.Of(0m);
        }

        var application = context.PurchaseInvoiceCostApplications.Local.SingleOrDefault(row => row.CompanyId == companyId
                && row.SourceEventId == effect.SourceEventId)
            ?? await context.PurchaseInvoiceCostApplications.SingleAsync(row => row.SourceEventId == effect.SourceEventId, token);
        var line = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(application.ResultJson, CostJson)!
            .InitialRecognitions!.Single(row => row.InvoiceLineId == effect.InvoiceLineId);
        // The announced amount is rounded once for the whole invoice line; each shipment has its exact part of that amount.
        var exact = line.ConsumedExactTlAmount.Value();
        return exact.Sign == 0 ? ExactCostRatio.Of(0m)
            : ShareOf(receipt.ConsumedExactTlAmount.Value().Multiply(ExactCostRatio.Of(line.ConsumedTlAmount)).Divide(exact),
                shipped.NetRootQuantityKg, physical.NetShippedRootQuantityKg);
    }

    private static ExactCostRatio ShareOf(ExactCostRatio amount, InventoryExactCostRatioV1? part, InventoryExactCostRatioV1? whole) =>
        part is null || whole is null || whole.Value().Sign == 0 ? ExactCostRatio.Of(0m)
            : amount.Multiply(part.Value()).Divide(whole.Value());

    /// <summary>
    /// The completed cost of this shipment movement, or of its weighing-difference entry; goods that come back enter with it.
    /// </summary>
    private async Task<ShipmentCostCompletionRow?> CompletedCostAsync(Guid movementId, Guid currency, CancellationToken token) =>
        currency != SettingsCurrencyIdentitiesV1.TurkishLira ? null
            : await (from completion in dbContext.ShipmentCostCompletions.AsNoTracking()
                join basis in dbContext.ShipmentCostBases.AsNoTracking() on completion.MovementId equals basis.MovementId
                where basis.MovementId == movementId || basis.WeighingEntryMovementId == movementId
                select completion).SingleOrDefaultAsync(token);
}
