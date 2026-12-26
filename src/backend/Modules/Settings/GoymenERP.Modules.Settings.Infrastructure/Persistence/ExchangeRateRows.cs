using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// DEC-FIN-010 rate record: one calendar day of one company (the edit fence of its records). Created with the day's first
/// record; its version moves with every appended record.
/// </summary>
internal sealed class ExchangeRateDayRow
{
    public Guid CompanyId { get; set; }
    public DateOnly Date { get; set; }
    public long Version { get; set; }
    public long LastRecordVersion { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public string UpdatedBy { get; set; } = string.Empty;
}

/// <summary>
/// One immutable, append-only record of a day (KUR_GUNU, SAT-D169…D171): an official bulletin answer (Published / NoBulletin /
/// Unverified), a manual rate correction (Manual, Published, with a reason) or an official half-day answer (FullDay / HalfDay /
/// Undetermined). The day's current answer of a kind is its record with the highest version; nothing is ever overwritten.
/// </summary>
internal sealed class ExchangeRateRecordRow
{
    public Guid CompanyId { get; set; }
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public long RecordVersion { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Provenance { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? SourceReference { get; set; }
}

/// <summary>One currency's forex selling rate (per one unit, in TRY) carried by a bulletin or manual record.</summary>
internal sealed class ExchangeRateRecordRateRow
{
    public Guid CompanyId { get; set; }
    public Guid RecordId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal SellingRate { get; set; }
}

/// <summary>The rows of a day range, and their reading as the calculator's contract (<see cref="RateDayExchangeRate"/>).</summary>
internal sealed record ExchangeRateRows(
    IReadOnlyList<ExchangeRateDayRow> Days,
    IReadOnlyList<ExchangeRateRecordRow> Records,
    IReadOnlyList<ExchangeRateRecordRateRow> Rates,
    IReadOnlyList<ExchangeRateApprovalRow> Approvals,
    IReadOnlyList<ExchangeRateHalfDayApprovalRow> HalfDayApprovals)
{
    /// <summary>The days that carry a manual rate or half-day mark nobody decided yet (their complete records), for the approval notices.</summary>
    public static async Task<IReadOnlyList<(DateOnly Date, ExchangeRateRows Rows)>> ReadUndecidedDaysAsync(SettingsDbContext database,
        CancellationToken cancellationToken)
    {
        var dates = await database.ExchangeRateRecords.AsNoTracking()
            .Where(record => record.Provenance == ExchangeRateProvenancesV1.Manual
                && !database.ExchangeRateApprovals.Any(approval => approval.RecordId == record.Id)
                && !database.ExchangeRateHalfDayApprovals.Any(approval => approval.RecordId == record.Id))
            .Select(record => record.Date).Distinct().OrderBy(date => date).ToListAsync(cancellationToken);
        var result = new List<(DateOnly, ExchangeRateRows)>(dates.Count);
        foreach (var date in dates)
        {
            var rows = await ReadAsync(database, date, date, track: false, cancellationToken);
            if (rows.Waiting(date).Count > 0)
            {
                result.Add((date, rows));
            }
        }

        return result;
    }

    public static async Task<ExchangeRateRows> ReadAsync(SettingsDbContext database, DateOnly from, DateOnly to, bool track,
        CancellationToken cancellationToken)
    {
        IQueryable<T> Query<T>(DbSet<T> set) where T : class => track ? set : set.AsNoTracking();
        var days = await Query(database.ExchangeRateDays)
            .Where(day => day.Date >= from && day.Date <= to)
            .ToListAsync(cancellationToken);
        var records = await Query(database.ExchangeRateRecords)
            .Where(record => record.Date >= from && record.Date <= to)
            .ToListAsync(cancellationToken);
        var ids = records.Select(record => record.Id).ToArray();
        var rates = ids.Length == 0
            ? []
            : await Query(database.ExchangeRateRecordRates)
                .Where(rate => ids.Contains(rate.RecordId))
                .ToListAsync(cancellationToken);
        var approvals = await Query(database.ExchangeRateApprovals)
            .Where(approval => approval.Date >= from && approval.Date <= to)
            .ToListAsync(cancellationToken);
        var halfDayApprovals = await Query(database.ExchangeRateHalfDayApprovals)
            .Where(approval => approval.Date >= from && approval.Date <= to)
            .ToListAsync(cancellationToken);
        return new ExchangeRateRows(days, records, rates, approvals, halfDayApprovals);
    }

    /// <summary>What waits for a second approval on the day: usable manual rates by currency and the half-day mark (null currency).</summary>
    public IReadOnlyList<(string? CurrencyCode, ExchangeRateRecordRow Record)> Waiting(DateOnly date)
    {
        var waiting = new List<(string?, ExchangeRateRecordRow)>();
        if (BulletinState(date) == ExchangeRateBulletinStatesV1.Published)
        {
            waiting.AddRange(PendingManualRates(date).Select(entry => ((string?)entry.Key, entry.Value.Record)));
        }

        if (PendingHalfDayMark(date) is { } mark)
        {
            waiting.Add((null, mark));
        }

        return waiting;
    }

    public static Task<bool> AnyOfficialPublishedAfterAsync(SettingsDbContext database, DateOnly date,
        CancellationToken cancellationToken) =>
        database.ExchangeRateRecords.AsNoTracking().AnyAsync(record => record.Date > date
            && record.Kind == ExchangeRateRecordKindsV1.Bulletin && record.Provenance == ExchangeRateProvenancesV1.Official
            && record.State == ExchangeRateBulletinStatesV1.Published, cancellationToken);

    public static Task<bool> AnyBeforeAsync(SettingsDbContext database, DateOnly date, CancellationToken cancellationToken) =>
        database.ExchangeRateRecords.AsNoTracking().AnyAsync(record => record.Date < date, cancellationToken);

    /// <summary>The day's current record of a kind and provenance (highest record version), or null.</summary>
    public ExchangeRateRecordRow? Current(DateOnly date, string kind, string provenance) => Records
        .Where(record => record.Date == date && record.Kind == kind && record.Provenance == provenance)
        .MaxBy(record => record.RecordVersion);

    public IReadOnlyList<ExchangeRateRecordRateRow> RatesOf(Guid recordId) =>
        Rates.Where(rate => rate.RecordId == recordId).OrderBy(rate => rate.CurrencyCode, StringComparer.Ordinal).ToArray();

    public ExchangeRateApprovalRow? ApprovalOf(Guid recordId) =>
        Approvals.SingleOrDefault(approval => approval.RecordId == recordId);

    /// <summary>
    /// The manual rate IN USE per currency on the day: the latest APPROVED one. This is the only place that decides which manual rate a
    /// reader gets; an undecided, superseded or rejected manual rate is never returned, so the previously approved rate — or the
    /// official one — stays in use until the new rate has its independent approval.
    /// </summary>
    public IReadOnlyDictionary<string, (ExchangeRateRecordRow Record, decimal Rate)> ManualRates(DateOnly date) =>
        LatestManual(date, record => ApprovalOf(record.Id)?.Decision == ExchangeRateApprovalStatesV1.Approved);

    /// <summary>The latest manual rate ENTERED per currency on the day, whatever its approval; never a rate to use.</summary>
    public IReadOnlyDictionary<string, (ExchangeRateRecordRow Record, decimal Rate)> LatestManualEntries(DateOnly date) =>
        LatestManual(date, _ => true);

    /// <summary>The latest manual entries of the day nobody has decided yet.</summary>
    public IReadOnlyDictionary<string, (ExchangeRateRecordRow Record, decimal Rate)> PendingManualRates(DateOnly date) =>
        LatestManualEntries(date).Where(entry => ApprovalOf(entry.Value.Record.Id) is null)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

    /// <summary>Everybody who ever entered or changed the day's manual rate of the currency.</summary>
    public IReadOnlyList<string> Changers(DateOnly date, string currencyCode) => ManualRecords(date)
        .Where(record => RatesOf(record.Id).Any(rate => rate.CurrencyCode == currencyCode))
        .Select(record => record.RecordedBy)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    /// <summary>Everybody who ever marked the day by hand.</summary>
    public IReadOnlyList<string> HalfDayMarkers(DateOnly date) => ManualMarks(date).Select(record => record.RecordedBy)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public ExchangeRateHalfDayApprovalRow? HalfDayApprovalOf(Guid recordId) =>
        HalfDayApprovals.SingleOrDefault(approval => approval.RecordId == recordId);

    /// <summary>FNS-D283: the day's latest manual mark while nobody decided it and the official source has not determined the day.</summary>
    public ExchangeRateRecordRow? PendingHalfDayMark(DateOnly date) =>
        !ExchangeRateHalfDayStatesV1.IsDefinite(Current(date, ExchangeRateRecordKindsV1.HalfDay, ExchangeRateProvenancesV1.Official)?.State)
        && Current(date, ExchangeRateRecordKindsV1.HalfDay, ExchangeRateProvenancesV1.Manual) is { } mark
        && HalfDayApprovalOf(mark.Id) is null ? mark : null;

    /// <summary>The latest APPROVED manual mark: in use only while no newer mark waits.</summary>
    public ExchangeRateRecordRow? ApprovedHalfDayMark(DateOnly date) => ManualMarks(date)
        .Where(record => HalfDayApprovalOf(record.Id)?.Decision == ExchangeRateApprovalStatesV1.Approved)
        .MaxBy(record => record.RecordVersion);

    private IEnumerable<ExchangeRateRecordRow> ManualMarks(DateOnly date) => Records.Where(record => record.Date == date
        && record.Kind == ExchangeRateRecordKindsV1.HalfDay && record.Provenance == ExchangeRateProvenancesV1.Manual);

    /// <summary>Null for a record that needs no approval (official answers).</summary>
    public string? ApprovalState(ExchangeRateRecordRow record)
    {
        if (record.Provenance != ExchangeRateProvenancesV1.Manual)
        {
            return null;
        }

        if (record.Kind == ExchangeRateRecordKindsV1.HalfDay)
        {
            return HalfDayApprovalOf(record.Id)?.Decision ?? (PendingHalfDayMark(record.Date)?.Id == record.Id
                ? ExchangeRateApprovalStatesV1.Pending
                : ExchangeRateApprovalStatesV1.Superseded);
        }

        return ApprovalOf(record.Id)?.Decision
            ?? (LatestManualEntries(record.Date).Values.Any(entry => entry.Record.Id == record.Id)
                ? ExchangeRateApprovalStatesV1.Pending
                : ExchangeRateApprovalStatesV1.Superseded);
    }

    private IEnumerable<ExchangeRateRecordRow> ManualRecords(DateOnly date) => Records
        .Where(record => record.Date == date && record.Kind == ExchangeRateRecordKindsV1.Bulletin
                         && record.Provenance == ExchangeRateProvenancesV1.Manual);

    /// <summary>
    /// Each manual record carries one currency; a later record of the same currency supersedes the earlier one, other currencies keep
    /// theirs.
    /// </summary>
    private Dictionary<string, (ExchangeRateRecordRow Record, decimal Rate)> LatestManual(DateOnly date,
        Func<ExchangeRateRecordRow, bool> include)
    {
        var result = new Dictionary<string, (ExchangeRateRecordRow, decimal)>(StringComparer.Ordinal);
        foreach (var record in ManualRecords(date).Where(include).OrderBy(record => record.RecordVersion))
        {
            foreach (var rate in RatesOf(record.Id))
            {
                result[rate.CurrencyCode] = (record, rate.SellingRate);
            }
        }

        return result;
    }

    public string BulletinState(DateOnly date) =>
        Current(date, ExchangeRateRecordKindsV1.Bulletin, ExchangeRateProvenancesV1.Official)?.State
        ?? ExchangeRateBulletinStatesV1.NotRecorded;

    /// <summary>
    /// SAT-D171/D198: the day's half-day answer — the official answer when it is definite (a manual mark never overrides it),
    /// otherwise the latest approved manual mark, otherwise undetermined. FNS-D283: while a newer mark waits for its independent
    /// second approval the day is undetermined; the earlier mark is not used either, unless both say the same: that answer already has its
    /// independent approval, so entering it again takes nothing away.
    /// </summary>
    public string HalfDayState(DateOnly date) => HalfDayAnswer(date).State;

    /// <summary><see cref="ExchangeRateProvenancesV1.Official"/>, <see cref="ExchangeRateProvenancesV1.Manual"/> or null (no record).</summary>
    public string? HalfDayProvenance(DateOnly date) => HalfDayAnswer(date).Record?.Provenance;

    public (string State, ExchangeRateRecordRow? Record) HalfDayAnswer(DateOnly date)
    {
        var official = Current(date, ExchangeRateRecordKindsV1.HalfDay, ExchangeRateProvenancesV1.Official);
        if (ExchangeRateHalfDayStatesV1.IsDefinite(official?.State))
        {
            return (official!.State, official);
        }

        var approved = ApprovedHalfDayMark(date);
        var manual = PendingHalfDayMark(date) is { } waiting && waiting.State != approved?.State ? null : approved;
        return manual is not null ? (manual.State, manual) : (ExchangeRateHalfDayStatesV1.Undetermined, official);
    }

    /// <summary>The calculator's day records: the official answer of every recorded day and, next to it, the manual rates.</summary>
    public IReadOnlyList<ExchangeRateBulletinDay> BulletinDays()
    {
        var result = new List<ExchangeRateBulletinDay>();
        foreach (var date in Records.Select(record => record.Date).Distinct())
        {
            var official = Current(date, ExchangeRateRecordKindsV1.Bulletin, ExchangeRateProvenancesV1.Official);
            switch (official?.State)
            {
                case ExchangeRateBulletinStatesV1.Published:
                    result.Add(ExchangeRateBulletinDay.Published(date, ExchangeRateBulletinSource.Tcmb,
                        RatesOf(official.Id).Select(Rate)));
                    break;
                case ExchangeRateBulletinStatesV1.NoBulletin:
                    result.Add(ExchangeRateBulletinDay.ConfirmedNoBulletin(date, ExchangeRateBulletinSource.Tcmb));
                    break;
                case ExchangeRateBulletinStatesV1.Unverified:
                case ExchangeRateBulletinStatesV1.NotFound:
                    // A single 404 is not a definite "no bulletin": the walk stops exactly as on an unverified day.
                    result.Add(ExchangeRateBulletinDay.Unconfirmed(date, ExchangeRateBulletinSource.Tcmb));
                    break;
            }

            var manual = ManualRates(date);
            if (manual.Count > 0)
            {
                var latest = manual.Values.MaxBy(entry => entry.Record.RecordVersion).Record;
                result.Add(ExchangeRateBulletinDay.ManualPublished(date, ExchangeRateBulletinSource.Tcmb,
                    manual.Select(entry => ExchangeRate.Of(ExchangeRateCurrencyIdentitiesV1.ForIsoCode(entry.Key),
                        SettingsCurrencyIdentitiesV1.TurkishLira, entry.Value.Rate)),
                    new ExchangeRateManualEntry(latest.RecordedBy, latest.Reason ?? string.Empty)));
            }
        }

        return result;
    }

    public IReadOnlyList<ExchangeRateHalfDayMark> HalfDayMarks() => Records
        .Where(record => record.Kind == ExchangeRateRecordKindsV1.HalfDay)
        .Select(record => record.Date)
        .Distinct()
        .Select(date => new ExchangeRateHalfDayMark(date, HalfDayStatus(HalfDayState(date))))
        .ToArray();

    public static ExchangeRateHalfDayStatus HalfDayStatus(string state) => state switch
    {
        ExchangeRateHalfDayStatesV1.FullDay => ExchangeRateHalfDayStatus.FullDay,
        ExchangeRateHalfDayStatesV1.HalfDay => ExchangeRateHalfDayStatus.HalfDay,
        _ => ExchangeRateHalfDayStatus.Undetermined,
    };

    private static ExchangeRate Rate(ExchangeRateRecordRateRow row) => ExchangeRate.Of(
        ExchangeRateCurrencyIdentitiesV1.ForIsoCode(row.CurrencyCode), SettingsCurrencyIdentitiesV1.TurkishLira, row.SellingRate);
}
