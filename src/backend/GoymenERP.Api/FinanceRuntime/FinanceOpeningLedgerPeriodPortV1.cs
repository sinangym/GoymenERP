using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.FinanceRuntime;

/// <summary>
/// FNS-D310: the open/closed answer for an opening line's ledger day, for a person who may prepare or approve opening
/// balances in this company. It answers no list and no other period fact, and it grants nothing: the period screens still
/// ask <c>accounting.periods.read</c>, and the command itself has already checked its own permission.
/// </summary>
public sealed class FinanceOpeningLedgerPeriodPortV1(FinanceDbContext finance, ICompanyContext company, ICurrentUser user,
    IErpAuthorityRevalidationService authority) : IFinanceOpeningLedgerPeriodPortV1
{
    private static readonly string[] Permissions =
        [ErpPermissions.FinanceOpeningBalancesPropose, ErpPermissions.FinanceOpeningBalancesApprove];

    public Task<RecordPeriodAnswer> ReadAsync(FinanceContext context, DateOnly ledgerDay, CancellationToken cancellationToken) =>
        FinanceCreditAccountingPeriodPortV1.ReadAsync(finance, company, user, authority, Permissions, context, ledgerDay, cancellationToken);
}
