using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>KIM-D152: what the product account reader needs of the approved mapping and the active plan.</summary>
public sealed partial class AccountingPostingAccountMappingStoreV1
{
    internal sealed record ProductStockTemplate(long MappingVersion, DateOnly EffectiveFrom, IReadOnlyList<ProductStockTemplateRow> Rows);

    internal sealed record ProductStockTemplateRow(string Role, Guid? ProductFamilyId, Guid AccountId);

    internal Task<AccountPlanMirrorV1?> ReadActivePlanAsync(CancellationToken cancellationToken) => ActivePlanAsync(cancellationToken);

    internal async Task<ProductStockTemplate?> ReadProductStockTemplateAsync(CancellationToken cancellationToken)
    {
        var active = await dbContext.PostingAccountMappingVersions.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Status == Active, cancellationToken);
        return active is null ? null : new ProductStockTemplate(active.MappingVersion, active.EffectiveFrom,
            await dbContext.PostingAccountMappingRows.AsNoTracking()
                .Where(row => row.MappingVersion == active.MappingVersion && row.Purpose == AccountingPostingAccountMappingPurposesV1.ProductStock)
                .Select(row => new ProductStockTemplateRow(row.MappingKey, row.ProductFamilyId, row.AccountId)).ToListAsync(cancellationToken));
    }

    /// <summary>The accounts two people marked closed (KIM-D153): nothing maps or posts to one. An unmarked account is not in it.</summary>
    internal static async Task<IReadOnlySet<Guid>> ClosedAccountsAsync(AccountingDbContext dbContext, IReadOnlyCollection<Guid> accounts,
        CancellationToken cancellationToken) =>
        (await dbContext.AccountPostingMarks.AsNoTracking().Where(mark => mark.Status == (int)AccountingRuleDecisionStatusV1.Approved && mark.IsClosed
            && accounts.Contains(mark.AccountId)).Select(mark => mark.AccountId).ToListAsync(cancellationToken)).ToHashSet();

    private static void RequireUsable(AccountPlanMirrorV1 plan, IReadOnlySet<Guid> closed, string purpose, string role, Guid account, int index)
    {
        var issue = closed.Contains(account) ? AccountingProductAccountCodesV1.AccountClosed
            : purpose == AccountingPostingAccountMappingPurposesV1.ProductStock ? AccountingProductAccountRulesV1.Issue(plan, account, role, out _) : null;
        if (issue is not null) throw new AccountingPostingAccountMappingRefusalException(issue, $"rows[{index}].accountId");
    }
}
