using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// İP-17 / K1 host adapter: Accounting's Mikro export reads the Cari's Mikro sales and purchase codes (KIM-D92) through
/// the Counterparty owner's authorized party read, never its tables. The owner measures <c>counterparty.parties.read</c>
/// for the caller company-wide (a denial or a narrower scope answers Denied, so an unreadable Cari is never mistaken for an
/// empty code); any failure answers Unavailable (fail-closed). More parties than one read carries is a capacity answer
/// (Unavailable), never a denial: the store reads in parts of <see cref="AccountingMikroExportRulesV1.MaximumPartyCodeRead"/>.
/// A party without an account in the server-resolved company, or an empty code, answers null codes and the export row is
/// queued, never guessed.
/// </summary>
public sealed class AccountingMikroPartyCodeSourceV1(
    ICounterpartyReadService counterparties,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority) : IAccountingMikroPartyCodeSourceV1
{
    public async Task<AccountingMikroPartyCodeAnswerV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> partyIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(partyIds);
        if (!Current(companyId))
        {
            return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
        }

        if (partyIds.Count > AccountingMikroExportRulesV1.MaximumPartyCodeRead || partyIds.Any(id => id == Guid.Empty))
        {
            return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
        }

        // The owner read hides an unauthorized company as "no account"; measure the read name first so a missing grant is
        // a denial, never a silently empty Cari code.
        var scope = await authority.RevalidatePermissionScopeAsync(ErpPermissions.CounterpartyPartiesRead, companyId, cancellationToken);
        if (scope is not { IsGranted: true, IsCompanyWide: true } || !Current(companyId))
        {
            return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
        }

        var actor = currentUser.UserId;
        var items = new List<AccountingMikroPartyCodeV1>(partyIds.Count);
        foreach (var partyId in partyIds.Distinct())
        {
            CounterpartyDetailView? party;
            try
            {
                party = await counterparties.GetAuthorizedPartyAsync(partyId, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
            }

            if (!Current(companyId) || !string.Equals(actor, currentUser.UserId, StringComparison.Ordinal))
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Denied, []);
            }

            if (party is not null && party.Id != partyId)
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
            }

            var accounts = party?.CompanyAccounts.Where(account => account.CompanyId == companyId).ToArray() ?? [];
            if (accounts.Length > 1)
            {
                return new(AccountingMikroPartyCodeOutcomeV1.Unavailable, []);
            }

            var account = accounts.SingleOrDefault();
            items.Add(new AccountingMikroPartyCodeV1(partyId, Code(account?.ExternalIntegrationCode),
                Code(account?.ExternalPurchaseIntegrationCode)));
        }

        return new(AccountingMikroPartyCodeOutcomeV1.Found, items);
    }

    private static string? Code(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private bool Current(Guid companyId) => companyId != Guid.Empty && companyContext.IsResolved
        && companyContext.CompanyId == companyId && currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId) && currentUser.CanAccessCompany(companyId);
}
