using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>Existing owner tables, active Supplier role and native versions. The closed consumer authority is
/// measured again around I/O; no caller-selected permission or company is accepted.</summary>
internal sealed class CounterpartyUnorderedSupplierSelectionV1(CounterpartyDbContext database,
    ICompanyContext company, ICurrentUser user, IErpAuthorityRevalidationService authority)
    : ICounterpartyUnorderedSupplierSelectionV1
{
    public async Task<CounterpartyUnorderedSupplierPageV1> SearchAsync(string? query, int limit, CancellationToken token = default)
    {
        var scope = await Fresh(null, token);
        query = query?.Trim();
        if (limit is < 1 or > 100 || query is { Length: > 100 } || query?.Any(char.IsControl) == true)
            throw new ArgumentException("Invalid bounded supplier query.");
        var rows = Rows(scope.CompanyId);
        if (!string.IsNullOrEmpty(query)) rows = rows.Where(row => row.Code.Contains(query) || row.Name.Contains(query));
        var result = await rows.OrderBy(row => row.Code).ThenBy(row => row.AccountId).Take(limit + 1).ToListAsync(token);
        await Fresh(scope, token);
        return new(result.Take(limit).Select(Project).ToArray(), result.Count > limit);
    }
    public async Task<CounterpartyUnorderedSupplierV1?> ReadAsync(Guid partyId, Guid accountId, CancellationToken token = default)
    {
        var scope = await Fresh(null, token);
        if (partyId == Guid.Empty || accountId == Guid.Empty) return null;
        var row = await Rows(scope.CompanyId).SingleOrDefaultAsync(row => row.PartyId == partyId && row.AccountId == accountId, token);
        await Fresh(scope, token);
        return row is null ? null : Project(row);
    }
    private IQueryable<Row> Rows(Guid companyId) =>
        from account in database.CompanyPartyAccounts.AsNoTracking()
        join party in database.Parties.AsNoTracking() on account.PartyId equals party.Id
        where account.CompanyId == companyId && account.IsActive && party.IsActive
            && (account.Roles & PartyRole.Supplier) == PartyRole.Supplier
        select new Row(party.Id, account.Id, account.CompanyId, party.Code.Value, party.LegalName, party.Version, account.Version);
    private static CounterpartyUnorderedSupplierV1 Project(Row row)
    {
        if (row.PartyId == Guid.Empty || row.AccountId == Guid.Empty || row.CompanyId == Guid.Empty
            || string.IsNullOrWhiteSpace(row.Code) || string.IsNullOrWhiteSpace(row.Name) || row.PartyVersion <= 0 || row.AccountVersion <= 0)
            throw new InvalidOperationException("Invalid supplier identity projection.");
        return new(row.PartyId, row.AccountId, row.CompanyId, row.Code, row.Name,
            row.PartyVersion.ToString(CultureInfo.InvariantCulture), row.AccountVersion.ToString(CultureInfo.InvariantCulture));
    }
    private async Task<Scope> Fresh(Scope? expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId) || !company.IsResolved
            || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw new UnauthorizedAccessException();
        var scope = new Scope(company.CompanyId, user.UserId);
        if (expected is not null && expected != scope) throw new UnauthorizedAccessException();
        var grant = await authority.RevalidatePermissionScopeAsync(ErpPermissions.PurchasingGoodsReceiptsRecord, scope.CompanyId, token);
        token.ThrowIfCancellationRequested();
        if (grant is null || !grant.IsGranted || !grant.IsCompanyWide || !user.IsAuthenticated
            || !company.IsResolved || company.CompanyId != scope.CompanyId || user.UserId != scope.ActorId
            || !user.CanAccessCompany(scope.CompanyId)) throw new UnauthorizedAccessException();
        return scope;
    }
    private sealed record Scope(Guid CompanyId, string ActorId);
    private sealed record Row(Guid PartyId, Guid AccountId, Guid CompanyId, string Code, string Name, long PartyVersion, long AccountVersion);
}
