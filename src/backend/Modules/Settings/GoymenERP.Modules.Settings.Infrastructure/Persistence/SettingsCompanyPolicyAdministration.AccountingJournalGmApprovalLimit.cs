using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// FNS-D136 (S26.1=a, S26.2=a): the company's accounting journal General Manager approval limit in TL, recorded as insert-only
/// versions under <see cref="SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage"/> (registered, granted to no role).
/// No version means "no limit": every journal in scope needs the General Manager. Nothing is seeded or defaulted.
/// </summary>
internal sealed partial class SettingsCompanyPolicyAdministration : ISettingsAccountingJournalGmApprovalLimitAdministrationV1
{
    private static readonly KeySpec AccountingJournalGmApprovalLimit = new(
        CompanyPolicyKeysV1.AccountingJournalGmApprovalLimit,
        SettingsAccountingJournalGmApprovalLimitPermissionsV1.Manage,
        "settings.accounting-journal-gm-approval-limit.record.v1",
        "settings.accounting-journal-gm-approval-limit.recorded.v1",
        "Settings.AccountingJournalGmApprovalLimit",
        "Muhasebe fişi GM onay limiti sürümü kaydedildi; gerekçe kayıt içeriğindedir");

    public async Task<AccountingJournalGmApprovalLimitViewV1> GetAccountingJournalGmApprovalLimitAsync(
        CancellationToken cancellationToken = default)
    {
        var (companyId, rows) = await ReadHistoryAsync(AccountingJournalGmApprovalLimit, cancellationToken);
        var versions = rows.Select(row => new AccountingJournalGmApprovalLimitVersionViewV1(Text(row.Version),
            SettingsAccountingJournalGmApprovalRuleV1.Format(JournalGmApprovalLimit(row)), row.RecordedBy, row.RecordedAtUtc,
            row.Reason)).ToArray();
        return new AccountingJournalGmApprovalLimitViewV1(companyId, versions.FirstOrDefault()?.LimitTl,
            Text(rows.FirstOrDefault()?.Version ?? 0), versions);
    }

    public async Task<CompanyPolicyCommandResultV1> RecordAccountingJournalGmApprovalLimitAsync(
        RecordAccountingJournalGmApprovalLimitRequestV1 request, SettingsCommandMetadataV1 metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        try
        {
            if (!SettingsAccountingJournalGmApprovalRuleV1.TryParseLimit(request.LimitTl, out var limit))
                return await RecordAsync(AccountingJournalGmApprovalLimit, request.ExpectedVersion, request.Reason, metadata,
                    Answers.Invalid("Muhasebe fişi GM onay limiti 0 veya pozitif, en çok 2 ondalıklı TL tutarı olmalıdır."), null,
                    cancellationToken);
            return await RecordAsync(AccountingJournalGmApprovalLimit, request.ExpectedVersion, request.Reason, metadata, null,
                new Change(new { LimitTl = limit }, current => current is not null && JournalGmApprovalLimit(current) == limit,
                    null, row => row.AmountValue = limit,
                    current => new
                    {
                        LimitTl = limit,
                        PreviousLimitTl = current is null ? (decimal?)null : JournalGmApprovalLimit(current),
                    }), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not UnauthorizedAccessException
            and not SettingsPrerequisiteException)
        { throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable); }
        finally { auditWriter.DiscardPending(); database.ChangeTracker.Clear(); }
    }

    /// <summary>A stored row of another shape is <c>settings_profile_invalid</c>, never read as a limit.</summary>
    private static decimal JournalGmApprovalLimit(CompanyPolicyVersionRow row) =>
        row.AmountValue is { } limit && SettingsAccountingJournalGmApprovalRuleV1.IsValidLimit(limit)
            && row.PercentValue is null && row.BooleanValue is null && row.WholeNumberValue is null && row.VatApplies is null
            && row.VatPercent is null && row.ExemptionCode is null && row.WithholdingApplies is null
            && row.WithholdingPercent is null && row.WithholdingCode is null
        ? limit : throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
}
