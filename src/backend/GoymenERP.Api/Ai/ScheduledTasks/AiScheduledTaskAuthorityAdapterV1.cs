using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Current-owner admission and AI-D54 metadata-only oversight. Does not impersonate a task owner,
/// select a model, or supply task limits/budgets. Settings and the native read owner still gate execution.</summary>
public sealed class AiScheduledTaskAuthorityAdapterV1(ICompanyContext company, ICurrentUser user,
    IOptions<AiRuntimeOptions> options, IErpAuthorityRevalidationService authority,
    IUserCompanyMembershipReadPortV1 memberships, IOptions<AiScheduledTaskApiOptions>? scheduledTasks = null) : IAiScheduledTaskAuthorityV1
{
    public async Task<AiScheduledTaskAuthorityV1> CheckAsync(Guid companyId, string actualActorId,
        string ownerActorId, AiScheduledTaskActionV1 action, CancellationToken cancellationToken = default)
    {
        var management = action == AiScheduledTaskActionV1.Oversee;
        var permission = management ? SettingsAiGatewayPermissionsV1.Manage : ErpPermissions.AiPanelUse;
        AiScheduledTaskAuthorityV1 Answer(AiScheduledTaskAuthorityOutcomeV1 outcome) =>
            new(outcome, outcome == AiScheduledTaskAuthorityOutcomeV1.Unavailable ? null : permission);
        AiScheduledTaskAuthorityOutcomeV1 Fresh()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (companyId == Guid.Empty || !user.IsAuthenticated || string.IsNullOrWhiteSpace(actualActorId)
                || user.UserId != actualActorId || !management && actualActorId != ownerActorId
                || !company.IsResolved || company.CompanyId != companyId || !user.CanAccessCompany(companyId))
                return AiScheduledTaskAuthorityOutcomeV1.Denied;
            return AiRuntimeOptionsReader.TryRead(options, out var runtime) && runtime!.Enabled
                && AiScheduledTaskApiOptions.IsEnabled(scheduledTasks)
                ? AiScheduledTaskAuthorityOutcomeV1.Allowed : AiScheduledTaskAuthorityOutcomeV1.Unavailable;
        }

        var fresh = Fresh();
        if (fresh != AiScheduledTaskAuthorityOutcomeV1.Allowed) return Answer(fresh);
        // No manager permission is inferred from the self-service AI permission.
        if (action is not (AiScheduledTaskActionV1.ManageOwn or AiScheduledTaskActionV1.ReadOwn
            or AiScheduledTaskActionV1.ExecuteCurrent or AiScheduledTaskActionV1.Oversee)) return Answer(AiScheduledTaskAuthorityOutcomeV1.Unavailable);
        if (!Guid.TryParse(actualActorId, out var actorId) || actorId == Guid.Empty)
            return Answer(AiScheduledTaskAuthorityOutcomeV1.Denied);

        async Task<AiScheduledTaskAuthorityOutcomeV1> ScopeAsync()
        {
            var before = Fresh();
            if (before != AiScheduledTaskAuthorityOutcomeV1.Allowed) return before;
            var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
            var after = Fresh();
            if (after != AiScheduledTaskAuthorityOutcomeV1.Allowed) return after;
            return scope is null ? AiScheduledTaskAuthorityOutcomeV1.Unavailable
                : scope.IsGranted && scope.IsCompanyWide ? AiScheduledTaskAuthorityOutcomeV1.Allowed
                : AiScheduledTaskAuthorityOutcomeV1.Denied;
        }
        async Task<AiScheduledTaskAuthorityOutcomeV1> MemberAsync()
        {
            var before = Fresh();
            if (before != AiScheduledTaskAuthorityOutcomeV1.Allowed) return before;
            var answer = await memberships.GetActiveCompaniesAsync(new(companyId, actualActorId, actorId, [companyId]), cancellationToken);
            var after = Fresh();
            if (after != AiScheduledTaskAuthorityOutcomeV1.Allowed) return after;
            if (answer is null || answer.ActiveCompanyIds is null) return AiScheduledTaskAuthorityOutcomeV1.Unavailable;
            if (answer.Outcome == UserDirectoryOutcomeV1.Denied) return AiScheduledTaskAuthorityOutcomeV1.Denied;
            if (answer.Outcome != UserDirectoryOutcomeV1.Found) return AiScheduledTaskAuthorityOutcomeV1.Unavailable;
            var active = answer.ActiveCompanyIds.ToArray();
            if (active.Length == 0) return AiScheduledTaskAuthorityOutcomeV1.Denied;
            return active.Length == 1 && active[0] == companyId ? AiScheduledTaskAuthorityOutcomeV1.Allowed
                : AiScheduledTaskAuthorityOutcomeV1.Unavailable;
        }

        try
        {
            fresh = await ScopeAsync();
            if (fresh != AiScheduledTaskAuthorityOutcomeV1.Allowed) return Answer(fresh);
            fresh = await MemberAsync();
            if (fresh != AiScheduledTaskAuthorityOutcomeV1.Allowed) return Answer(fresh);
            fresh = await ScopeAsync();
            if (fresh != AiScheduledTaskAuthorityOutcomeV1.Allowed) return Answer(fresh);
            fresh = await MemberAsync();
            if (fresh != AiScheduledTaskAuthorityOutcomeV1.Allowed) return Answer(fresh);
            // The final membership callback cannot leave a stale permission grant at release.
            fresh = await ScopeAsync();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            fresh = Fresh();
            return Answer(fresh == AiScheduledTaskAuthorityOutcomeV1.Allowed
                ? AiScheduledTaskAuthorityOutcomeV1.Unavailable : fresh);
        }
        var final = Fresh();
        return Answer(final == AiScheduledTaskAuthorityOutcomeV1.Allowed ? fresh : final);
    }
}
