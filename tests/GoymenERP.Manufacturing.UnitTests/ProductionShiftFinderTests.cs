using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>URT-D125, URT-D88: which shift a moment of work belongs to. SENTETIK calendar in Istanbul time (UTC+3).</summary>
public sealed class ProductionShiftFinderTests
{
    // Monday 4 January 2027: 08:00-16:00 and 22:00-06:00. Tuesday 5 January works the same hours but is closed.
    private static readonly DueDateCalendarShiftV1[] Shifts =
    [
        new(DayOfWeek.Monday, new(8, 0), new(16, 0)), new(DayOfWeek.Monday, new(22, 0), new(6, 0)),
        new(DayOfWeek.Tuesday, new(8, 0), new(16, 0)), new(DayOfWeek.Tuesday, new(22, 0), new(6, 0)),
    ];

    [Theory]
    [InlineData("2027-01-04T05:00:00Z", "2027-01-04", "08:00", "16:00")] // 08:00: the start is in the shift
    [InlineData("2027-01-04T12:59:59Z", "2027-01-04", "08:00", "16:00")] // 15:59:59
    [InlineData("2027-01-04T13:00:00Z", "2027-01-04", null, null)] // 16:00: the end is not
    [InlineData("2027-01-04T19:00:00Z", "2027-01-04", "22:00", "06:00")]
    [InlineData("2027-01-05T02:59:00Z", "2027-01-04", "22:00", "06:00")] // 05:59 on the closed Tuesday is Monday's shift
    [InlineData("2027-01-05T03:00:00Z", "2027-01-05", null, null)]
    [InlineData("2027-01-05T07:00:00Z", "2027-01-05", null, null)] // closed day
    [InlineData("2027-01-05T22:00:00Z", "2027-01-06", null, null)] // 01:00 after the closed day's own night shift
    public void A_moment_belongs_to_the_shift_that_started_before_it(string moment, string day, string? start, string? end)
    {
        var shift = ProductionShiftFinderV1.Find(DateTimeOffset.Parse(moment, System.Globalization.CultureInfo.InvariantCulture),
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul"), Shifts, [new DateOnly(2027, 1, 5)], 7);

        Assert.Equal(new ProductionShiftV1(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture),
            start is null ? null : TimeOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture),
            end is null ? null : TimeOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture), 7), shift);
    }
}
