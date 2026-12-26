using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// SAT-D262: the Inventory-owned answer to the average-cost read (contract V1). It reads Inventory's own company-filtered
/// ledger only (another company's rows are invisible), untracked, and creates nothing. No row is NoSource; an unreadable
/// row is Unreadable with its code; a known row is the stored 4-decimal average, returned as stored (no recalculation, no
/// rounding here). The port carries no authority: the Sales caller fences around the call.
/// </summary>
internal sealed class InventoryAverageCostReadPort(InventoryDbContext dbContext, ICompanyContext companyContext)
    : IInventoryAverageCostReadPortV1
{
    public async Task<InventoryAverageCostReadAnswerV1> ReadAsync(
        Guid locationId, Guid productId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Maliyet okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        var companyId = companyContext.CompanyId;
        if (locationId == Guid.Empty)
        {
            throw new ArgumentException("The location is named.", nameof(locationId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("The product is named.", nameof(productId));
        }

        var rows = await dbContext.AverageCostLedger.AsNoTracking()
            .Where(candidate => candidate.CompanyId == companyId
                && candidate.LocationId == locationId && candidate.ProductId == productId)
            .ToListAsync(cancellationToken);
        var stock = (await InventoryAverageCostLedgerRows.CostedStockByClassAsync(dbContext, companyId, productId, cancellationToken))
            .Where(item => item.LocationId == locationId).ToArray();
        // URT-D128: a class without stock left does not count; the goods that are there decide.
        if (rows.Count > 0 && (stock.Length > 1 || stock.Length == 0 && rows.Count > 1))
            return InventoryAverageCostReadAnswerV1.ForUnreadable(companyId, locationId, productId,
                InventoryAverageCostUnreadableCodesV1.CostClassUndecided, rows.Max(candidate => candidate.Version));
        var costClass = stock.Length == 1 ? stock[0].CostClass : rows.Count == 1 ? rows[0].CostClass : InventoryCostClasses.NotChosen;
        var row = rows.SingleOrDefault(candidate => candidate.CostClass == costClass);
        if (row is null)
        {
            return InventoryAverageCostReadAnswerV1.ForNoSource(companyId, locationId, productId);
        }

        if (costClass == InventoryCostClasses.NotChosen && stock.Length == 1)
            return InventoryAverageCostReadAnswerV1.ForUnreadable(companyId, locationId, productId,
                InventoryAverageCostUnreadableCodesV1.CostClassNotChosen, row.Version);

        // A pending production/entry valuation may leave a private priced sub-pool. It is never the cost of the whole
        // physical position. The same physical/ledger equality is required by the company-wide owner reader.
        var physicalKg = stock.Sum(item => item.OnHandKg);
        if (row.Status == (int)AverageCostStatus.Known && row.QuantityKg != physicalKg)
            return InventoryAverageCostReadAnswerV1.ForUnreadable(companyId, locationId, productId,
                InventoryAverageCostUnreadableCodesV1.LedgerStockMismatch, row.Version);
        var exact = await dbContext.ExactCostPools.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.CompanyId == companyId
            && candidate.LocationId == locationId && candidate.ProductId == productId && candidate.CostClass == costClass
            && candidate.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira,
            cancellationToken);
        if (row.Status == (int)AverageCostStatus.Known && exact is not null && !ExactMatches(exact, row, physicalKg))
            return InventoryAverageCostReadAnswerV1.ForUnreadable(companyId, locationId, productId,
                InventoryAverageCostUnreadableCodesV1.LedgerStockMismatch, row.Version);

        return (AverageCostStatus)row.Status switch
        {
            AverageCostStatus.Known when row.AverageCostPerKg is { } average =>
                InventoryAverageCostReadAnswerV1.ForValue(companyId, locationId, productId, average, row.Version),
            AverageCostStatus.Unreadable when row.UnreadableReason is { } reason =>
                InventoryAverageCostReadAnswerV1.ForUnreadable(companyId, locationId, productId, CodeOf(reason), row.Version),
            // A row the schema checks forbid: fail closed, never a figure.
            _ => throw new InvalidOperationException("Maliyet defteri satırı tanınmayan durumda."),
        };
    }

    internal static bool ExactMatches(ExactCostPoolRow exact, AverageCostLedgerRow legacy, decimal physicalKg)
    {
        try
        {
            var quantity = System.Text.Json.JsonSerializer.Deserialize<InventoryExactCostRatioV1>(exact.QuantityRatioJson ?? "null",
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))?.Value();
            return exact.Status == (int)AverageCostStatus.Known && quantity is not null && quantity.Sign >= 0
                && quantity.CompareTo(ExactCostRatio.Of(physicalKg)) == 0 && exact.AverageCostPerKg == legacy.AverageCostPerKg
                && exact.Version == legacy.Version;
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
        { return false; }
    }

    internal static string CodeOf(int reason) => (AverageCostUnreadableReason)reason switch
    {
        AverageCostUnreadableReason.NegativeStock => InventoryAverageCostUnreadableCodesV1.NegativeStock,
        AverageCostUnreadableReason.UnitConversion => InventoryAverageCostUnreadableCodesV1.UnitConversion,
        AverageCostUnreadableReason.ForeignCurrency => InventoryAverageCostUnreadableCodesV1.ForeignCurrency,
        AverageCostUnreadableReason.LandedOrAdditionalCost => InventoryAverageCostUnreadableCodesV1.LandedOrAdditionalCost,
        AverageCostUnreadableReason.Return => InventoryAverageCostUnreadableCodesV1.Return,
        AverageCostUnreadableReason.ProductionSource => InventoryAverageCostUnreadableCodesV1.ProductionSource,
        AverageCostUnreadableReason.TransferSourceUnreadable => InventoryAverageCostUnreadableCodesV1.TransferSourceUnreadable,
        AverageCostUnreadableReason.LedgerStockMismatch => InventoryAverageCostUnreadableCodesV1.LedgerStockMismatch,
        AverageCostUnreadableReason.ZeroCostReceipt => InventoryAverageCostUnreadableCodesV1.ZeroCostReceipt,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
