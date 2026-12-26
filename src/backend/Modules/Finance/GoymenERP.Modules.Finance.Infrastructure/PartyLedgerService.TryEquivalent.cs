using System.Globalization;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-029 (FNS-D163, FNS-D164, FNS-D189, FNS-D205): the statement's informational TL equivalents. Every currency block is
/// converted at the TCMB forex selling rate (FNS-D160) of one rate day — the requested day or, when none is given, the company
/// business day of the read. Each row is converted and rounded on its own by <see cref="FinanceFunctionalAmountCalculator"/>;
/// the debit and credit totals are the sums of those rounded rows; each balance is one item. A missing rate leaves the whole
/// block "kur yok" (Unavailable) with no TL figure; nothing is taken from another day and no total is computed from a part.
/// Balances stay in their own currency (FNS-D6): these figures never enter a balance.
/// </summary>
public sealed partial class PartyLedgerService
{
    private async Task<PartyLedgerView> WithTryEquivalentsAsync(PartyLedgerView ledger, DateOnly? requestedDay,
        CancellationToken cancellationToken)
    {
        DateOnly? rateDay = requestedDay;
        if (rateDay is null && FinanceBusinessDay.TryToday(clock ?? TimeProvider.System, out var today)) rateDay = today;
        var blocks = new List<PartyLedgerCurrency>(ledger.Currencies.Count);
        foreach (var block in ledger.Currencies)
            blocks.Add(await BlockAsync(block, rateDay, cancellationToken));
        return ledger with { Currencies = blocks };
    }

    private async Task<PartyLedgerCurrency> BlockAsync(PartyLedgerCurrency block, DateOnly? rateDay,
        CancellationToken cancellationToken)
    {
        if (!Visible(block))
            return block with { TryEquivalent = new(PartyTryEquivalentState.Withheld, rateDay, null, null, null, null, null) };
        var local = tryRates?.TryCurrencyId ?? SettingsCurrencyIdentitiesV1.TurkishLira;
        string? rate = null;
        if (block.CurrencyId != local)
        {
            rate = rateDay is { } day ? await RateAsync(day, block.CurrencyId, cancellationToken) : null;
            if (rate is null)
                return block with { TryEquivalent = new(PartyTryEquivalentState.Unavailable, rateDay, null, null, null, null, null) };
        }

        var entries = new List<PartyLedgerEntry>(block.Entries.Count);
        var debit = Zero();
        var credit = Zero();
        foreach (var entry in block.Entries)
        {
            if (Tl(entry.Amount.Money!.Amount, rate) is not { } tl || !FinanceExactDecimalText.TryParseNonNegative(tl, out var value))
                return block with { TryEquivalent = new(PartyTryEquivalentState.Unavailable, rateDay, rate, null, null, null, null) };
            if (entry.Side == PartyLedgerSide.Debit) debit = debit.Add(value); else credit = credit.Add(value);
            entries.Add(entry with { TryAmount = tl });
        }
        var closing = Balance(block.ClosingBalance, rate);
        var opening = block.OpeningBalance is { } open ? Balance(open, rate) : null;
        if (closing is null || block.OpeningBalance is not null && opening is null)
            return block with { TryEquivalent = new(PartyTryEquivalentState.Unavailable, rateDay, rate, null, null, null, null) };
        return block with
        {
            Entries = entries,
            TryEquivalent = new(PartyTryEquivalentState.Calculated, rateDay, rate, debit.Text, credit.Text, opening, closing),
        };
    }

    private static bool Visible(PartyLedgerCurrency block) =>
        block.ClosingBalance.Amount.Disclosure == AmountDisclosure.Visible
        && block.Entries.All(entry => entry.Amount is { Disclosure: AmountDisclosure.Visible, Money: not null })
        && block.OpeningBalance is null or { Amount.Disclosure: AmountDisclosure.Visible };

    private static PartyLedgerTryBalanceV1? Balance(PartyLedgerBalanceView balance, string? rate)
    {
        if (balance.Side is not { } side || balance.Amount.Money is not { } money) return null;
        if (side == PartyLedgerBalanceSide.Zero) return new(PartyLedgerBalanceSide.Zero, "0");
        return Tl(money.Amount, rate) is { } tl ? new(side, tl) : null;
    }

    /// <summary>The TL value of a positive amount: itself in TRY (<paramref name="rate"/> null), else the one calculator's.</summary>
    private static string? Tl(string amount, string? rate) =>
        rate is null ? FinanceExactDecimalText.TryParsePositive(amount, out _) ? amount : null
            : FinanceFunctionalAmountCalculator.TlValue(amount, rate);

    private async Task<string?> RateAsync(DateOnly day, Guid currency, CancellationToken cancellationToken)
    {
        if (tryRates is null) return null;
        try
        {
            var answer = await tryRates.ReadAsync(day, currency, cancellationToken);
            return answer is { Outcome: FinanceTryRateOutcomeV1.Resolved, SellingRate: { } value } && value > 0m
                ? value.ToString(CultureInfo.InvariantCulture) : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Any other owner failure is only a missing rate ("kur yok").
            return null;
        }
    }

    private static FinanceExactDecimalText Zero()
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var zero);
        return zero;
    }
}
