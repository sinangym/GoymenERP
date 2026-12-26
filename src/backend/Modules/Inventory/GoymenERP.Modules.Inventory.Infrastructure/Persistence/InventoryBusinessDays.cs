namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Days as the company counts them (Europe/Istanbul).</summary>
internal static class InventoryBusinessDays
{
    private const string TimeZoneId = "Europe/Istanbul";

    internal static DateOnly DayOf(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone()).DateTime);

    /// <summary>The first instant that no longer belongs to the day.</summary>
    internal static DateTimeOffset EndOf(DateOnly day)
    {
        var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone().GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static TimeZoneInfo Zone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
}
