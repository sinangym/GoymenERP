using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// Q-19: counts the resolved company's movements whose source kind is not the opening count. Untracked, company query
/// filter plus explicit company; writes nothing, no audit.
/// </summary>
internal sealed class InventoryNonOpeningMovementReadPort(
    InventoryDbContext dbContext,
    ICompanyContext companyContext) : IInventoryNonOpeningMovementReadPortV1
{
    public async Task<InventoryNonOpeningMovementAnswerV1> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            return InventoryNonOpeningMovementAnswerV1.Denied();
        }

        var company = companyContext.CompanyId;
        var others = dbContext.Movements.AsNoTracking()
            .Where(row => row.CompanyId == company && row.SourceKind != InventoryNonOpeningMovementReadContractV1.OpeningSourceKind);
        var count = await others.CountAsync(cancellationToken);
        var first = count == 0
            ? null
            : await others.OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.Id)
                .Select(row => new { row.OccurredAtUtc, row.SourceKind }).FirstOrDefaultAsync(cancellationToken);
        return new InventoryNonOpeningMovementAnswerV1(InventoryNonOpeningMovementOutcomeV1.Found, company, count,
            first?.OccurredAtUtc, first?.SourceKind);
    }
}
