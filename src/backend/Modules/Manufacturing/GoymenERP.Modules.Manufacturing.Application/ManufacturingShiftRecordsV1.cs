using System.Globalization;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Modules.Manufacturing.Application;

// Z-08b (URT-D125): what one line produced and consumed in a shift, over all its orders. Every fact keeps the shift it happened in,
// found from the work center's calendar when it is recorded; the time of the work and the time of the entry stay two values.

/// <summary>The shift of a work center at a moment; null when the calendar cannot be read. A missing shift never refuses production.</summary>
public interface IManufacturingShiftSourceV1
{
    Task<ProductionShiftV1?> FindAsync(Guid companyId, Guid workCenterId, DateTimeOffset moment, CancellationToken cancellationToken = default);
}

public sealed class ManufacturingShiftSourceV1(IOrganizationWorkCenterPlanningReferenceV2? calendars = null) : IManufacturingShiftSourceV1
{
    public async Task<ProductionShiftV1?> FindAsync(Guid companyId, Guid workCenterId, DateTimeOffset moment, CancellationToken cancellationToken = default)
    {
        if (calendars is null) return null;
        try
        {
            var calendar = await calendars.ReadAsync(companyId, workCenterId, cancellationToken);
            return calendar is { Shifts: not null, Holidays: not null } && calendar.WorkCenterId == workCenterId
                && !string.IsNullOrWhiteSpace(calendar.TimeZoneId) && TimeZoneInfo.TryFindSystemTimeZoneById(calendar.TimeZoneId, out var zone)
                    ? ProductionShiftFinderV1.Find(moment, zone, [.. calendar.Shifts.Select(shift => new DueDateCalendarShiftV1(shift.Day, shift.Start, shift.End))],
                        calendar.Holidays, calendar.Version)
                    : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}

/// <summary>One recorded fact as the store holds it.</summary>
public sealed record ManufacturingShiftFactV1(Guid FactId, string Kind, Guid OrderId, Guid ParentRollId, decimal Kg, decimal ReversedKg,
    OutputClass? OutputClass, int? PieceCount, DateTimeOffset OccurredAtUtc, DateTimeOffset RecordedAtUtc, ProductionShiftV1? Shift);

public interface IManufacturingShiftRecordStoreV1
{
    /// <summary>
    /// The facts of the work center whose shift started on <paramref name="day"/>, and those without a known shift that happened between the
    /// two moments; oldest work first, at most <paramref name="limit"/>.
    /// </summary>
    Task<IReadOnlyList<ManufacturingShiftFactV1>> ReadShiftFactsAsync(Guid workCenterId, DateOnly day, DateTimeOffset dayStartsAtUtc,
        DateTimeOffset dayEndsAtUtc, int limit, CancellationToken cancellationToken = default);
}

public sealed record ManufacturingShiftHoursViewV1(string Start, string End);

/// <summary><see cref="ShiftStatus"/>: Shift, OutsideShift, or Unknown (recorded before shifts were kept, or the calendar could not be read).</summary>
public sealed record ManufacturingShiftRecordViewV1(Guid FactId, string Kind, Guid OrderId, Guid ParentRollId, string Kg, string ReversedKg,
    string? OutputClass, int? PieceCount, DateTimeOffset OccurredAtUtc, DateTimeOffset RecordedAtUtc, string ShiftStatus, ManufacturingShiftHoursViewV1? Shift);

/// <summary><see cref="Shifts"/> are the hours the calendar gives the day today; a record keeps the hours it was recorded with.</summary>
public sealed record ManufacturingShiftRecordsViewV1(Guid WorkCenterId, DateOnly Day, string TimeZoneId, IReadOnlyList<ManufacturingShiftHoursViewV1> Shifts,
    IReadOnlyList<ManufacturingShiftRecordViewV1> Records, bool HasMore)
{
    public const int MaximumRecords = 500;
}

public sealed partial class ManufacturingCommandService
{
    /// <summary><c>GET /shift-records</c>: one work center's facts of one business day by shift, under the order read's grant.</summary>
    public async Task<ManufacturingApiResult<ManufacturingShiftRecordsViewV1>> ReadShiftRecordsAsync(Guid workCenterId, string? day,
        CancellationToken cancellationToken)
    {
        if (!HasContext()) return Denied<ManufacturingShiftRecordsViewV1>();
        if (workCenterId == Guid.Empty) return Invalid<ManufacturingShiftRecordsViewV1>("workCenterId");
        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var wanted) || wanted.Year is < 2000 or > 2999) return Invalid<ManufacturingShiftRecordsViewV1>("day");
        if (shiftRecords is null) return new(ManufacturingApiStatus.Unavailable, null, false, null);
        var (calendar, zone, refusal) = await ReadDueDateCalendarAsync(companyContext.CompanyId, workCenterId, cancellationToken);
        if (refusal == ManufacturingDueDateSuggestionV1.WorkCenterNotFound) return new(ManufacturingApiStatus.NotFound, null, false, null);
        if (refusal is not null) return new(ManufacturingApiStatus.Unavailable, null, false, null);

        var facts = await shiftRecords.ReadShiftFactsAsync(workCenterId, wanted, Midnight(wanted, zone!), Midnight(wanted.AddDays(1), zone!),
            ManufacturingShiftRecordsViewV1.MaximumRecords + 1, cancellationToken);
        return new(ManufacturingApiStatus.Ok, new(workCenterId, wanted, calendar!.TimeZoneId,
            calendar.Holidays.Contains(wanted) ? [] : [.. calendar.Shifts.Where(shift => shift.Day == wanted.DayOfWeek).OrderBy(shift => shift.Start)
                .Select(shift => Hours(shift.Start, shift.End))],
            [.. facts.Take(ManufacturingShiftRecordsViewV1.MaximumRecords).Select(fact => new ManufacturingShiftRecordViewV1(fact.FactId, fact.Kind,
                fact.OrderId, fact.ParentRollId, Text(fact.Kg), Text(fact.ReversedKg), fact.OutputClass?.ToString(), fact.PieceCount,
                fact.OccurredAtUtc, fact.RecordedAtUtc, fact.Shift is null ? "Unknown" : fact.Shift.Start is null ? "OutsideShift" : "Shift",
                fact.Shift is { Start: { } start, End: { } end } ? Hours(start, end) : null))],
            facts.Count > ManufacturingShiftRecordsViewV1.MaximumRecords), false, null);
    }

    private static DateTimeOffset Midnight(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        // A zone that skips midnight starts the day at the first minute that exists.
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }

    private static ManufacturingShiftHoursViewV1 Hours(TimeOnly start, TimeOnly end) =>
        new(start.ToString("HH:mm", CultureInfo.InvariantCulture), end.ToString("HH:mm", CultureInfo.InvariantCulture));
}
