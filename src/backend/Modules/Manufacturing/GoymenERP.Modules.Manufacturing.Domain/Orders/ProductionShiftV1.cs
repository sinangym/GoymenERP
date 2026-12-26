using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Modules.Manufacturing.Domain.Orders;

/// <summary>
/// The shift a production fact belongs to: the business day the shift starts on (URT-D88) and its hours. Both hours are null when the
/// work happened outside every shift; <see cref="Day"/> is then the day it happened. <see cref="CalendarVersion"/> is the calendar revision
/// that answered, so a later calendar change does not move a recorded fact.
/// </summary>
public sealed record ProductionShiftV1(DateOnly Day, TimeOnly? Start, TimeOnly? End, long CalendarVersion);

/// <summary>The one place that says which shift a moment is in. The end is not part of the shift: 16:00 belongs to the 16:00 shift.</summary>
public static class ProductionShiftFinderV1
{
    public static ProductionShiftV1 Find(DateTimeOffset moment, TimeZoneInfo zone, IReadOnlyList<DueDateCalendarShiftV1> shifts,
        IReadOnlyCollection<DateOnly> closedDays, long calendarVersion)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(shifts);
        ArgumentNullException.ThrowIfNull(closedDays);
        var local = TimeZoneInfo.ConvertTime(moment, zone).DateTime;
        var today = DateOnly.FromDateTime(local);
        // An overnight shift belongs to the day it starts on, so yesterday's may still run.
        foreach (var day in new[] { today, today.AddDays(-1) })
        {
            if (closedDays.Contains(day)) continue;
            foreach (var shift in shifts.Where(shift => shift.Day == day.DayOfWeek))
            {
                var ends = day.ToDateTime(shift.End).AddDays(shift.End < shift.Start ? 1 : 0);
                if (local >= day.ToDateTime(shift.Start) && local < ends) return new(day, shift.Start, shift.End, calendarVersion);
            }
        }

        return new(today, null, null, calendarVersion);
    }
}
