using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-15 3b-1 (Sinan kararı, 20 Aralık 2026, KARARLAR.md eki ~19.42 UTC, S28.2 = a): records the employee advance policy —
/// currency, amount limit (a positive plain decimal, never rounded) and open days (≥ 1) — as one insert-only version under
/// <see cref="SettingsEmployeeAdvancePolicyPermissionsV1.Manage"/>. Nothing is seeded; no version means "missing".
/// </summary>
internal sealed partial class SettingsCompanyPolicyAdministration : ISettingsEmployeeAdvancePolicyAdministrationV1
{
    private static readonly KeySpec EmployeeAdvance = new(CompanyPolicyKeysV1.FinanceEmployeeAdvancePolicy,
        SettingsEmployeeAdvancePolicyPermissionsV1.Manage, "settings.employee-advance-policy.record.v1",
        "settings.employee-advance-policy.recorded.v1", "Settings.EmployeeAdvancePolicy", "Çalışan avansı ayarı sürümü kaydedildi");

    public async Task<EmployeeAdvancePolicyViewV1> GetEmployeeAdvancePolicyAsync(CancellationToken cancellationToken = default)
    {
        var (company, rows) = await ReadHistoryAsync(EmployeeAdvance, cancellationToken);
        if (rows.Any(row => !ValidAdvance(row))) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
        var current = rows.FirstOrDefault();
        return new(company, current?.CurrencyId, current?.AmountText, current?.WholeNumberValue, Text(current?.Version ?? 0),
            rows.Select(row => new EmployeeAdvancePolicyVersionViewV1(Text(row.Version), row.CurrencyId!.Value, row.AmountText!,
                row.WholeNumberValue!.Value, row.RecordedBy, row.RecordedAtUtc, row.Reason)).ToArray());
    }

    public Task<CompanyPolicyCommandResultV1> RecordEmployeeAdvancePolicyAsync(RecordEmployeeAdvancePolicyRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        if (request.CurrencyId is not { } currency || MoneyProfileAuthoringCatalogV1.Currencies.All(known => known.CurrencyId != currency))
            return RecordAsync(EmployeeAdvance, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid("Avans para birimi Ayarlar'daki para birimlerinden seçilmelidir."), null, cancellationToken);
        if (request.Limit is not { Length: > 0 and <= SettingsEmployeeAdvancePolicyLimitsV1.AmountMaximumLength } limitText
            || !FinancePolicyRulesV1.TryAmount(limitText, out var limit) || limit == "0")
            return RecordAsync(EmployeeAdvance, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid("Avans tutar limiti sıfırdan büyük, yuvarlanmamış bir ondalık sayı olmalıdır."), null, cancellationToken);
        if (request.OpenDays is not { } days || days < 1 || days > SettingsEmployeeAdvancePolicyLimitsV1.MaximumOpenDays)
            return RecordAsync(EmployeeAdvance, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid($"Avansın açık kalabileceği gün 1 ile {SettingsEmployeeAdvancePolicyLimitsV1.MaximumOpenDays} arasında tam gün olmalıdır."),
                null, cancellationToken);
        return RecordAsync(EmployeeAdvance, request.ExpectedVersion, request.Reason, metadata, null,
            new Change(new { CurrencyId = currency, Limit = limit, OpenDays = days },
                row => row is not null && row.CurrencyId == currency && row.AmountText == limit && row.WholeNumberValue == days, null,
                row =>
                {
                    row.CurrencyId = currency;
                    row.AmountText = limit;
                    row.WholeNumberValue = days;
                },
                row => new
                {
                    CurrencyId = currency, Limit = limit, OpenDays = days, PreviousCurrencyId = row?.CurrencyId,
                    PreviousLimit = row?.AmountText, PreviousOpenDays = row?.WholeNumberValue,
                }), cancellationToken);
    }

    internal static bool ValidAdvance(CompanyPolicyVersionRow row) =>
        row.CurrencyId is { } currency && currency != Guid.Empty && row.AmountText is { } amount
        && FinancePolicyRulesV1.TryAmount(amount, out var canonical) && canonical == amount && amount != "0"
        && row.WholeNumberValue is >= 1 && row.BooleanValue is null && row.PercentValue is null && row.VatApplies is null
        && row.WithholdingApplies is null;
}
