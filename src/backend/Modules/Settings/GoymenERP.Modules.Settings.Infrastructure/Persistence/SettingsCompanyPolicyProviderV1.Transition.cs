using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M3: the write guard's read of the group switches. No row is <see cref="TransitionGroupStateV1.NotRecorded"/>
/// (open, the behaviour before the switches existed); a stored row without its boolean is <c>settings_profile_invalid</c>.
/// </summary>
public sealed partial class SettingsCompanyPolicyProviderV1 : ISettingsTransitionGroupProviderV1
{
    public async Task<SettingsTransitionGroupsV1> GetGroupsAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        var groups = new List<SettingsTransitionGroupStateV1>(TransitionGroupsV1.All.Count);
        foreach (var group in TransitionGroupsV1.All)
        {
            var row = await LatestAsync(companyId, TransitionGroupsV1.Key(group)!, cancellationToken);
            if (row is null)
            {
                groups.Add(new SettingsTransitionGroupStateV1(group, TransitionGroupStateV1.NotRecorded, 0));
                continue;
            }

            if (row.BooleanValue is not { } active || row.WholeNumberValue is not null || row.VatApplies is not null
                || row.VatPercent is not null || row.ExemptionCode is not null || row.WithholdingApplies is not null
                || row.WithholdingPercent is not null || row.WithholdingCode is not null)
                throw new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.ProfileInvalid);
            groups.Add(new SettingsTransitionGroupStateV1(group,
                active ? TransitionGroupStateV1.Active : TransitionGroupStateV1.Stopped, row.Version));
        }

        return new SettingsTransitionGroupsV1(companyId, groups);
    }
}
