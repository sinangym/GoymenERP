using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// Cari-owned runtime of <see cref="ICounterpartyOpeningPartyCodeResolverV1"/> (YOL-D76). A code in the canonical ERP form
/// (<c>CAR-</c> and the sequence, KIM-D60) is matched against the card's code only; any other code is matched byte for
/// byte against the Mikro sales code and the Mikro purchase code on this company's account (KIM-D92); each answer names
/// which field matched, and the consumer chooses which ones it accepts. Three no-tracking queries under the company's
/// query filter (the account), authority measured before and after them; at most
/// <see cref="CounterpartyOpeningPartyCodeV1.MaximumCodes"/> distinct codes. A refusal throws
/// <see cref="UnauthorizedAccessException"/> before any row is read; an invalid request throws <see cref="ArgumentException"/>.
/// </summary>
public sealed class CounterpartyOpeningPartyCodeResolverV1(
    CounterpartyDbContext database,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority) : ICounterpartyOpeningPartyCodeResolverV1
{
    private const int MaximumCodeLength = 128;

    public async Task<IReadOnlyList<CounterpartyOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await RequireScopeAsync(cancellationToken);
        ArgumentNullException.ThrowIfNull(codes);
        var requested = codes.ToArray();
        if (requested.Length is < 1 or > CounterpartyOpeningPartyCodeV1.MaximumCodes
            || requested.Any(code => string.IsNullOrEmpty(code) || code != code.Trim())
            || requested.Distinct(StringComparer.Ordinal).Count() != requested.Length)
            throw new ArgumentException("Cari kodu listesi geçersiz.", nameof(codes));

        var partyCodes = new Dictionary<PartyCode, string>();
        var salesCodes = new List<string>();
        foreach (var code in requested)
        {
            if (code.StartsWith("CAR-", StringComparison.Ordinal))
            {
                if (TryParsePartyCode(code) is { } parsed && parsed.Value == code) partyCodes[parsed] = code;
            }
            else if (code.Length <= MaximumCodeLength)
            {
                salesCodes.Add(code);
            }
        }

        var answers = new List<CounterpartyOpeningPartyCodeV1>();
        try
        {
            if (partyCodes.Count > 0)
            {
                var keys = partyCodes.Keys.ToList();
                var rows = await (from party in database.Parties.AsNoTracking()
                        join account in database.CompanyPartyAccounts.AsNoTracking() on party.Id equals account.PartyId
                        where keys.Contains(party.Code) && account.CompanyId == scope.CompanyId
                        select new Row(party.Id, party.Code, party.LegalName, party.IsActive, account.Id, account.IsActive,
                            account.Roles, account.ExternalIntegrationCode))
                    .ToListAsync(cancellationToken);
                answers.AddRange(rows.Where(row => partyCodes.ContainsKey(row.Code))
                    .Select(row => Answer(partyCodes[row.Code], CounterpartyOpeningPartyCodeV1.MatchedByPartyCode, row)));
            }

            if (salesCodes.Count > 0)
            {
                var purchaseRows = await (from account in database.CompanyPartyAccounts.AsNoTracking()
                        join party in database.Parties.AsNoTracking() on account.PartyId equals party.Id
                        where account.CompanyId == scope.CompanyId && account.ExternalPurchaseIntegrationCode != null
                            && salesCodes.Contains(account.ExternalPurchaseIntegrationCode)
                        select new Row(party.Id, party.Code, party.LegalName, party.IsActive, account.Id, account.IsActive,
                            account.Roles, account.ExternalPurchaseIntegrationCode))
                    .ToListAsync(cancellationToken);
                var askedPurchase = salesCodes.ToHashSet(StringComparer.Ordinal);
                answers.AddRange(purchaseRows.Where(row => row.SalesCode is not null && askedPurchase.Contains(row.SalesCode))
                    .Select(row => Answer(row.SalesCode!, CounterpartyOpeningPartyCodeV1.MatchedByPurchaseIntegrationCode, row)));

                var rows = await (from account in database.CompanyPartyAccounts.AsNoTracking()
                        join party in database.Parties.AsNoTracking() on account.PartyId equals party.Id
                        where account.CompanyId == scope.CompanyId && account.ExternalIntegrationCode != null
                            && salesCodes.Contains(account.ExternalIntegrationCode)
                        select new Row(party.Id, party.Code, party.LegalName, party.IsActive, account.Id, account.IsActive,
                            account.Roles, account.ExternalIntegrationCode))
                    .ToListAsync(cancellationToken);
                var asked = salesCodes.ToHashSet(StringComparer.Ordinal);
                answers.AddRange(rows.Where(row => row.SalesCode is not null && asked.Contains(row.SalesCode))
                    .Select(row => Answer(row.SalesCode!, CounterpartyOpeningPartyCodeV1.MatchedBySalesIntegrationCode, row)));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // A failure observed under a stale or no-longer-permitted caller can disclose as much as a success.
            await RequireSameScopeAsync(scope, cancellationToken);
            throw;
        }

        await RequireSameScopeAsync(scope, cancellationToken);
        return [.. answers.OrderBy(answer => answer.Code, StringComparer.Ordinal).ThenBy(answer => answer.CompanyAccountId)];
    }

    private static CounterpartyOpeningPartyCodeV1 Answer(string code, string matchedBy, Row row) => new(code, matchedBy,
        row.PartyId, row.Code.Value, row.LegalName, row.PartyIsActive, row.AccountId, row.AccountIsActive, RoleNames(row.Roles));

    private static IReadOnlyList<string> RoleNames(PartyRole roles) =>
        [.. Enum.GetValues<PartyRole>().Where(role => role != PartyRole.None && roles.HasFlag(role)).Select(role => role.ToString())];

    private static PartyCode? TryParsePartyCode(string code)
    {
        try
        {
            return PartyCode.Parse(code);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private async Task<(Guid CompanyId, string ActorId)> RequireScopeAsync(CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved || companyContext.CompanyId == Guid.Empty
            || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new UnauthorizedAccessException();
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var permission = await authority.RevalidatePermissionScopeAsync(ErpPermissions.CounterpartyPartiesRead, companyId,
            cancellationToken);
        if (permission is not { IsGranted: true, IsCompanyWide: true })
            throw new UnauthorizedAccessException();
        return (companyId, actorId);
    }

    private async Task RequireSameScopeAsync((Guid CompanyId, string ActorId) scope, CancellationToken cancellationToken)
    {
        var current = await RequireScopeAsync(cancellationToken);
        if (current.CompanyId != scope.CompanyId || !string.Equals(current.ActorId, scope.ActorId, StringComparison.Ordinal))
            throw new UnauthorizedAccessException();
    }

    private sealed record Row(Guid PartyId, PartyCode Code, string LegalName, bool PartyIsActive, Guid AccountId,
        bool AccountIsActive, PartyRole Roles, string? SalesCode);
}
