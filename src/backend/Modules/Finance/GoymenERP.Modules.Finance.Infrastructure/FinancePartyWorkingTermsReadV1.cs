using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Peşin müşteri kuralı, Adım 1 (SENTETIK onay kaydı 22 Aralık 2026; the contract fixed with the proje and the Sales lane,
/// A2): the Finance-owned answer to <see cref="IFinancePartyWorkingTermsReadV1"/>. Untracked; it writes nothing (no attempt,
/// audit or version effect) and carries no authority (the consumer fences around it).
/// <list type="bullet">
/// <item>null: an empty company or account id, a company that is not the server-resolved one, or an account Finance's records
/// in this company do not know. "Known" = the account has a working terms record, a credit limit record, a credit limit
/// opening file line, an open item or a collateral in this company (the company query filter applies).</item>
/// <item>A known account without an approved working terms record: NotSelected, version 0, no decision time (no default).</item>
/// <item>Otherwise the effective record's terms, the account's working terms revision and its approval time.</item>
/// <item>No resolved company, or a row Finance cannot read consistently: an exception (fail-closed).</item>
/// </list>
/// </summary>
internal sealed class FinancePartyWorkingTermsReadV1(FinanceDbContext dbContext, ICompanyContext companyContext)
    : IFinancePartyWorkingTermsReadV1
{
    public async Task<FinancePartyWorkingTermsAnswerV1?> ReadAsync(Guid companyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Çalışma şekli okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        if (companyId == Guid.Empty || companyAccountId == Guid.Empty || companyId != companyContext.CompanyId)
        {
            return null;
        }

        var effective = await FinancePartyWorkingTermsStore.EffectiveAsync(dbContext, companyAccountId, track: false,
            cancellationToken);
        var revision = await FinancePartyWorkingTermsStore.RevisionAsync(dbContext, companyAccountId, cancellationToken);
        if (effective is not null && (effective.CompanyId != companyId || effective.AccountRevision != revision))
        {
            // A torn or foreign read is never answered as a value.
            throw new InvalidOperationException("Çalışma şekli kaydı tutarlı okunamadı.");
        }

        if (effective is null && !await KnownAsync(companyAccountId, cancellationToken))
        {
            return null;
        }

        return new FinancePartyWorkingTermsAnswerV1(companyId, companyAccountId,
            FinancePartyWorkingTermsStore.PortTermsOf(effective?.Terms), revision, effective?.DecidedAtUtc);
    }

    /// <summary>Whether Finance's records in this company name the account (any of its own account-keyed tables).</summary>
    private async Task<bool> KnownAsync(Guid companyAccountId, CancellationToken cancellationToken) =>
        await dbContext.PartyWorkingTerms.AsNoTracking().AnyAsync(row => row.CompanyAccountId == companyAccountId, cancellationToken)
        || await dbContext.PartyCreditLimits.AsNoTracking().AnyAsync(row => row.CompanyAccountId == companyAccountId, cancellationToken)
        || await dbContext.CreditLimitOpeningBatchLines.AsNoTracking()
            .AnyAsync(row => row.CompanyAccountId == companyAccountId, cancellationToken)
        || await dbContext.OpenItems.AsNoTracking().AnyAsync(row => row.CompanyAccountId == companyAccountId, cancellationToken)
        || await dbContext.PartyCollaterals.AsNoTracking().AnyAsync(row => row.CompanyAccountId == companyAccountId, cancellationToken);
}
