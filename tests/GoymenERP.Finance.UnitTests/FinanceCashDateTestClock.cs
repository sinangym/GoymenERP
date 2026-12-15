namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D216 / FNS-D217 tests: a server clock fixed at one instant (the record time of a stored cash date).</summary>
internal sealed class FinanceCashDateTestClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;

    /// <summary>Noon in Istanbul of the business day before <paramref name="day"/>: that day is then after "today".</summary>
    public static FinanceCashDateTestClock DayBefore(DateOnly day) =>
        new(new DateTimeOffset(day.AddDays(-1).ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));
}
