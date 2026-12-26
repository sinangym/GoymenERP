using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// Q-19: the company's posted opening journals (original journals of the <c>accounting.opening-balance</c> purpose) and its
/// opening drafts waiting for approval. Untracked reads of the resolved company (query filter + explicit company); writes
/// nothing.
/// </summary>
public sealed class AccountingOpeningJournalLedgerReaderV1(
    AccountingDbContext dbContext,
    ICompanyContext companyContext) : IAccountingOpeningJournalLedgerReadV1
{
    public async Task<IReadOnlyList<AccountingOpeningJournalPostedRowV1>> ListPostedAsync(
        CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        return await dbContext.Journals.AsNoTracking()
            .Where(row => row.CompanyId == company && row.Kind == (int)JournalKind.Original
                && row.PostingPurpose == AccountingOpeningJournalV1.PostingPurpose)
            .OrderBy(row => row.CurrencyId).ThenBy(row => row.Id)
            .Select(row => new AccountingOpeningJournalPostedRowV1(row.Id, row.SourceId, row.CurrencyId, row.AccountingDate)
            {
                StoredAtUtc = row.StoredAtUtc,
            })
            .ToArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AccountingOpeningJournalPendingRowV1>> ListPendingDraftsAsync(
        CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        return await dbContext.NormalJournalDrafts.AsNoTracking()
            .Where(row => row.CompanyId == company && (row.Status == (int)NormalJournalDraftStatusV1.Draft
                    || row.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager)
                && row.PostingPurpose == AccountingOpeningJournalV1.PostingPurpose)
            .OrderBy(row => row.CurrencyId).ThenBy(row => row.Id)
            .Select(row => new AccountingOpeningJournalPendingRowV1(row.Id, row.SourceId, row.CurrencyId, row.Version,
                row.AccountingDate, row.PreparedByUserId))
            .ToArrayAsync(cancellationToken);
    }

    private Guid RequireCompany() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
            ? companyContext.CompanyId
            : throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "A resolved company is required to read opening journals.");
}
