using GoymenERP.Modules.AiKnowledge.Domain;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;

public sealed partial class AiScheduledTaskPersistenceV1
{
    public async Task<AiScheduledTaskPageV1> ReadCompanyManagementPageAsync(Guid companyId, int offset, int take,
        Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        if (!IsCleanEntry || offset < 0 || take is < 1 or > 100 || offset > int.MaxValue - take) throw Unavailable();
        await Fence(companyId, fence, token);
        var rows = await database.ScheduledTasks.AsNoTracking().Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.TaskId).Skip(offset).Take(take + 1).ToArrayAsync(token);
        await Fence(companyId, fence, token);
        return new(rows.Take(take).Select(View).ToArray(), rows.Length > take);
    }

    public async Task<AiScheduledTaskManagementFactsV1> ReadManagementFactsAsync(Guid companyId, Guid taskId, string ownerActorId,
        Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        if (!IsCleanEntry) throw Unavailable();
        await Fence(companyId, fence, token);
        var task = await database.ScheduledTasks.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId
            && x.TaskId == taskId && x.OwnerActorId == ownerActorId, token) ?? throw Unavailable();
        // Read only the native run key. ReceiptJson contains private generated text and is never read for oversight.
        var slot = await database.ScheduledTaskRuns.AsNoTracking().Where(x => x.CompanyId == companyId && x.TaskId == taskId)
            .OrderByDescending(x => x.SlotUtc).Select(x => (DateTimeOffset?)x.SlotUtc).FirstOrDefaultAsync(token);
        var ranAt = await database.ScheduledTaskEvents.AsNoTracking().Where(x => x.CompanyId == companyId && x.TaskId == taskId
                && (x.Kind == "read" || x.Kind == "summarized"))
            .OrderByDescending(x => x.RecordedAtUtc).Select(x => (DateTimeOffset?)x.RecordedAtUtc).FirstOrDefaultAsync(token);
        var stopped = task.State == (int)AiScheduledTaskStateV1.StoppedForAuthority
            && await database.ScheduledTaskEvents.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.TaskId == taskId
                && x.Kind == "stopped-authority", token);
        await Fence(companyId, fence, token);
        var version = await database.ScheduledTasks.AsNoTracking().Where(x => x.CompanyId == companyId && x.TaskId == taskId
            && x.OwnerActorId == ownerActorId).Select(x => (long?)x.Version).SingleOrDefaultAsync(token);
        await Fence(companyId, fence, token);
        if (version != task.Version) throw Unavailable();
        return new(task.Version, slot, stopped ? "stopped-authority" : null, ranAt);
    }
}
