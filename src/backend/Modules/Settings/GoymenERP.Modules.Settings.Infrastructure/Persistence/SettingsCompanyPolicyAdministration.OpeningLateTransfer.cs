using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// kural + YOL-D152 (ASSUMPTION-GECDEVIR-1): the late opening transfer's last day as a versioned company policy. The same
/// K3 path as the opening period it belongs to and on its existing authority
/// (<see cref="SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage"/>; no new permission name): the
/// permission company-wide, measured first and fresh before every save; a mandatory reason; one Idempotency-Key; the expected
/// version as decimal text; one audit event per real change, written by the audit owner in the same transaction; insert-only.
/// No record is the decided default (15 January 2027) as version "0". Finance pins the last day in force on each
/// late-day proposal (FNS-D310), so a change here never touches a decision already proposed.
/// </summary>
internal sealed partial class SettingsCompanyPolicyAdministration : ISettingsFinanceOpeningLateTransferAdministrationV1
{
    private static readonly KeySpec FinanceOpeningLateTransferLastDay = new(CompanyPolicyKeysV1.FinanceOpeningLateTransferLastDay,
        SettingsCompanyPolicyPermissionManifestV1.FinanceOpeningPeriodManage, "settings.finance-opening-late-transfer-last-day.record.v1",
        "settings.finance-opening-late-transfer-last-day.recorded.v1", "Settings.FinanceOpeningLateTransferLastDay",
        "Geç devir son günü sürümü kaydedildi; gerekçe kayıt içeriğindedir");

    public async Task<FinanceOpeningLateTransferLastDayViewV1> GetFinanceOpeningLateTransferLastDayAsync(
        CancellationToken cancellationToken = default)
    {
        var (company, rows) = await ReadHistoryAsync(FinanceOpeningLateTransferLastDay, cancellationToken);
        var versions = rows.Select(row => new FinanceOpeningLateTransferLastDayVersionViewV1(Text(row.Version),
            CompanyPolicyRowValues.LateTransferLastDay(row)
                ?? throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid),
            row.RecordedBy, row.RecordedAtUtc, row.Reason)).ToArray();
        var decided = SettingsFinanceOpeningLateTransferDefaultsV1.DecidedDefaultLastDay;
        return new(company, versions.FirstOrDefault()?.LastDay ?? decided, decided, Text(rows.FirstOrDefault()?.Version ?? 0),
            versions);
    }

    public Task<CompanyPolicyCommandResultV1> RecordFinanceOpeningLateTransferLastDayAsync(
        RecordFinanceOpeningLateTransferLastDayRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        if (request.LastDay is not { } day || !SettingsFinanceOpeningLateTransferDefaultsV1.IsWithinBounds(day))
            return RecordAsync(FinanceOpeningLateTransferLastDay, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid("Geç devir son günü 01.01.2026 ile 31.12.2030 arasında bir gün olmalıdır."), null, cancellationToken);
        var stored = SettingsFinanceOpeningLateTransferDefaultsV1.ToStoredValue(day);
        var decided = SettingsFinanceOpeningLateTransferDefaultsV1.DecidedDefaultLastDay;
        return RecordAsync(FinanceOpeningLateTransferLastDay, request.ExpectedVersion, request.Reason, metadata, null,
            new Change(new { LastDay = day }, current => current is not null && current.WholeNumberValue == stored, null,
                row => row.WholeNumberValue = stored,
                current => new
                {
                    LastDay = day,
                    PreviousLastDay = current is null ? decided : CompanyPolicyRowValues.LateTransferLastDay(current),
                }), cancellationToken);
    }
}
