using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-08 / M1 (SINAN-CEVAP #1189 7873792060 item 1): the company's party balance through a date. It reads the same party
/// accounts as the period carry snapshot (<see cref="PartyLedgerService.ListAccountsWithFactsAsync"/>) and asks the party
/// ledger's own boundary read for each account's closing balance through the date (every recorded fact from the start,
/// no carry added, refused rather than cut). The closing balances are added per currency as the ledger states them
/// (debit minus credit); nothing is recalculated here. Reads only the context company's rows and never saves.
/// </summary>
public sealed class FinancePartyBalanceAsOfReadService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions) : IFinancePartyBalanceAsOfReadV1
{
    public async Task<ReadResult<FinancePartyBalanceAsOfViewV1>> ReadAuthorizedAsync(FinanceContext context,
        DateOnly throughDate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return Answer(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return Answer(Refusal(read), null);
        }

        if (throughDate == default || throughDate == DateOnly.MaxValue)
        {
            return Answer(ReadOutcome.NotFound, null);
        }

        var accounts = await PartyLedgerService.ListAccountsWithFactsAsync(dbContext, cancellationToken);
        if (accounts.Count > FinancePartyBalanceAsOfRules.MaximumPartyAccounts)
        {
            return await AfterAsync(context, Answer(ReadOutcome.Unavailable, null), cancellationToken);
        }

        var ledger = new PartyLedgerService(dbContext, companyContext, currentUser, permissions);
        var debits = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var credits = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var redacted = new HashSet<Guid>();
        foreach (var (partyId, accountId) in accounts)
        {
            var answer = await ledger.ReadBoundaryAuthorizedAsync(context, partyId, accountId, throughDate, cancellationToken);
            if (answer.Outcome != PartyLedgerOutcome.Found || answer.Ledger is not { } value)
            {
                return Answer(answer.Outcome == PartyLedgerOutcome.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
            }

            if (value.CompanyId != context.CompanyId || value.PartyId != partyId || value.CompanyAccountId != accountId)
            {
                return Answer(ReadOutcome.Unavailable, null);
            }

            foreach (var currency in value.Currencies)
            {
                var balance = currency.ClosingBalance;
                if (currency.CurrencyId == Guid.Empty)
                {
                    return Answer(ReadOutcome.Unavailable, null);
                }

                debits.TryAdd(currency.CurrencyId, default);
                credits.TryAdd(currency.CurrencyId, default);
                if (balance.Amount.Disclosure == AmountDisclosure.Redacted)
                {
                    redacted.Add(currency.CurrencyId);
                    continue;
                }

                if (balance.Amount is not { Disclosure: AmountDisclosure.Visible, Money: { } money }
                    || money.CurrencyId != currency.CurrencyId
                    || !FinanceExactDecimalText.TryParseNonNegative(money.Amount, out var amount))
                {
                    return Answer(ReadOutcome.Unavailable, null);
                }

                switch (balance.Side)
                {
                    case PartyLedgerBalanceSide.Zero when amount.IsZero:
                        break;
                    case PartyLedgerBalanceSide.Debit when !amount.IsZero:
                        debits[currency.CurrencyId] = debits[currency.CurrencyId].Add(amount);
                        break;
                    case PartyLedgerBalanceSide.Credit when !amount.IsZero:
                        credits[currency.CurrencyId] = credits[currency.CurrencyId].Add(amount);
                        break;
                    default:
                        // A side that does not match its amount is a broken ledger answer: never a guessed total.
                        return Answer(ReadOutcome.Unavailable, null);
                }
            }
        }

        var currencies = new List<FinancePartyBalanceAsOfCurrencyV1>(debits.Count);
        foreach (var (currencyId, debit) in debits)
        {
            if (redacted.Contains(currencyId))
            {
                currencies.Add(new FinancePartyBalanceAsOfCurrencyV1(currencyId, new PartyLedgerBalanceView(null, new AmountView(AmountDisclosure.Redacted, null))));
                continue;
            }

            var credit = credits[currencyId];
            var comparison = debit.CompareTo(credit);
            var net = comparison >= 0 ? debit.Subtract(credit) : credit.Subtract(debit);
            var side = comparison == 0 ? PartyLedgerBalanceSide.Zero
                : comparison > 0 ? PartyLedgerBalanceSide.Debit : PartyLedgerBalanceSide.Credit;
            currencies.Add(new FinancePartyBalanceAsOfCurrencyV1(currencyId, new PartyLedgerBalanceView(side,
                new AmountView(AmountDisclosure.Visible, new MoneyText(net.Text, currencyId)))));
        }

        var lateAcceptances = await LateAcceptancesAsync(context, throughDate, cancellationToken);
        if (lateAcceptances is null)
        {
            return Answer(ReadOutcome.Unavailable, null);
        }

        return await AfterAsync(context, Answer(ReadOutcome.Found,
            new FinancePartyBalanceAsOfViewV1(context.CompanyId, throughDate, accounts.Count, currencies, lateAcceptances)),
            cancellationToken);
    }

    /// <summary>
    /// İP-08 / M1c (SINAN-CEVAP #1189 7884027915 item 5 (a)): the recorded official invoice open items the party ledger
    /// dates AFTER <paramref name="throughDate"/> (it dates an open item by the UTC day Finance admitted it) although their
    /// verified economic (document) date is on or before it. Their recorded original amounts are added per currency in
    /// the ledger's sides; no balance is changed and nothing is recalculated. Null (Unavailable) for a broken row or more
    /// rows than the ledger's own cap; a row without an economic date is never guessed into the note.
    /// </summary>
    private async Task<IReadOnlyList<FinancePartyLateAcceptanceV1>?> LateAcceptancesAsync(FinanceContext context,
        DateOnly throughDate, CancellationToken cancellationToken)
    {
        var admittedAfter = new DateTimeOffset(throughDate.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        const string sales = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment;
        const string purchase = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        var rows = await dbContext.OpenItems.AsNoTracking()
            .Where(row => (row.SourceKind == sales || row.SourceKind == purchase)
                && row.EconomicDate != null && row.EconomicDate <= throughDate && row.CreatedAtUtc >= admittedAfter)
            .OrderBy(row => row.Id)
            .Take(PartyBalanceRules.MaximumFacts + 1)
            .Select(row => new { row.CompanyId, row.SourceKind, row.Direction, row.CurrencyId, row.OriginalAmountText })
            .ToListAsync(cancellationToken);
        if (rows.Count > PartyBalanceRules.MaximumFacts)
        {
            return null;
        }

        var amount = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedgerAmount, null, cancellationToken);
        var visible = amount == PermissionDecision.Allowed;
        var notes = new SortedDictionary<Guid, (int Count, FinanceExactDecimalText Debit, FinanceExactDecimalText Credit)>();
        foreach (var row in rows)
        {
            if (row.CompanyId != context.CompanyId || row.CurrencyId == Guid.Empty
                || FinanceOpenItemDirectionCodes.ForSourceKind(row.SourceKind) != row.Direction
                || !FinanceExactDecimalText.TryParseNonNegative(row.OriginalAmountText, out var original))
            {
                return null;
            }

            var (count, debit, credit) = notes.GetValueOrDefault(row.CurrencyId);
            notes[row.CurrencyId] = row.Direction == FinanceOpenItemDirectionCodes.Receivable
                ? (count + 1, debit.Add(original), credit)
                : (count + 1, debit, credit.Add(original));
        }

        var result = new List<FinancePartyLateAcceptanceV1>(notes.Count);
        foreach (var (currencyId, (count, debit, credit)) in notes)
        {
            if (!visible)
            {
                result.Add(new FinancePartyLateAcceptanceV1(currencyId, count,
                    new PartyLedgerBalanceView(null, new AmountView(AmountDisclosure.Redacted, null))));
                continue;
            }

            var comparison = debit.CompareTo(credit);
            var net = comparison >= 0 ? debit.Subtract(credit) : credit.Subtract(debit);
            var side = comparison == 0 ? PartyLedgerBalanceSide.Zero
                : comparison > 0 ? PartyLedgerBalanceSide.Debit : PartyLedgerBalanceSide.Credit;
            result.Add(new FinancePartyLateAcceptanceV1(currencyId, count, new PartyLedgerBalanceView(side,
                new AmountView(AmountDisclosure.Visible, new MoneyText(net.Text, currencyId)))));
        }

        return result;
    }

    private async Task<ReadResult<FinancePartyBalanceAsOfViewV1>> AfterAsync(FinanceContext context,
        ReadResult<FinancePartyBalanceAsOfViewV1> answer, CancellationToken cancellationToken)
    {
        var again = await permissions.CheckAsync(context, FinanceAction.ReadPartyLedger, null, cancellationToken);
        return again != PermissionDecision.Allowed || !SameContext(context) ? Answer(Refusal(again), null) : answer;
    }

    private static ReadResult<FinancePartyBalanceAsOfViewV1> Answer(ReadOutcome outcome, FinancePartyBalanceAsOfViewV1? view) =>
        new ReadResult<FinancePartyBalanceAsOfViewV1>(outcome, view);

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private static ReadOutcome Refusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;
}
