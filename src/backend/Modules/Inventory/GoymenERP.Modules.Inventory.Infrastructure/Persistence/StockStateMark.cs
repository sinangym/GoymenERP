using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1b (review B P2-2): a cheap mark of everything the company stock value reads, built only from counters
/// Inventory already keeps. Movements are append-only (a balance never changes without one), and the pool, ledger,
/// stamp and transfer rows carry a version that every update increments, so between two equal marks no commit changed
/// what a multi-statement read saw. A changed mark means "read again", never a figure; nothing here is a value formula.
/// </summary>
internal sealed record StockStateMark(
    long Movements,
    long Pools,
    long PoolVersions,
    long LedgerRows,
    long LedgerVersions,
    long Stamps,
    long StampVersions,
    long Transfers,
    long TransferVersions)
{
    public static async Task<StockStateMark> ReadAsync(InventoryDbContext dbContext, Guid company,
        CancellationToken cancellationToken)
    {
        var movements = await dbContext.Movements.AsNoTracking().LongCountAsync(row => row.CompanyId == company,
            cancellationToken);
        var pools = await dbContext.ExactCostPools.AsNoTracking().Where(row => row.CompanyId == company)
            .GroupBy(row => 1).Select(group => new { Count = group.LongCount(), Versions = group.Sum(row => row.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        var ledger = await dbContext.AverageCostLedger.AsNoTracking().Where(row => row.CompanyId == company)
            .GroupBy(row => 1).Select(group => new { Count = group.LongCount(), Versions = group.Sum(row => row.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        var stamps = await dbContext.MovementCostStamps.AsNoTracking().Where(row => row.CompanyId == company)
            .GroupBy(row => 1).Select(group => new { Count = group.LongCount(), Versions = group.Sum(row => row.StampVersion) })
            .SingleOrDefaultAsync(cancellationToken);
        var transfers = await dbContext.Transfers.AsNoTracking().Where(row => row.CompanyId == company)
            .GroupBy(row => 1).Select(group => new { Count = group.LongCount(), Versions = group.Sum(row => row.Version) })
            .SingleOrDefaultAsync(cancellationToken);
        return new StockStateMark(movements, pools?.Count ?? 0, pools?.Versions ?? 0, ledger?.Count ?? 0, ledger?.Versions ?? 0,
            stamps?.Count ?? 0, stamps?.Versions ?? 0, transfers?.Count ?? 0, transfers?.Versions ?? 0);
    }
}
