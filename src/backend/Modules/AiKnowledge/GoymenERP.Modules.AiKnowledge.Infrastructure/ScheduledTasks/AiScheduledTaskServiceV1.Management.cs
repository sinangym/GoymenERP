using GoymenERP.Modules.AiKnowledge.Domain;

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;

public sealed partial class AiScheduledTaskServiceV1
{
    public async Task<AiScheduledTaskManagementPageV1> ReadManagementPageAsync(int offset, int take,
        AiScheduledTaskMetadataV1 metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (offset < 0 || take is < 1 or > 100 || offset > int.MaxValue - take)
            throw new AiScheduledTaskException(400, "invalid_page");
        var scope = Capture(null, AiScheduledTaskActionV1.Oversee, token);
        await Check(scope, token);
        var page = await Store().ReadCompanyManagementPageAsync(scope.Company, offset, take, ct => Check(scope, ct), token);
        // Discovery must not hand another actor/company a new per-view command scope.
        await Check(scope, token);
        if (page?.Items is null || page.Items.Count > take || page.Items.Select(x => x.TaskId).Distinct().Count() != page.Items.Count)
            throw Unavailable();
        var result = new List<AiScheduledTaskManagementItemV1>(page.Items.Count);
        foreach (var item in page.Items)
        {
            if (item.CompanyId != scope.Company || item.TaskId == Guid.Empty || !Text(item.OwnerActorId, 128)) throw Unavailable();
            // Reuse the native per-view audited command, not a second unaudited manager read path.
            var viewed = await ViewForManagerAsync(item.TaskId, item.OwnerActorId, metadata, token);
            await Check(scope, token);
            if (viewed.Status != 200 || viewed.Run is not null || viewed.Task is not { } current
                || current.CompanyId != scope.Company || current.OwnerActorId != item.OwnerActorId || current.TaskId != item.TaskId)
                throw Unavailable();
            var facts = await Store().ReadManagementFactsAsync(scope.Company, item.TaskId, item.OwnerActorId, ct => Check(scope, ct), token);
            await Check(scope, token);
            if (facts.TaskVersion != current.Version) throw Unavailable();
            result.Add(new(current, facts.LastRunSlotUtc, facts.StopReason, facts.LastRunAtUtc));
        }
        await Check(scope, token);
        return new(result, page.HasMore);
    }
}
