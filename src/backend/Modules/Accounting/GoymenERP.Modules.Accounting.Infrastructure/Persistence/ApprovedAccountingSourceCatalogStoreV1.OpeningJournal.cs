using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// Q-19: the opening rows of the ACTIVE approved package (kind <see cref="AccountingOpeningJournalV1.SourceKind"/>). No active
/// package or no such row answers empty, which closes the opening flow; nothing is seeded or defaulted.
/// </summary>
public sealed partial class ApprovedAccountingSourceCatalogStoreV1 : IAccountingOpeningJournalSourceCatalogV1
{
    public async Task<IReadOnlyList<ApprovedNormalJournalSourceBindingV1>> ListOpeningBindingsAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        if (companyId != companyContext.CompanyId)
        {
            return [];
        }

        var row = await dbContext.ApprovedSourceCatalogs.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Status == Active, cancellationToken);
        return row is null
            ? []
            : [.. Restore(row).Package.Bindings
                .Where(binding => binding.CompanyId == companyId
                    && binding.SourceKind == AccountingOpeningJournalV1.SourceKind
                    && AccountingOpeningJournalV1.IsOpeningPurpose(binding.Rule.PostingPurpose))
                .OrderBy(binding => binding.CurrencyId).ThenBy(binding => binding.SourceId)];
    }
}
