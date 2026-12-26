using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// YOL-D143: every party account of the context company with its party's code and names (EF only, no raw SQL, no write). The
/// account table carries the company: the read names it explicitly; parties are group-wide and joined by id.
/// </summary>
internal sealed class CounterpartyCompanyAccountDirectoryReadPortV1(CounterpartyDbContext dbContext, ICompanyContext companyContext)
    : ICounterpartyCompanyAccountDirectoryReadPortV1
{
    public async Task<CounterpartyCompanyAccountDirectoryV1> ListAsync(int limit, CancellationToken cancellationToken = default)
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
            throw new InvalidOperationException("Counterparty account directory read requires the resolved company.");
        if (limit is < 1 or > ICounterpartyCompanyAccountDirectoryReadPortV1.MaximumLimit)
            throw new InvalidOperationException("Counterparty account directory read limit is outside its technical bound.");
        var companyId = companyContext.CompanyId;
        var rows = await (
                from account in dbContext.CompanyPartyAccounts.AsNoTracking()
                where account.CompanyId == companyId
                join party in dbContext.Parties.AsNoTracking() on account.PartyId equals party.Id
                orderby account.Id
                select new { account.Id, account.PartyId, account.CompanyId, party.Code, party.LegalName, party.TradeName })
            .Take(limit + 1)
            .ToListAsync(cancellationToken);
        if (rows.Any(row => row.CompanyId != companyId))
            throw new InvalidOperationException("Counterparty account directory read answered another company.");
        return new CounterpartyCompanyAccountDirectoryV1(companyId,
            [.. rows.Take(limit).Select(row => new CounterpartyCompanyAccountDirectoryEntryV1(row.PartyId, row.Id, row.Code.Value,
                row.LegalName, row.TradeName))],
            rows.Count > limit);
    }
}
