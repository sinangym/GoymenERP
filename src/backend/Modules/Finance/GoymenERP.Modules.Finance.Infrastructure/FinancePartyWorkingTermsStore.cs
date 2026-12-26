using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Peşin müşteri kuralı: the
/// shared reads and the limit-write fence of the working terms history, used by the working terms master, the credit limit
/// master, the credit limit opening file, the credit panel and the Sales read port. Every query runs under the company
/// query filter (the server-resolved company only).
/// </summary>
internal static class FinancePartyWorkingTermsStore
{
    internal const int Credit = 1;
    internal const int Cash = 2;
    internal const int Proposed = 1;
    internal const int Approved = 2;
    internal const int Rejected = 3;
    internal const int Superseded = 4;
    internal const int SourceDirect = 1;
    internal const int SourceProposal = 2;
    internal const int SourceOpeningBatch = 3;

    /// <summary>The account's effective (approved) record, or null when nothing was approved (NotSelected).</summary>
    internal static Task<PartyWorkingTermsRow?> EffectiveAsync(FinanceDbContext dbContext, Guid companyAccountId, bool track,
        CancellationToken cancellationToken)
    {
        var query = track ? dbContext.PartyWorkingTerms : dbContext.PartyWorkingTerms.AsNoTracking();
        return query.SingleOrDefaultAsync(row => row.CompanyAccountId == companyAccountId && row.Status == Approved,
            cancellationToken);
    }

    /// <summary>The account's working terms revision ("0" before the first approved record).</summary>
    internal static async Task<long> RevisionAsync(FinanceDbContext dbContext, Guid companyAccountId,
        CancellationToken cancellationToken) =>
        await dbContext.PartyWorkingTerms.AsNoTracking()
            .Where(row => row.CompanyAccountId == companyAccountId && row.AccountRevision != null)
            .MaxAsync(row => row.AccountRevision, cancellationToken) ?? 0;

    /// <summary>Each account's effective terms (null = NotSelected) and revision, for the opening file.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, (int? Terms, long Revision)>> StatesAsync(FinanceDbContext dbContext,
        IReadOnlyCollection<Guid> accounts, CancellationToken cancellationToken)
    {
        var effective = new Dictionary<Guid, int>();
        var revisions = new Dictionary<Guid, long>();
        foreach (var chunk in accounts.Chunk(1000))
        {
            foreach (var row in await dbContext.PartyWorkingTerms.AsNoTracking()
                         .Where(row => chunk.Contains(row.CompanyAccountId) && row.Status == Approved)
                         .Select(row => new { row.CompanyAccountId, row.Terms }).ToListAsync(cancellationToken))
                effective[row.CompanyAccountId] = row.Terms;
            foreach (var row in await dbContext.PartyWorkingTerms.AsNoTracking()
                         .Where(row => chunk.Contains(row.CompanyAccountId) && row.AccountRevision != null)
                         .GroupBy(row => row.CompanyAccountId)
                         .Select(group => new { group.Key, Revision = group.Max(row => row.AccountRevision) })
                         .ToListAsync(cancellationToken))
                revisions[row.Key] = row.Revision ?? 0;
        }

        return accounts.Distinct().ToDictionary(account => account,
            account => (effective.TryGetValue(account, out var terms) ? (int?)terms : null, revisions.GetValueOrDefault(account)));
    }

    /// <summary>Whether the account has a live (approved, set) credit limit and whether a limit proposal waits.</summary>
    internal static async Task<(bool LiveLimit, bool PendingLimitProposal)> LimitStateAsync(FinanceDbContext dbContext,
        Guid companyAccountId, CancellationToken cancellationToken)
    {
        var live = await dbContext.PartyCreditLimits.AsNoTracking()
            .Where(row => row.CompanyAccountId == companyAccountId
                && (row.Status == FinancePartyCreditLimitService.Proposed || row.Status == FinancePartyCreditLimitService.Approved))
            .Select(row => new { row.Status, row.Kind }).ToListAsync(cancellationToken);
        return (live.Any(row => row.Status == FinancePartyCreditLimitService.Approved && row.Kind == FinancePartyCreditLimitService.SetKind),
            live.Any(row => row.Status == FinancePartyCreditLimitService.Proposed));
    }

    /// <summary>
    /// A credit limit write's working terms check (the rule holds at proposal, at approval and when the opening file is
    /// applied): the account must be Credit. Answers the refusal code, or null after bumping the effective record's fence in
    /// the caller's save, so a concurrent change to Cash (which supersedes that record under the same token) and this write
    /// cannot both win. The caller saves at once; nothing may refuse after this call.
    /// </summary>
    internal static async Task<string?> RequireCreditAndFenceAsync(FinanceDbContext dbContext, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        var effective = await EffectiveAsync(dbContext, companyAccountId, track: true, cancellationToken);
        if (effective is null)
        {
            return PartyWorkingTermsCodesV1.LimitWorkingTermsNotSelected;
        }

        if (effective.Terms != Credit)
        {
            return PartyWorkingTermsCodesV1.LimitWorkingTermsCash;
        }

        effective.LimitFence = checked(effective.LimitFence + 1);
        return null;
    }

    internal static PartyWorkingTerms TermsOf(int? terms) => terms switch
    {
        null => PartyWorkingTerms.NotSelected,
        Credit => PartyWorkingTerms.Credit,
        Cash => PartyWorkingTerms.Cash,
        _ => throw new InvalidOperationException("Çalışma şekli kaydı tanınmıyor."),
    };

    internal static FinancePartyWorkingTermsV1 PortTermsOf(int? terms) => terms switch
    {
        null => FinancePartyWorkingTermsV1.NotSelected,
        Credit => FinancePartyWorkingTermsV1.Credit,
        Cash => FinancePartyWorkingTermsV1.Cash,
        _ => throw new InvalidOperationException("Çalışma şekli kaydı tanınmıyor."),
    };

    /// <summary>The opening file's spelling ("Vadeli" / "Pesin") as a stored terms value.</summary>
    internal static int FromOpeningFile(string workingTerms) =>
        workingTerms == FinanceCreditLimitOpeningBatchFormatV1.WorkingTermsCash ? Cash : Credit;
}
