using System.Data.Common;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// ASSUMPTION-YOLD259-2 host adapter: answers Finance's <see cref="IFinanceOpeningReleaseReadPortV1"/> from Accounting's release
/// fence on the caller's own connection and transaction. Translation only: an answer this host does not know is Unavailable,
/// never NotReleased.
/// </summary>
public sealed class AccountingFinanceOpeningReleasePortV1(IAccountingOpeningReleaseReadV1 release) : IFinanceOpeningReleaseReadPortV1
{
    public async Task<FinanceOpeningReleaseStateV1> ReadAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        Guid currencyId, CancellationToken cancellationToken = default) =>
        Translate(await release.ReadAsync(connection, transaction, companyId, currencyId, cancellationToken));

    internal static FinanceOpeningReleaseStateV1 Translate(AccountingOpeningReleaseStateV1 state) => state switch
    {
        AccountingOpeningReleaseStateV1.NotReleased => FinanceOpeningReleaseStateV1.NotReleased,
        AccountingOpeningReleaseStateV1.Released => FinanceOpeningReleaseStateV1.Released,
        _ => FinanceOpeningReleaseStateV1.Unavailable,
    };
}
