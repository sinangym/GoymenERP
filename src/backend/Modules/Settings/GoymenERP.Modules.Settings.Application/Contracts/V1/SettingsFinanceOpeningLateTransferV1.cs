namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>
/// kural + YOL-D152: the last day a late ("ek") opening batch of open items or cheques/notes may be
/// approved, a company value of Settings. No record is the decided start value as version 0 (YOL-D152: 15 January 2027,
/// inclusive, compared by the batch approval's Europe/Istanbul day); the value is Settings' and never written in Finance's
/// logic. ASSUMPTION-GECDEVIR-1: the company may record a new last day as a versioned company policy
/// (<see cref="CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay"/>) under the existing
/// <see cref="SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage"/> authority, with a reason, an expected
/// version, an Idempotency-Key and one audit event; the latest recorded version answers, no record is the decided default.
/// Finance pins the last day and version in force on each late-day proposal (FNS-D310): a later change applies to
/// lines not recorded yet and to new proposals, never to a decision already proposed.
/// </summary>
public static class SettingsFinanceOpeningLateTransferDefaultsV1
{
    /// <summary>YOL-D152: the decided start value (the Settings default, version 0).</summary>
    public static DateOnly DecidedDefaultLastDay { get; } = new(2027, 1, 15);

    /// <summary>Input bound only (ASSUMPTION-GECDEVIR-1): the earliest last day the command accepts.</summary>
    public static DateOnly MinimumLastDay { get; } = new(2026, 1, 1);

    /// <summary>Input bound only (ASSUMPTION-GECDEVIR-1): the latest last day the command accepts.</summary>
    public static DateOnly MaximumLastDay { get; } = new(2030, 12, 31);

    /// <summary>The stored form: the day as the whole number yyyyMMdd in <c>WholeNumberValue</c> (20270115).</summary>
    public static int ToStoredValue(DateOnly day) => day.Year * 10000 + day.Month * 100 + day.Day;

    /// <summary>The stored yyyyMMdd number back as a day within the input bounds; <c>false</c> for any other number.</summary>
    public static bool TryFromStoredValue(int value, out DateOnly day)
    {
        day = default;
        var year = value / 10000;
        var month = value / 100 % 100;
        var dayOfMonth = value % 100;
        if (value <= 0 || year is < 1 or > 9999 || month is < 1 or > 12 || dayOfMonth < 1
            || dayOfMonth > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        day = new DateOnly(year, month, dayOfMonth);
        return IsWithinBounds(day);
    }

    public static bool IsWithinBounds(DateOnly day) => day >= MinimumLastDay && day <= MaximumLastDay;
}

/// <summary>ASSUMPTION-GECDEVIR-1: a new last day (ISO date, inclusive) with the expected version and a reason.</summary>
public sealed record RecordFinanceOpeningLateTransferLastDayRequestV1(string? ExpectedVersion, DateOnly? LastDay, string? Reason);

public sealed record FinanceOpeningLateTransferLastDayVersionViewV1(
    string Version,
    DateOnly LastDay,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string Reason);

/// <summary><see cref="Version"/> is "0" with no history while the decided default answers.</summary>
public sealed record FinanceOpeningLateTransferLastDayViewV1(
    Guid CompanyId,
    DateOnly LastDay,
    DateOnly DecidedDefaultLastDay,
    string Version,
    IReadOnlyList<FinanceOpeningLateTransferLastDayVersionViewV1> Versions);

/// <summary>
/// ASSUMPTION-GECDEVIR-1: the K3 administration of the late-transfer last day. A change never touches a late-day decision
/// already proposed: it keeps the last day pinned at its proposal (FNS-D310).
/// </summary>
public interface ISettingsFinanceOpeningLateTransferAdministrationV1
{
    Task<FinanceOpeningLateTransferLastDayViewV1> GetFinanceOpeningLateTransferLastDayAsync(
        CancellationToken cancellationToken = default);

    Task<CompanyPolicyCommandResultV1> RecordFinanceOpeningLateTransferLastDayAsync(
        RecordFinanceOpeningLateTransferLastDayRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default);
}

/// <param name="CompanyId">The server-resolved company.</param>
/// <param name="LastDay">The last day (inclusive).</param>
/// <param name="Version">0 while the decided default answers; otherwise the recorded version in force.</param>
public sealed record SettingsFinanceOpeningLateTransferDeadlineV1(Guid CompanyId, DateOnly LastDay, long Version);

public interface ISettingsFinanceOpeningLateTransferDeadlineProviderV1
{
    /// <summary>
    /// Fails with <see cref="SettingsPrerequisiteException"/> (<c>settings_access_denied</c>); never answers another company.
    /// </summary>
    Task<SettingsFinanceOpeningLateTransferDeadlineV1> GetOpeningLateTransferDeadlineAsync(Guid companyId,
        CancellationToken cancellationToken = default);
}
