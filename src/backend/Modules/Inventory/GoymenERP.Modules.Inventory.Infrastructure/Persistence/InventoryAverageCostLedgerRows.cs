using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// The one place that says which stock the moving-average ledger costs and how a ledger row reads as a position, so the
/// ledger writer and the company-wide read cannot drift apart.
/// </summary>
internal static class InventoryAverageCostLedgerRows
{
    /// <summary>
    /// The physical stock the purchase average is weighted by (SAT-D347 "depodaki eldeki kg", KLN-D84 "yalnız şirketin
    /// kendi malı olan stok, eldeki kg ile; emanet ve fason stok ağırlığa girmez"): the company's own goods (owner = the
    /// resolved company) that the company itself holds (custodian = the resolved company), free and blocked alike (a block
    /// does not move goods). Goods a counterparty owns (consignment held for others) never had a purchase cost of this
    /// company, and the company's goods a counterparty holds (at a subcontractor or in consignment elsewhere) are not on
    /// hand, so neither weighs (KLN-D84). Goods of another accounting class have their own average (URT-D128).
    /// </summary>
    public static IQueryable<BalanceRow> CostedStock(InventoryDbContext dbContext, Guid companyId, Guid productId, int costClass) =>
        Own(dbContext, companyId, productId).Where(balance => dbContext.Labels.Any(label => label.Id == balance.LabelId && label.CostClass == costClass));

    private static IQueryable<BalanceRow> Own(InventoryDbContext dbContext, Guid companyId, Guid productId) =>
        dbContext.Balances.AsNoTracking()
            .Where(balance => balance.CompanyId == companyId && balance.ProductId == productId
                && balance.OwnerKind == (int)StockPartyKind.Company && balance.OwnerId == companyId
                && balance.CustodianKind == (int)StockPartyKind.Company && balance.CustodianId == companyId
                && balance.QuantityKg > 0m);

    internal sealed record ClassStock(Guid LocationId, int CostClass, decimal OnHandKg);

    /// <summary>The same stock per location and class, ordered; only what is there.</summary>
    internal static async Task<IReadOnlyList<ClassStock>> CostedStockByClassAsync(InventoryDbContext dbContext, Guid companyId, Guid productId,
        CancellationToken cancellationToken) =>
        [.. (await (from balance in Own(dbContext, companyId, productId)
            join label in dbContext.Labels.AsNoTracking() on balance.LabelId equals label.Id
            group balance.QuantityKg by new { balance.LocationId, label.CostClass } into goods
            select new { goods.Key.LocationId, goods.Key.CostClass, OnHandKg = goods.Sum() }).ToListAsync(cancellationToken))
            .Select(goods => new ClassStock(goods.LocationId, goods.CostClass, goods.OnHandKg))
            .OrderBy(goods => goods.LocationId).ThenBy(goods => goods.CostClass)];

    /// <summary>A stored row as the cost core's position. A row the schema checks forbid fails closed, never a figure.</summary>
    public static AverageCostPosition PositionOf(AverageCostLedgerRow row) => (AverageCostStatus)row.Status switch
    {
        AverageCostStatus.Known when row.QuantityKg is { } quantityKg && row.AverageCostPerKg is { } average
            && row.UnreadableReason is null => AverageCostPosition.Known(quantityKg, average),
        AverageCostStatus.Unreadable when row.UnreadableReason is { } reason
            && Enum.IsDefined((AverageCostUnreadableReason)reason)
            && row.QuantityKg is null && row.AverageCostPerKg is null =>
            AverageCostPosition.Unreadable((AverageCostUnreadableReason)reason),
        _ => throw new InvalidOperationException("Maliyet defteri satırı tanınmayan durumda."),
    };

    /// <summary>Writes a position onto a row (status, reason and figures only; key, version and time are the writer's).</summary>
    public static void Write(AverageCostLedgerRow row, AverageCostPosition position)
    {
        row.Status = (int)position.Status;
        row.UnreadableReason = position.UnreadableReason is { } reason ? (int)reason : null;
        row.QuantityKg = position.QuantityKg;
        row.AverageCostPerKg = position.AverageCostPerKg;
    }
}
