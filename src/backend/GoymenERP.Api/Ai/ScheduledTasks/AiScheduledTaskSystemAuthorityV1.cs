using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Work.Domain;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Uses Identity's existing system/target-user measurement; never creates a user or changes a grant.</summary>
public sealed class AiScheduledTaskSystemAuthorityV1(ICompanyContext company, IPermissionHolderListPortV1 holders)
    : IWorkScheduledReadAuthorityV1
{
    public async Task<WorkPersonOutcomeV1> CheckOwnerAsync(Guid companyId, Guid ownerUserId, CancellationToken token = default)
    {
        var answer = await Holds(companyId, ownerUserId, ErpPermissions.AiPanelUse, token);
        return answer switch { true => WorkPersonOutcomeV1.Found, false => WorkPersonOutcomeV1.Denied, _ => WorkPersonOutcomeV1.Unavailable };
    }

    public async Task<WorkRecordAccessOutcomeV1> CheckRecordAsync(Guid companyId, Guid ownerUserId, WorkRecordRefV1 record,
        CancellationToken token = default)
    {
        if (record.RecordId == Guid.Empty || !Enum.IsDefined(record.Type)) return WorkRecordAccessOutcomeV1.Unavailable;
        var owner = await CheckOwnerAsync(companyId, ownerUserId, token);
        if (owner != WorkPersonOutcomeV1.Found)
            return owner == WorkPersonOutcomeV1.Denied ? WorkRecordAccessOutcomeV1.NotReadable : WorkRecordAccessOutcomeV1.Unavailable;
        foreach (var permission in WorkOwnerRecordAccessPortV1.ReadPermissions(record.Type))
        {
            var grant = await Holds(companyId, ownerUserId, permission, token);
            if (grant is null) return WorkRecordAccessOutcomeV1.Unavailable;
            if (!grant.Value) return WorkRecordAccessOutcomeV1.NotReadable;
        }
        return await CheckOwnerAsync(companyId, ownerUserId, token) switch
        {
            WorkPersonOutcomeV1.Found => WorkRecordAccessOutcomeV1.Readable,
            WorkPersonOutcomeV1.Denied => WorkRecordAccessOutcomeV1.NotReadable,
            _ => WorkRecordAccessOutcomeV1.Unavailable
        };
    }

    private async Task<bool?> Holds(Guid companyId, Guid ownerUserId, string permission, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool Same() => companyId != Guid.Empty && ownerUserId != Guid.Empty && company.IsResolved && company.CompanyId == companyId;
        if (!Same()) return false;
        PermissionHolderListAnswerV1? answer;
        try { answer = await holders.ListAsync(new(companyId, permission), token); }
        catch (OperationCanceledException) { throw; }
        catch { return Same() ? null : false; }
        token.ThrowIfCancellationRequested();
        if (!Same()) return false;
        if (answer?.Outcome != UserDirectoryOutcomeV1.Found || answer.Holders is null
            || answer.Holders.Count > PermissionHolderListLimitsV1.MaximumHolders
            || answer.Holders.Any(x => x.UserId == Guid.Empty)
            || answer.Holders.Select(x => x.UserId).Distinct().Count() != answer.Holders.Count) return null;
        return answer.Holders.Any(x => x.UserId == ownerUserId && x.IsCompanyWide);
    }
}
