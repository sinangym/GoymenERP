using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Q-19 küçük paket (a): the resolved company's approved opening-count batches and their counted-on dates. Untracked,
/// company query filter plus explicit company; writes nothing, no audit.
/// </summary>
internal sealed class InventoryApprovedOpeningCountDatesReadPort(
    InventoryDbContext dbContext,
    ICompanyContext companyContext) : IInventoryApprovedOpeningCountDatesReadPortV1
{
    /// <summary>The stored status of an approved batch (<see cref="InventoryOpeningBatchRow"/>: 2 = approved).</summary>
    private const int ApprovedStatus = 2;

    public async Task<InventoryApprovedOpeningCountDatesAnswerV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            return InventoryApprovedOpeningCountDatesAnswerV1.Denied();
        }

        var company = companyContext.CompanyId;
        var batches = await dbContext.OpeningBatches.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Status == ApprovedStatus)
            .OrderBy(row => row.CountedOn).ThenBy(row => row.Id)
            .Select(row => new InventoryApprovedOpeningCountDateV1(row.Id, row.CountedOn))
            .ToArrayAsync(cancellationToken);
        return new InventoryApprovedOpeningCountDatesAnswerV1(InventoryApprovedOpeningCountDatesOutcomeV1.Found, company, batches);
    }
}
