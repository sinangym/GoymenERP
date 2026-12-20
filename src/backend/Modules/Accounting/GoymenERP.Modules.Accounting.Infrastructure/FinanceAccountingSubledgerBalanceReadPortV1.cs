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
/// (no Finance table is read here): the company's party balance through the date (<c>IFinancePartyBalanceAsOfReadV1</c>:
/// the party ledger's own closing balance of every party account, SINAN-CEVAP #1189 7873792060 item 1; never the
/// open-item remainder, which is not a balance) and the treasury ledger balance through the date
/// (<c>IFinanceTreasuryBalanceReadV1</c>). Finance measures its own read and amount permissions for the server's actor;
/// a redacted amount is Denied and an unreadable one Unavailable. Stock (İP-08 / M1b) is answered by
/// <see cref="IAccountingStockValueReadPortV1"/>, the host's adapter over Inventory's owner contract (the CURRENT value,
/// #1189 7871442056); without it the stock row stays Unavailable. No valuation is computed here.
/// </summary>
public sealed partial class FinanceAccountingSubledgerBalanceReadPortV1(
    ICompanyContext company,
    ICurrentUser user,
    ICorrelationContext correlation,
    IFinancePartyBalanceAsOfReadV1? parties = null,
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
            AccountingSubledgerKindsV1.Party when scopeId is null => await PartiesAsync(context, asOf, cancellationToken),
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

    private async Task<AccountingSubledgerReadAnswerV1> PartiesAsync(FinanceContext context, DateOnly asOf,
        CancellationToken cancellationToken)
    {
        if (parties is null)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.NotConnected);
        }

        var result = await parties.ReadAuthorizedAsync(context, asOf, cancellationToken);
        if (result.Outcome != ReadOutcome.Found || result.Resource is not { } view)
        {
            return result.Outcome == ReadOutcome.Denied
                ? AccountingSubledgerReadAnswerV1.Denied()
                : AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        if (view.CompanyId != context.CompanyId || view.ThroughDate != asOf)
        {
            return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
        }

        var balances = new List<AccountingSubledgerBalanceV1>(view.Currencies.Count);
        foreach (var currency in view.Currencies)
        {
            var balance = currency.Balance;
            if (balance.Amount.Disclosure == AmountDisclosure.Redacted)
            {
                // The ledger amount authority is missing: the balance is withheld with it.
                return AccountingSubledgerReadAnswerV1.Denied();
            }

            if (currency.CurrencyId == Guid.Empty || balances.Any(existing => existing.CurrencyId == currency.CurrencyId)
                || balance.Amount is not { Disclosure: AmountDisclosure.Visible, Money: { } money }
                || money.CurrencyId != currency.CurrencyId
                || !TryAmount(money.Amount, out var amount) || amount < 0m)
            {
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            if (Signed(balance.Side, amount) is not { } value)
            {
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            balances.Add(new AccountingSubledgerBalanceV1(currency.CurrencyId, value));
        }

        // İP-08 / M1c (#1189 7884027915 item 5 (a)): the owner's late-acceptance note, taken as told and kept apart from
        // the balance. A withheld note amount is Denied with the balance; a broken note is Unavailable, never dropped.
        var late = new List<AccountingSubledgerLateAcceptanceV1>(view.LateAcceptances?.Count ?? 0);
        foreach (var note in view.LateAcceptances ?? [])
        {
            if (note?.Amount is not { } amountView)
            {
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            if (amountView.Amount.Disclosure == AmountDisclosure.Redacted)
            {
                return AccountingSubledgerReadAnswerV1.Denied();
            }

            if (note.CurrencyId == Guid.Empty || note.OpenItemCount <= 0 || late.Any(existing => existing.CurrencyId == note.CurrencyId)
                || amountView.Amount is not { Disclosure: AmountDisclosure.Visible, Money: { } money }
                || money.CurrencyId != note.CurrencyId || !TryAmount(money.Amount, out var amount) || amount < 0m
                || Signed(amountView.Side, amount) is not { } signed)
            {
                return AccountingSubledgerReadAnswerV1.Unavailable(AccountingSubledgerUnavailableReasonsV1.OwnerUnavailable);
            }

            late.Add(new AccountingSubledgerLateAcceptanceV1(note.CurrencyId, note.OpenItemCount, signed));
        }

        return AccountingSubledgerReadAnswerV1.Found(balances, lateAcceptances: late.Count == 0 ? null : late);
    }

    /// <summary>The ledger's side, as stated: a debit (the parties owe) is the trial balance's debit-minus-credit +.</summary>
    private static decimal? Signed(PartyLedgerBalanceSide? side, decimal amount) => side switch
    {
        PartyLedgerBalanceSide.Zero when amount == 0m => 0m,
        PartyLedgerBalanceSide.Debit when amount > 0m => amount,
        PartyLedgerBalanceSide.Credit when amount > 0m => -amount,
        _ => null,
    };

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
