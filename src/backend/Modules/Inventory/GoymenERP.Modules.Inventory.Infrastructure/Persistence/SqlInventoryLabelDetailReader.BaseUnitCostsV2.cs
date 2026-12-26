using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

internal sealed partial class SqlInventoryLabelDetailReader
{
    public async Task<IReadOnlyList<InventoryLabelBaseUnitCostV2>?> ReadBaseUnitCostsAsync(InventoryLabelPhysicalRecordV2 record,
        CancellationToken cancellationToken)
    {
        var label = record.Label; var binding = label.BaseUnitBinding;
        if (binding is null || record.Version <= 0 || label.CompanyId == Guid.Empty) return null;
        var locations = record.Balances.Where(x => x.Position.Owner.Kind == StockPartyKind.Company && x.Position.Owner.Id == label.CompanyId
            && x.Position.Custodian.Kind == StockPartyKind.Company && x.Position.Custodian.Id == label.CompanyId)
            .Select(x => x.Position.LocationId).Distinct().Order().ToArray();
        if (locations.Length == 0) return null;
        var costs = new List<InventoryLabelBaseUnitCostV2>();
        foreach (var location in locations)
        {
            var rows = await db.PhysicalBalances.AsNoTracking().Where(x => x.CompanyId == label.CompanyId && x.LocationId == location
                && x.ProductId == label.ProductId && x.OwnerKind == (int)StockPartyKind.Company && x.OwnerId == label.CompanyId
                && x.CustodianKind == (int)StockPartyKind.Company && x.CustodianId == label.CompanyId).ToArrayAsync(cancellationToken);
            var pool = await db.ExactCostPools.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == label.CompanyId && x.LocationId == location
                && x.ProductId == label.ProductId && x.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira
                && x.CostClass == InventoryCostClasses.NotChosen, cancellationToken);
            var cost = BaseUnitCost(pool, rows, binding, location, label.ProductId);
            if (cost is null) return null; // No partially priced/unknown pool is disclosed as the whole physical position.
            costs.Add(cost);
        }
        return costs.AsReadOnly();
    }
    internal static InventoryLabelBaseUnitCostV2? BaseUnitCost(ExactCostPoolRow? row, IReadOnlyList<BalanceStorageRow> physical,
        StockBaseUnitBindingV1 binding, Guid location, Guid product)
    {
        try
        {
            if (row is null || row.Version <= 0 || row.LocationId != location || row.ProductId != product || physical.Count == 0
                || physical.Any(x => x is not BaseUnitBalanceRow b || x.CompanyId != binding.CompanyId || x.LocationId != location || x.ProductId != product
                    || x.OwnerKind != (int)StockPartyKind.Company || x.OwnerId != binding.CompanyId
                    || x.CustodianKind != (int)StockPartyKind.Company || x.CustodianId != binding.CompanyId
                    // Native movements retain zero balance rows. They still need valid provenance,
                    // but add no quantity and must not hide another label's known positive pool.
                    || b.BaseQuantity < 0m || decimal.Round(b.BaseQuantity, binding.Scale) != b.BaseQuantity
                    || b.UnitId != binding.UnitId || b.UnitProfileId != binding.ProfileId || b.UnitProfileVersion != binding.ProfileVersion || b.QuantityScale != binding.Scale)) return null;
            var costBinding = new AverageCostBaseUnitBindingV1(binding.CompanyId, binding.UnitId, binding.ProfileId, binding.ProfileVersion,
                binding.Scale, SettingsCurrencyIdentitiesV1.TurkishLira);
            var pool = InventoryStore.ReadBaseCostPool(row, costBinding);
            var quantity = physical.Cast<BaseUnitBalanceRow>().Sum(x => x.BaseQuantity);
            if (pool is null || quantity <= 0 || pool.QuantityInBaseUnit.CompareTo(ExactCostRatio.Of(quantity)) != 0 || pool.AverageCostPerBaseUnit <= 0) return null;
            return new(location, costBinding.BaseCurrencyId, row.Version.ToString(CultureInfo.InvariantCulture), binding.UnitId,
                binding.ProfileId, binding.ProfileVersion.ToString(CultureInfo.InvariantCulture), binding.Scale,
                quantity.ToString("0.############################", CultureInfo.InvariantCulture),
                pool.AverageCostPerBaseUnit.ToString("0.############################", CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException or ArgumentException or OverflowException)
        { return null; }
    }
}
