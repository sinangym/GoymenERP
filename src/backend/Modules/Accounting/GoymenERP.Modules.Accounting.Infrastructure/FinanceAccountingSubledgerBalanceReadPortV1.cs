using System.Globalization;
using System.Text.RegularExpressions;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// İP-08 / M1: answers <see cref="IAccountingSubledgerBalanceReadPortV1"/> through Finance's OWN authorized contracts
/// (no Finance table is read here): the dated open-item positions (<c>ListPositionsAsOfAuthorizedAsync</c>, YOL-D45:
/// missing date proof is Unavailable, never today's balance) and the treasury ledger balance through the date
/// (<c>IFinanceTreasuryBalanceReadV1</c>). Finance measures its own read and amount permissions for the server's actor.
/// Every outstanding amount is summed per currency exactly as Finance discloses it; a redacted amount is Denied and an
/// unreadable one Unavailable. Stock (İP-08 / M1b) is answered by <see cref="IAccountingStockValueReadPortV1"/>, the
/// host's adapter over Inventory's owner contract (the CURRENT value, #1189 7871442056); without it the stock row stays
/// Unavailable. No valuation is computed here.
/// </summary>
public sealed partial class FinanceAccountingSubledgerBalanceReadPortV1(
    ICompanyContext company,
    ICurrentUser user,
    ICorrelationContext correlation,
    IFinanceOpenItemReadServiceV1? openItems = null,
    IFinanceTreasuryBalanceReadV1? treasury = null,
    IAccountingStockValueReadPortV1? stock = null) : IAccountingSubledgerBalanceReadPortV1
{
    public async Task<AccountingSubledgerReadAnswerV1> ReadAsync(
        Guid companyId,
        string subledgerKind,
        Guid? scopeId,
        DateOnly asOf,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty || asOf == default || !company.IsResolved || company.CompanyId != companyId
            || user.UserId is not { Length: > 0 } actor)
        {
            return AccountingSubledgerReadAnswerV1.Denied();
        }

        var context = new FinanceContext(companyId, actor,
            correlation.IsResolved ? correlation.CorrelationId : $"subledger-reconciliation-{Guid.NewGuid():N}",
            correlation.IsResolved ? correlation.CausationId : null);
        return subledgerKind switch
        {
            AccountingSubledgerKindsV1.Receivable when scopeId is null =>
                await OpenItemsAsync(context, FinanceOpenItemDirectionV1.Receivable, asOf, cancellationToken),
            AccountingSubledgerKindsV1.Payable when scopeId is null =>
                await OpenItemsAsync(context, FinanceOpenItemDirectionV1.Payable, asOf, cancellationToken),
            AccountingSubledgerKindsV1.Bank when scopeId is { } bank =>
                await TreasuryAsync(context, FinanceTreasuryAccountKindV1.Bank, bank, asOf, cancellationToken),
            AccountingSubledgerKindsV1.Cash when scopeId is { } cash =>
                await TreasuryAsync(context, FinanceTreasuryAccountKindV1.Cash, cash, asOf, cancellationToken),
            AccountingSubledgerKindsV1.Stock when scopeId is null => stock is null
                ? AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.StockValueReadMissing)
                : await stock.ReadCurrentAsync(companyId, cancellationToken),
            _ => AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable),
        };
    }

    private async Task<AccountingSubledgerReadAnswerV1> OpenItemsAsync(FinanceContext context,
        FinanceOpenItemDirectionV1 direction, DateOnly asOf, CancellationToken cancellationToken)
    {
        if (openItems is null)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        var totals = new SortedDictionary<Guid, decimal>();
        var seenCursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var result = await openItems.ListPositionsAsOfAuthorizedAsync(context, asOf, direction,
                new SourceListRequest(cursor), cancellationToken);
            if (result.Outcome != ReadOutcome.Found || result.Resource is not { } page)
            {
                return result.Outcome == ReadOutcome.Denied
                    ? AccountingSubledgerReadAnswerV1.Denied()
                    : AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            if (page.CompanyId != context.CompanyId)
            {
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            foreach (var item in page.Items)
            {
                if (item.OutstandingAmount.Disclosure == AmountDisclosure.Redacted)
                {
                    // The amount authority is missing: positions are withheld with it.
                    return AccountingSubledgerReadAnswerV1.Denied();
                }

                if (item.CompanyId != context.CompanyId || item.Direction != direction || item.CurrencyId == Guid.Empty
                    || item.HistoricalPositions is not { Count: > 0 } positions)
                {
                    return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
                }

                foreach (var position in positions)
                {
                    if (position.OutstandingAmount.Disclosure == AmountDisclosure.Redacted)
                    {
                        return AccountingSubledgerReadAnswerV1.Denied();
                    }

                    if (position.OutstandingAmount is not { Disclosure: AmountDisclosure.Visible, Money: { } money }
                        || money.CurrencyId != item.CurrencyId
                        || !TryAmount(money.Amount, out var amount) || amount < 0m)
                    {
                        return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
                    }

                    totals[item.CurrencyId] = totals.GetValueOrDefault(item.CurrencyId) + amount;
                }
            }

            cursor = page.NextCursor;
            if (cursor is not null && !seenCursors.Add(cursor))
            {
                // A cursor the owner already issued would never end: fail closed, never a cut total.
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }
        }
        while (cursor is not null);

        return AccountingSubledgerReadAnswerV1.Found(
            [.. totals.Select(pair => new AccountingSubledgerBalanceV1(pair.Key, pair.Value))]);
    }

    private async Task<AccountingSubledgerReadAnswerV1> TreasuryAsync(FinanceContext context,
        FinanceTreasuryAccountKindV1 kind, Guid accountId, DateOnly asOf, CancellationToken cancellationToken)
    {
        if (treasury is null)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        var result = await treasury.ReadAuthorizedAsync(context, kind, accountId, asOf, cancellationToken);
        switch (result.Outcome)
        {
            case ReadOutcome.Denied:
                return AccountingSubledgerReadAnswerV1.Denied();
            case ReadOutcome.NotFound:
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.ScopeNotFound);
            case ReadOutcome.Found when result.Resource is { } view
                && view.CompanyId == context.CompanyId && view.Kind == kind && view.AccountId == accountId
                && view.ThroughDate == asOf && view.CurrencyId != Guid.Empty && TryAmount(view.Balance, out var balance):
                return AccountingSubledgerReadAnswerV1.Found([new AccountingSubledgerBalanceV1(view.CurrencyId, balance)]);
            default:
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }
    }

    /// <summary>Finance's exact decimal text: digits, an optional fraction after <c>.</c> and an optional leading <c>-</c>.</summary>
    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        return text is not null && ExactDecimal().IsMatch(text)
               && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                   CultureInfo.InvariantCulture, out amount);
    }

    [GeneratedRegex(@"\A-?[0-9]+(?:\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ExactDecimal();
}
