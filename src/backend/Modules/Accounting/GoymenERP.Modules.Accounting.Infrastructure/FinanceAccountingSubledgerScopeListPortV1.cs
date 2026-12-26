using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// Q-19 v2: answers <see cref="IAccountingSubledgerScopeListPortV1"/> through Finance's OWN authorized lists (no Finance
/// table is read here): the company's bank accounts (<see cref="IFinanceBankAccountReader.ListAuthorizedAsync"/>) and its
/// approved or passive cash accounts (<see cref="IFinanceCashAccountMaster.ListAsync"/>; a proposal or a rejection holds no
/// money). Finance measures its own read permissions for the server's actor; a denied list is Denied, a missing or foreign
/// one Unavailable, never an empty list read as "none".
/// </summary>
public sealed class FinanceAccountingSubledgerScopeListPortV1(
    ICompanyContext company,
    ICurrentUser user,
    ICorrelationContext correlation,
    IFinanceBankAccountReader? bankAccounts = null,
    IFinanceCashAccountMaster? cashAccounts = null) : IAccountingSubledgerScopeListPortV1
{
    public async Task<AccountingSubledgerScopeListAnswerV1> ListAsync(Guid companyId, string subledgerKind,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId
            || user.UserId is not { Length: > 0 } actor)
        {
            return AccountingSubledgerScopeListAnswerV1.Denied();
        }

        var context = new FinanceContext(companyId, actor,
            correlation.IsResolved ? correlation.CorrelationId : $"opening-journal-scopes-{Guid.NewGuid():N}",
            correlation.IsResolved ? correlation.CausationId : null);
        return subledgerKind switch
        {
            AccountingSubledgerKindsV1.Bank => await BanksAsync(context, cancellationToken),
            AccountingSubledgerKindsV1.Cash => await CashAsync(context, cancellationToken),
            _ => AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
        };
    }

    private async Task<AccountingSubledgerScopeListAnswerV1> BanksAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (bankAccounts is null)
        {
            return AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        var result = await bankAccounts.ListAuthorizedAsync(context, cancellationToken);
        if (result is not { Outcome: ReadOutcome.Found, Resource: { } page })
        {
            return Refusal(result?.Outcome);
        }

        return page.CompanyId != context.CompanyId
               || page.Items.Any(item => item is null || item.CompanyId != context.CompanyId || item.Id == Guid.Empty)
            ? AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable)
            : AccountingSubledgerScopeListAnswerV1.Found(
                [.. page.Items.Select(item => new AccountingSubledgerScopeV1(item.Id, item.DisplayName))]);
    }

    private async Task<AccountingSubledgerScopeListAnswerV1> CashAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (cashAccounts is null)
        {
            return AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        var result = await cashAccounts.ListAsync(context, cancellationToken);
        if (result is not { Outcome: ReadOutcome.Found, Resource: { } page })
        {
            return Refusal(result?.Outcome);
        }

        return page.CompanyId != context.CompanyId
               || page.Items.Any(item => item?.Account is null || item.Account.CompanyId != context.CompanyId
                                         || item.Account.Id == Guid.Empty || !Enum.IsDefined(item.Account.Status))
            ? AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable)
            : AccountingSubledgerScopeListAnswerV1.Found(
                [.. page.Items.Where(item => item.Account.Status is CashAccountStatus.Approved or CashAccountStatus.Passive)
                    .Select(item => new AccountingSubledgerScopeV1(item.Account.Id, item.Account.DisplayName))]);
    }

    private static AccountingSubledgerScopeListAnswerV1 Refusal(ReadOutcome? outcome) =>
        outcome == ReadOutcome.Denied
            ? AccountingSubledgerScopeListAnswerV1.Denied()
            : AccountingSubledgerScopeListAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
}
