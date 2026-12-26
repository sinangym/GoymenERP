using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

public sealed partial class SettingsCompanyPolicyProviderV1 : ISettingsWeighingToleranceProviderV1
{
    /// <summary>No row is the decided rate (version 0) or an empty band, not a store-failure fallback: an unreadable store throws.</summary>
    public async Task<SettingsWeighingTolerancesV1> GetWeighingTolerancesAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var actor = _currentUser.UserId;
        var values = new Dictionary<string, decimal?>(StringComparer.Ordinal);
        foreach (var (name, key, decidedDefault) in SettingsWeighingToleranceLimitsV1.Percents)
        {
            var row = await LatestAsync(companyId, key, cancellationToken);
            values[name] = row is null ? decidedDefault : CompanyPolicyRowValues.WeighingPercent(row, name);
        }

        RequireAccess(companyId, cancellationToken);
        if (actor != _currentUser.UserId) throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
        return new(companyId, values[SettingsWeighingToleranceLimitsV1.ExcessApproval]!.Value,
            values[SettingsWeighingToleranceLimitsV1.ShortfallApproval]!.Value,
            values[SettingsWeighingToleranceLimitsV1.BandWarning], values[SettingsWeighingToleranceLimitsV1.BandApproval],
            values[SettingsWeighingToleranceLimitsV1.BandBlock],
            values[SettingsWeighingToleranceLimitsV1.ResidueApproval]!.Value);
    }
}
