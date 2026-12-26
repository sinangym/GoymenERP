using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin müşteri kuralı: a credit limit is written only on a Credit (Vadeli) account. Facts
/// that set a limit as their arrangement first record the account as Credit with this SENTETIK seed (an approved direct
/// record, revision 1), through the Finance write guard.
/// </summary>
internal static class FinanceWorkingTermsTestSeed
{
    public static async Task CreditAsync(FinanceDbContext dbContext, Guid companyId, Guid partyId, Guid companyAccountId)
    {
        var now = DateTimeOffset.UtcNow;
        dbContext.PartyWorkingTerms.Add(new PartyWorkingTermsRow
        {
            Id = Guid.NewGuid(), CompanyId = companyId, PartyId = partyId, CompanyAccountId = companyAccountId,
            Terms = FinancePartyWorkingTermsStore.Credit, Status = FinancePartyWorkingTermsStore.Approved,
            Source = FinancePartyWorkingTermsStore.SourceDirect, Reason = "SENTETIK çalışma şekli", BaseRevision = 0,
            AccountRevision = 1, Version = 1, ProposedBy = "SENTETIK-seed", ProposedAtUtc = now, DecidedBy = "SENTETIK-seed",
            DecidedAtUtc = now, UpdatedAtUtc = now,
        });
        await dbContext.SaveChangesAsync();
    }
}
