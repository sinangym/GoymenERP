using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;
public sealed class AccountingFiscalCorrectionPendingSourceReadV1(AccountingDbContext db, ICompanyContext company) : IAccountingFiscalCorrectionPendingSourceReadV1
{
    public async Task<AccountingFiscalCorrectionPendingSourceProofV1?> ReadPendingSourceAsync(Guid companyId, Guid proposalId, CancellationToken token = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId || companyId == Guid.Empty || proposalId == Guid.Empty) return null;
        var row = await db.FiscalCorrections.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == proposalId && x.Status == 1, token);
        if (!company.IsResolved || company.CompanyId != companyId || row is null) return null;
        var view = AccountingFiscalCorrectionStoreV1.Restore(row);
        return new(companyId, proposalId, view.Source.SourceId, view.Source.SourceLineId, view.Source.SourceVersion, view.Source.PreparationVersion);
    }
}
