using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

internal sealed partial class SettingsCompanyPolicyAdministration : ISettingsWeighingToleranceAdministrationV1
{
    private static readonly IReadOnlyDictionary<string, (KeySpec Spec, decimal? DecidedDefault)> WeighingTolerances =
        SettingsWeighingToleranceLimitsV1.Percents.ToDictionary(percent => percent.Name, percent => (new KeySpec(percent.Key,
            SettingsSalesPolicyPermissionManifestV1.DeliveryToleranceManage, $"settings.weighing-tolerance-{percent.Name}.record.v1",
            $"settings.weighing-tolerance-{percent.Name}.recorded.v1", "Settings.WeighingTolerance", "Kantar toleransı oranı sürümü kaydedildi"),
            percent.DecidedDefault), StringComparer.Ordinal);

    public async Task<WeighingTolerancesViewV1> GetWeighingTolerancesAsync(CancellationToken cancellationToken = default)
    {
        Guid? company = null;
        var percents = new List<WeighingToleranceViewV1>(WeighingTolerances.Count);
        foreach (var (name, _, _) in SettingsWeighingToleranceLimitsV1.Percents)
        {
            var (spec, decidedDefault) = WeighingTolerances[name];
            var (current, rows) = await ReadHistoryAsync(spec, cancellationToken);
            if (company is { } known && known != current)
                throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            company = current;
            var inForce = rows.Length == 0 ? decidedDefault : CompanyPolicyRowValues.WeighingPercent(rows[0], name);
            percents.Add(new(name, inForce is { } value ? TaxMasterCalculatorV1.Format(value) : null,
                Text(rows.FirstOrDefault()?.Version ?? 0),
                rows.Select(row => new WeighingToleranceVersionViewV1(Text(row.Version),
                    TaxMasterCalculatorV1.Format(CompanyPolicyRowValues.WeighingPercent(row, name)), row.RecordedBy, row.RecordedAtUtc, row.Reason)).ToArray()));
        }

        return new(company!.Value, percents);
    }

    public Task<CompanyPolicyCommandResultV1> RecordWeighingToleranceAsync(string name, RecordWeighingToleranceRequestV1 request,
        SettingsCommandMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (auditWriter is null) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProviderUnavailable);
        if (name is null || !WeighingTolerances.TryGetValue(name, out var entry))
            throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.RequestInvalid);
        var mayBeZero = SettingsWeighingToleranceLimitsV1.MayBeZero(name);
        var isBand = SettingsWeighingToleranceLimitsV1.IsBand(name);
        return !TaxMasterCalculatorV1.TryParsePercent(request.Percent, allowZero: mayBeZero, out var percent)
            ? RecordAsync(entry.Spec, request.ExpectedVersion, request.Reason, metadata,
                Answers.Invalid(mayBeZero ? "Oran 0 ile 100 arasında, en çok 4 ondalıklı olmalıdır."
                    : "Oran 0'dan büyük, en çok 100 ve en çok 4 ondalıklı olmalıdır."), null, cancellationToken)
            : RecordAsync(entry.Spec, request.ExpectedVersion, request.Reason, metadata, null,
                new Change(new { Percent = percent },
                    row => (row is null ? entry.DecidedDefault : CompanyPolicyRowValues.WeighingPercent(row, name)) == percent,
                    isBand ? token => CheckBandsRiseAsync(name, percent, token) : null,
                    row => row.PercentValue = percent,
                    row => new { Name = name, Percent = percent,
                        PreviousPercent = row is null ? entry.DecidedDefault : CompanyPolicyRowValues.WeighingPercent(row, name) }), cancellationToken);
    }

    private async Task<CompanyPolicyCommandAnswerV1?> CheckBandsRiseAsync(string name, decimal percent, CancellationToken cancellationToken)
    {
        async Task<decimal?> InForceAsync(string band)
        {
            if (band == name) return percent;
            var (spec, decidedDefault) = WeighingTolerances[band];
            var row = await ReadAsync(() => CompanyPolicyReads.LatestAsync(database, spec.Key, cancellationToken));
            return row is null ? decidedDefault : CompanyPolicyRowValues.WeighingPercent(row, band);
        }

        // Bands are recorded one by one, so only those already recorded are compared.
        decimal[] recorded = [.. new[] { await InForceAsync(SettingsWeighingToleranceLimitsV1.BandWarning),
            await InForceAsync(SettingsWeighingToleranceLimitsV1.BandApproval),
            await InForceAsync(SettingsWeighingToleranceLimitsV1.BandBlock) }.OfType<decimal>()];
        return recorded.Zip(recorded.Skip(1)).All(pair => pair.First < pair.Second)
            ? null
            : Answers.Problem(422, CompanyPolicyProblemCodesV1.WeighingBandsNotRising, "Bant oranları sıralı değil.",
                "Uyarı oranı onay oranından, onay oranı da blok oranından küçük olmalıdır.");
    }
}
