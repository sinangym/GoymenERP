using GoymenERP.Modules.Counterparty.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

/// <summary>
/// P2-c (KIM-D60): the ERP code of a Cari an opening batch opens comes from the same sequence every Cari creation draws
/// from (<c>CAR-000001</c> onwards), in the caller's transaction. The single fixed statement reads only the next sequence
/// value; it takes no input and touches no row.
/// </summary>
internal static class CounterpartyOpeningPartyCodeSequence
{
    private const string NextValueSql = "SELECT NEXT VALUE FOR [counterparty].[PartyCodeSequence] AS [Value]";

    internal static async Task<PartyCode> NextAsync(CounterpartyDbContext dbContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        // Not composed: NEXT VALUE FOR is not allowed inside the derived table a composed query would wrap it in.
        var values = await dbContext.Database.SqlQueryRaw<long>(NextValueSql).ToListAsync(cancellationToken);
        return PartyCode.FromSequence(values.Single());
    }
}
