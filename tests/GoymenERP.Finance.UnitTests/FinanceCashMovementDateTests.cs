using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FNS-D216 ("kasada ileri tarih yok"): a cash movement is dated no later than the company business day (Europe/Istanbul of
/// the server clock). The day before and the day itself pass; the next day is refused with its own code. SENTETIK / NOT_ENV.
/// </summary>
public sealed class FinanceCashMovementDateTests
{
    private static readonly DateTimeOffset IstanbulMorning = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_cash_movement_dated_today_or_earlier_passes_and_a_later_day_is_refused()
    {
        Assert.Null(FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 14), IstanbulMorning));
        Assert.Null(FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 15), IstanbulMorning));

        var refused = FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 16), IstanbulMorning);

        Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
            (refused!.Value.Outcome, refused.Value.Issue.Field, refused.Value.Issue.Code));
        Assert.Equal("cash_movement_future_dated", FinanceCashMovementDate.FutureDatedCode);
    }

    [Fact]
    public void The_business_day_is_the_Istanbul_date_so_the_next_UTC_evening_already_allows_the_next_day()
    {
        // 2026-12-14 22:30 UTC is 2026-12-15 01:30 in Istanbul: the 15th is today, the 16th is still later.
        var lateUtcEvening = new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero);

        Assert.Null(FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 15), lateUtcEvening));
        Assert.NotNull(FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 16), lateUtcEvening, "transfer.occurredOn"));
        Assert.Equal("transfer.occurredOn",
            FinanceCashMovementDate.Refusal(new DateOnly(2026, 12, 16), lateUtcEvening, "transfer.occurredOn")!.Value.Issue.Field);
    }

    [Fact]
    public void An_unknown_business_day_answers_unavailable_and_never_guesses()
    {
        // FinanceBusinessDay answers no day when the host cannot resolve Europe/Istanbul; nothing is guessed (503).
        var unavailable = FinanceCashMovementDate.Decide(new DateOnly(2026, 12, 1), null);

        Assert.Equal((CommandOutcome.Unavailable, "occurredOn", "finance_business_day_unavailable"),
            (unavailable!.Value.Outcome, unavailable.Value.Issue.Field, unavailable.Value.Issue.Code));
        Assert.Null(FinanceCashMovementDate.Decide(new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 15)));
        Assert.Equal(FinanceCashMovementDate.FutureDatedCode,
            FinanceCashMovementDate.Decide(new DateOnly(2026, 12, 16), new DateOnly(2026, 12, 15))!.Value.Issue.Code);
    }
}
