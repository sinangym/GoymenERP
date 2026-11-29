using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class InventoryAllocationSuggestionReader
{
    public async Task<InventoryBaseAllocationSuggestionsV2> ReadBaseAsync(InventoryBaseAllocationSuggestionQueryV2 query, CancellationToken cancellationToken = default)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty) throw new InventoryAllocationException(503, InventoryAllocationCodesV1.InvalidReference);
        if (query is null || query.SalesOrderId == Guid.Empty || query.SalesOrderLineId == Guid.Empty || query.ProductId == Guid.Empty
            || string.IsNullOrWhiteSpace(query.ProductVersion) || query.OrderUnitId == Guid.Empty)
            throw new InventoryAllocationException(400, InventoryAllocationCodesV1.ValidationFailed);
        var company = companyContext.CompanyId;
        var labels = await dbContext.Labels.AsNoTracking().Where(row => row.ProductId == query.ProductId && row.StockQuantityKind == 2)
            .OrderBy(row => row.Code).ThenBy(row => row.Id).Take(InventoryAllocationSuggestionLimitsV1.MaximumScannedPositions + 1).ToArrayAsync(cancellationToken);
        var captured = labels.Take(InventoryAllocationSuggestionLimitsV1.MaximumScannedPositions).ToArray();
        var ids = captured.Select(row => row.Id).ToArray();
        var balances = await dbContext.PhysicalBalances.AsNoTracking().Where(row => ids.Contains(row.LabelId)).ToArrayAsync(cancellationToken);
        var allocations = await dbContext.PhysicalAllocations.AsNoTracking().Where(row => ids.Contains(row.LabelId) && row.Status == (int)StockAllocationStatus.Active).ToArrayAsync(cancellationToken);
        var result = new List<InventoryBaseAllocationSuggestionV2>();
        foreach (var label in captured)
        {
            var identity = InventoryStore.IdentityOnly(label); var binding = identity.BaseUnitBinding;
            if (binding is null) throw new InventoryAllocationException(503, InventoryAllocationCodesV1.InvalidReference);
            if (binding.UnitId != query.OrderUnitId) continue; // No conversion or replacement unit is inferred.
            // Match the allocation writer: completed transfers retain empty source rows.
            // Exclude only known base-unit zero positions; malformed/multiple live rows still refuse.
            var positions = balances.Where(row => row.LabelId == label.Id)
                .Where(row => row is not BaseUnitBalanceRow { BaseQuantity: 0m }).ToArray();
            if (positions.Length != 1 || positions[0] is not BaseUnitBalanceRow balance || balance.Block != (int)BlockState.Free
                || !InventorySalesOwnershipGuardV1.IsCompanyOwnedAndHeld((StockPartyKind)balance.OwnerKind, balance.OwnerId,
                    (StockPartyKind)balance.CustodianKind, balance.CustodianId, company)) continue;
            var physical = InventoryStore.StoredBalance(balance, identity).PhysicalQuantity.Value;
            decimal reserved = 0m;
            foreach (var allocation in allocations.Where(row => row.LabelId == label.Id))
            {
                if (allocation is not BaseUnitAllocationRow held || held.UnitId != binding.UnitId || held.UnitProfileId != binding.ProfileId
                    || held.UnitProfileVersion != binding.ProfileVersion || held.QuantityScale != binding.Scale
                    || held.OwnerKind != balance.OwnerKind || held.OwnerId != balance.OwnerId || held.CustodianKind != balance.CustodianKind
                    || held.CustodianId != balance.CustodianId || held.LocationId != balance.LocationId || held.Block != balance.Block)
                    throw new InventoryAllocationException(503, InventoryAllocationCodesV1.InvalidReference);
                _ = StockPhysicalQuantityV1.InBaseUnit(binding, held.RemainingBaseQuantity);
                reserved = checked(reserved + held.RemainingBaseQuantity);
            }
            if (reserved > physical) throw new InventoryAllocationException(503, InventoryAllocationCodesV1.InvalidReference);
            var free = physical - reserved;
            if (free <= 0m) continue;
            result.Add(new(label.Id, label.Version.ToString(CultureInfo.InvariantCulture), label.Code, binding.UnitId, binding.ProfileId,
                binding.ProfileVersion.ToString(CultureInfo.InvariantCulture), binding.Scale, free.ToString("0.############################", CultureInfo.InvariantCulture)));
        }
        var verification = await dbContext.Labels.AsNoTracking().Where(row => row.ProductId == query.ProductId && row.StockQuantityKind == 2)
            .OrderBy(row => row.Code).ThenBy(row => row.Id).Take(InventoryAllocationSuggestionLimitsV1.MaximumScannedPositions + 1)
            .Select(row => new { row.Id, row.Version }).ToArrayAsync(cancellationToken);
        if (!companyContext.IsResolved || companyContext.CompanyId != company || !labels.Select(row => (row.Id, row.Version)).SequenceEqual(verification.Select(row => (row.Id, row.Version))))
            throw new InventoryAllocationException(409, InventoryAllocationCodesV1.ConcurrentChange);
        return new(company, query.SalesOrderId, query.SalesOrderLineId, query.ProductId, query.ProductVersion, query.OrderUnitId,
            result.Take(InventoryAllocationSuggestionLimitsV1.MaximumSuggestions).ToArray(), labels.Length > captured.Length || result.Count > InventoryAllocationSuggestionLimitsV1.MaximumSuggestions);
    }
}
