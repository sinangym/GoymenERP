using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    private readonly Dictionary<(Guid Movement, int Line, Guid Currency), InventoryBaseUnitReceiptCostV1> baseReceiptCosts = [];

    // Native participant only. The public movement payload cannot supply this admitted owner evidence.
    internal void UseBaseUnitReceiptCost(Guid movementId, int lineNumber, InventoryBaseUnitReceiptCostV1 proof)
    {
        ArgumentNullException.ThrowIfNull(proof);
        if (movementId == Guid.Empty || lineNumber < 1 || proof.CurrencyId == Guid.Empty || proof.Amount <= 0m
            || string.IsNullOrWhiteSpace(proof.SourceVersion) || proof.SourceVersion.Length > 160)
            throw new ArgumentException("Complete native receipt cost evidence is required.");
        baseReceiptCosts.Add((movementId, lineNumber, proof.CurrencyId), proof);
    }

    private async Task StageBaseUnitMovementCostsAsync(StockMovement movement, InventoryCommandMetadata metadata, CancellationToken token)
    {
        if (movement.Kind is StockMovementKind.Block or StockMovementKind.Release) return;
        var currencies = new[] { SettingsCurrencyIdentitiesV1.TurkishLira, ExchangeRateCurrencyIdentitiesV1.ForIsoCode("USD") };
        var physical = new Dictionary<(Guid Location, Guid Product), decimal>();
        for (var index = 0; index < movement.Lines.Count; index++)
        {
            var line = movement.Lines[index]; var position = line.Position; var binding = line.PhysicalQuantity.Binding!;
            var key = (position.LocationId, position.ProductId); var quantity = line.PhysicalQuantity.Value;
            var own = position.Owner.Kind == StockPartyKind.Company && position.Owner.Id == movement.CompanyId
                && position.Custodian.Kind == StockPartyKind.Company && position.Custodian.Id == movement.CompanyId;
            if (own && !physical.ContainsKey(key))
                physical[key] = await ReadBasePhysicalForCostAsync(position.LocationId, position.ProductId, binding, token);
            foreach (var currency in currencies)
            {
                var stamp = NewStamp(movement.Id, index + 1, currency,
                    new InventoryIssueCostCurrencyV1(InventoryIssueCostCurrencyStatusV1.Unreadable, null, null, null,
                        "inventory.base-unit-source.v1", "base_unit_currency_source_unavailable"), "{}", metadata);
                stamp.QuantityKind = 2;
                // Legacy cost contracts must explicitly remain unavailable, never publish a neutral price as TL/kg.
                stamp.Reason = "base_unit_typed_cost_projection_required";
                if (!own) { stamp.Reason = "stock_outside_company_cost_pool"; dbContext.MovementCostStamps.Add(stamp); continue; }
                var row = dbContext.ExactCostPools.Local.SingleOrDefault(row => row.CompanyId == movement.CompanyId
                    && row.LocationId == position.LocationId && row.ProductId == position.ProductId && row.CurrencyId == currency && row.CostClass == InventoryCostClasses.NotChosen)
                    ?? await dbContext.ExactCostPools.SingleOrDefaultAsync(row => row.LocationId == position.LocationId
                        && row.ProductId == position.ProductId && row.CurrencyId == currency && row.CostClass == InventoryCostClasses.NotChosen, token);
                var costBinding = new AverageCostBaseUnitBindingV1(binding.CompanyId, binding.UnitId, binding.ProfileId,
                    binding.ProfileVersion, binding.Scale, currency);
                var pool = ReadBaseCostPool(row, costBinding);
                var complete = row is null ? physical[key] == 0m : pool is not null
                    && pool.QuantityInBaseUnit.CompareTo(ExactCostRatio.Of(physical[key])) == 0;
                ExactAverageCostPool? after = null; decimal? admittedUnit = null;
                var proof = baseReceiptCosts.GetValueOrDefault((movement.Id, index + 1, currency));
                if (proof is not null && !MatchesBaseReceiptProof(proof, movement, line, currency))
                    throw Refused(InventoryStoreCodes.ValueDoesNotFit, "Receipt cost evidence does not match the native physical source.");
                if (complete && movement.Kind == StockMovementKind.Receipt && line.Direction == StockDirection.In && proof is not null)
                {
                    pool ??= ExactAverageCostPool.InBaseUnit(costBinding, ExactCostRatio.Of(0m), 0m);
                    after = pool.AddInBaseUnit(costBinding, ExactCostRatio.Of(quantity), ExactCostRatio.Of(proof.Amount));
                    admittedUnit = ExactCostRatio.Of(proof.Amount).Divide(quantity).Round(AverageCostPrecision.InternalScale);
                    stamp.EvidenceJson = JsonSerializer.Serialize(proof, CostJson);
                }
                else if (complete && pool is not null && line.Direction == StockDirection.Out
                    && movement.Kind is StockMovementKind.Issue or StockMovementKind.Scrap or StockMovementKind.TransferDispatch)
                {
                    admittedUnit = pool.AverageCostPerBaseUnit;
                    after = pool.RemoveInBaseUnit(costBinding, ExactCostRatio.Of(quantity));
                }
                else if (complete && line.Direction == StockDirection.In
                    && movement.Kind is StockMovementKind.TransferAccept or StockMovementKind.TransferDispatchCancellation)
                {
                    var original = await BaseTransferDispatchCostAsync(movement.Source.Id, line, currency, token);
                    if (original is not null)
                    {
                        pool ??= ExactAverageCostPool.InBaseUnit(costBinding, ExactCostRatio.Of(0m), 0m);
                        admittedUnit = original.BaseUnitCost!.Value;
                        after = pool.AddInBaseUnit(costBinding, ExactCostRatio.Of(quantity), ExactCostRatio.Of(admittedUnit.Value).Multiply(quantity));
                        stamp.EvidenceJson = JsonSerializer.Serialize(new
                        {
                            transferDispatchMovementId = original.MovementId,
                            transferDispatchLineNumber = original.LineNumber,
                            transferDispatchLedgerVersion = original.BaseLedgerVersion,
                        }, CostJson);
                    }
                }
                var isNew = row is null;
                row ??= new ExactCostPoolRow { CompanyId = movement.CompanyId, LocationId = position.LocationId,
                    ProductId = position.ProductId, CurrencyId = currency, QuantityKind = 2, UnitId = binding.UnitId,
                    UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale };
                row.Status = after is null ? (int)AverageCostStatus.Unreadable : (int)AverageCostStatus.Known;
                row.UnreadableReason = after is null ? (int)AverageCostUnreadableReason.LedgerStockMismatch : null;
                row.QuantityRatioJson = after is null ? null : JsonSerializer.Serialize(InventoryExactCostRatioV1.From(after.QuantityInBaseUnit), CostJson);
                if (after?.AverageCostPerBaseUnit >= 100000000000000m || admittedUnit >= 100000000000000m)
                    throw Refused(InventoryStoreCodes.ValueDoesNotFit, "Base-unit cost cannot be stored exactly in the existing cost precision.");
                row.AverageCostPerBaseUnit = after?.AverageCostPerBaseUnit;
                row.Version = checked(row.Version + 1); row.UpdatedAtUtc = timeProvider.GetUtcNow();
                if (isNew) dbContext.ExactCostPools.Add(row);
                if (after is not null && admittedUnit is { } unit)
                {
                    var amount = proof is not null && movement.Kind == StockMovementKind.Receipt
                        ? ExactCostRatio.Of(proof.Amount) : ExactCostRatio.Of(unit).Multiply(quantity);
                    if (amount.TryToDecimal(out var scalar) && scalar < 100000000000000000000m && decimal.Round(scalar, 18) == scalar)
                    { stamp.BaseUnitCost = unit; stamp.BaseAmount = scalar; stamp.BaseLedgerVersion = row.Version; }
                }
                dbContext.MovementCostStamps.Add(stamp);
            }
            if (own) physical[key] += line.Direction == StockDirection.In ? quantity : -quantity;
        }
    }

    // Incoming transfer cost is the immutable outgoing cost, never the destination's current
    // average or a caller-provided price. Ambiguous/unpriced/mismatched source remains unavailable.
    private async Task<MovementCostStampRow?> BaseTransferDispatchCostAsync(Guid transferId, StockMovementLine incoming,
        Guid currency, CancellationToken token)
    {
        var position = incoming.Position; var binding = incoming.PhysicalQuantity.Binding!;
        var sources = await (from movement in dbContext.Movements.AsNoTracking()
            join line in dbContext.PhysicalMovementLines.OfType<BaseUnitMovementLineRow>().AsNoTracking() on movement.Id equals line.MovementId
            join stamp in dbContext.MovementCostStamps.AsNoTracking()
                on new { line.CompanyId, line.MovementId, line.LineNumber } equals new { stamp.CompanyId, stamp.MovementId, stamp.LineNumber }
            where movement.Kind == (int)StockMovementKind.TransferDispatch && movement.SourceId == transferId
                && movement.SourceKind == Domain.Transfers.InventoryTransfer.SourceKind && line.LabelId == position.LabelId
                && line.Direction == (int)StockDirection.Out && line.ProductId == position.ProductId && line.Block == (int)position.Block
                && line.OwnerKind == (int)position.Owner.Kind && line.OwnerId == position.Owner.Id
                && line.CustodianKind == (int)StockPartyKind.Company && line.CustodianId == movement.CompanyId
                && line.UnitId == binding.UnitId && line.UnitProfileId == binding.ProfileId
                && line.UnitProfileVersion == binding.ProfileVersion && line.QuantityScale == binding.Scale && stamp.CurrencyId == currency
            select new { Stamp = stamp, Quantity = line.BaseQuantity }).Take(2).ToArrayAsync(token);
        if (sources.Length != 1) return null;
        var source = sources[0]; var proof = source.Stamp;
        if (proof.QuantityKind != 2 || proof.BaseUnitCost is not >= 0m || proof.BaseAmount is not >= 0m
            || proof.BaseLedgerVersion is not >= 1 || source.Quantity <= 0m || incoming.PhysicalQuantity.Value > source.Quantity
            || proof.UnitCostPerKg is not null || proof.Amount is not null || proof.UnitCostRatioJson is not null) return null;
        var amount = ExactCostRatio.Of(proof.BaseUnitCost.Value).Multiply(source.Quantity);
        return amount.TryToDecimal(out var scalar) && scalar == proof.BaseAmount.Value ? proof : null;
    }

    internal static bool MatchesBaseReceiptProof(InventoryBaseUnitReceiptCostV1 proof, StockMovement movement,
        StockMovementLine line, Guid currency) => proof.CompanyId == movement.CompanyId && proof.UnitBinding == line.PhysicalQuantity.Binding
        && proof.SourceKind == movement.Source.Kind && proof.SourceId == movement.Source.Id && proof.SourceLineId == movement.Source.LineId
        && proof.CurrencyId == currency && proof.AcceptedQuantity == line.PhysicalQuantity.Value && proof.Amount > 0m
        && !string.IsNullOrWhiteSpace(proof.SourceVersion) && proof.SourceVersion.Length <= 160;

    internal static ExactAverageCostPool? ReadBaseCostPool(ExactCostPoolRow? row, AverageCostBaseUnitBindingV1 binding)
    {
        if (row is null) return null;
        if (row.QuantityKind != 2 || row.CompanyId != binding.CompanyId || row.CurrencyId != binding.BaseCurrencyId
            || row.UnitId != binding.UnitId || row.UnitProfileId != binding.UnitProfileId || row.UnitProfileVersion != binding.UnitProfileVersion
            || row.QuantityScale != binding.QuantityScale || row.AverageCostPerKg is not null)
            throw new InvalidOperationException("An existing cost pool cannot change its historical unit/profile/currency binding.");
        if (row.Status != (int)AverageCostStatus.Known) return null;
        if (row.QuantityRatioJson is null || row.AverageCostPerBaseUnit is null || row.UnreadableReason is not null)
            throw new InvalidOperationException("The stored base-unit pool is invalid.");
        var quantity = (JsonSerializer.Deserialize<InventoryExactCostRatioV1>(row.QuantityRatioJson, CostJson)
            ?? throw new InvalidOperationException("The stored priced quantity is missing.")).Value();
        return ExactAverageCostPool.InBaseUnit(binding, quantity, row.AverageCostPerBaseUnit.Value);
    }

    private async Task<decimal> ReadBasePhysicalForCostAsync(Guid location, Guid product, StockBaseUnitBindingV1 binding, CancellationToken token)
    {
        var rows = await dbContext.PhysicalBalances.Where(row => row.LocationId == location && row.ProductId == product
            && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == companyContext.CompanyId
            && row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == companyContext.CompanyId).ToListAsync(token);
        rows.AddRange(dbContext.PhysicalBalances.Local.Where(row => row.CompanyId == companyContext.CompanyId && row.LocationId == location
            && row.ProductId == product && row.OwnerKind == (int)StockPartyKind.Company && row.OwnerId == companyContext.CompanyId
            && row.CustodianKind == (int)StockPartyKind.Company && row.CustodianId == companyContext.CompanyId && !rows.Contains(row)));
        if (rows.Any(row => row is not BaseUnitBalanceRow neutral || neutral.UnitId != binding.UnitId
            || neutral.UnitProfileId != binding.ProfileId || neutral.UnitProfileVersion != binding.ProfileVersion || neutral.QuantityScale != binding.Scale))
            throw Refused(InventoryStoreCodes.ValueDoesNotFit, "Stock pools cannot combine different physical unit histories.");
        return rows.Cast<BaseUnitBalanceRow>().Sum(row => row.BaseQuantity);
    }
}
