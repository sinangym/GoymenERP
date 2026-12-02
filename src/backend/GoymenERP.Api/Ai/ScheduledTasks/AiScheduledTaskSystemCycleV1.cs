using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>Optional continuation of Work's existing company cycle. No timer, model dispatch or manufactured principal.</summary>
public sealed class AiScheduledTaskSystemCycleV1(ICompanyContext company, IOptions<AiRuntimeOptions> runtime,
    IOptions<AiScheduledTaskApiOptions> options, TimeProvider time,
    IWorkScheduledReadAuthorityV1 authority, IAiScheduledTaskPersistenceV1? persistence = null,
    IWorkScheduledMorningReceiptReadV1? morning = null, IWorkDigestScheduleReaderV1? schedules = null,
    ISettingsAiScheduledAutomationV1? automation = null, IAiScheduledTaskSummaryComposerV1? summaries = null) : IWorkPostDigestCycleV1
{
    public async Task RunAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!Enabled()) return;
        var companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        void Fresh()
        {
            token.ThrowIfCancellationRequested();
            if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || !Enabled()) throw Unavailable();
        }
        Fresh();
        if (persistence is not { IsAvailable: true, IsCleanEntry: true } || morning is null) throw Unavailable();
        // Transport pages are bounded, not the company's number of scheduled tasks. Freeze the creation
        // cutoff once; stopping an earlier task must not shift or starve later owners as offset paging would.
        const int pageSize = 100;
        var createdThroughUtc = time.GetUtcNow();
        Guid? afterTaskId = null;
        var seen = new HashSet<Guid>();
        var unavailable = false;
        while (true)
        {
            var page = await persistence.ReadSystemActivePageAsync(companyId, pageSize, createdThroughUtc,
                afterTaskId, _ => { Fresh(); return Task.CompletedTask; }, token);
            Fresh();
            if (page is null || page.Items is null || page.Items.Count > pageSize
                || page.HasMore && page.Items.Count != pageSize
                || page.Items.Any(x => x.CompanyId != companyId || x.TaskId == Guid.Empty || !seen.Add(x.TaskId)
                    || x.CreatedAtUtc > createdThroughUtc || x.Version <= 0 || x.Version == long.MaxValue
                    || !Guid.TryParse(x.OwnerActorId, out var owner) || owner == Guid.Empty || x.State != AiScheduledTaskStateV1.Active
                    || x.Purpose != AiScheduledTaskPurposesV1.MorningSummary || x.Effect is not (AiScheduledTaskEffectV1.Read or AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification))) throw Unavailable();
            foreach (var task in page.Items)
            {
                try { await Run(task); }
                catch (OperationCanceledException) { throw; }
                catch (AiScheduledTaskException) { unavailable = true; Fresh(); }
            }
            if (!page.HasMore) break;
            afterTaskId = page.Items[^1].TaskId;
        }
        if (unavailable) throw Unavailable();

        async Task Run(AiScheduledTaskViewV1 task)
        {
            var owner = Guid.Parse(task.OwnerActorId); var allowDeniedStop = true;
            async Task<WorkPersonOutcomeV1> Access(CancellationToken ct)
            {
                Fresh(); var answer = await authority.CheckOwnerAsync(companyId, owner, ct); Fresh();
                if (answer == WorkPersonOutcomeV1.Unavailable || !Enum.IsDefined(answer)) throw Unavailable();
                return answer;
            }
            async Task Fence(CancellationToken ct)
            {
                if (await Access(ct) == WorkPersonOutcomeV1.Denied && !allowDeniedStop) throw new AiScheduledTaskException(403, "forbidden");
            }
            async Task SettingsFence(Guid expectedCompany, Guid expectedOwner, CancellationToken ct)
            {
                if (expectedCompany != companyId || expectedOwner != owner || await Access(ct) != WorkPersonOutcomeV1.Found)
                    throw new AiScheduledTaskException(403, "forbidden");
            }
            var execution = automation?.Bind(companyId, owner, SettingsFence);
            var access = await Access(token);
            var config = access == WorkPersonOutcomeV1.Denied ? null : await Config();
            if (config is not null && config.ExecutionBudgetAvailable != true) throw Unavailable();
            var slot = config?.SlotUtc;
            var key = "c5-system-" + Hash(JsonSerializer.Serialize(new { companyId, task.TaskId, task.Version, slot, schedule = config?.ScheduleVersion }));
            var metadata = new AiScheduledTaskMetadataV1(key, key);
            var command = new AiScheduledTaskCommandV1(companyId, task.TaskId, AiScheduledTaskSystemExecutionV1.ActorId,
                task.OwnerActorId, AiScheduledTaskSystemExecutionV1.Command, Hash(key),
                Hash(JsonSerializer.Serialize(new { companyId, task.TaskId, task.OwnerActorId, task.Version, slot, schedule = config?.ScheduleVersion })),
                metadata, time.GetUtcNow(), slot, true);
            var response = await persistence!.ExecuteAsync(command, async (source, ct) =>
            {
                Fresh();
                if (source.Task is not { } current || current.CompanyId != companyId || current.TaskId != task.TaskId
                    || current.OwnerActorId != task.OwnerActorId || current.Version != task.Version || current.State != AiScheduledTaskStateV1.Active)
                    throw new AiScheduledTaskException(409, "ai_scheduled_task_version_conflict");
                if (await Access(ct) == WorkPersonOutcomeV1.Denied) return Stop(current);
                if (source.RunSlotAlreadyRecorded)
                    return new AiScheduledTaskMutationV1(409, "ai_scheduled_task_slot_already_recorded", current, null, "refused", ErpPermissions.AiPanelUse);
                var latest = await Config();
                if (latest.ExecutionBudgetAvailable != true || latest != config || current.ScheduleVersion != latest.ScheduleVersion) throw Unavailable();
                if (await Access(ct) == WorkPersonOutcomeV1.Denied) return Stop(current);
                if (current.Effect == AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification)
                {
                    if (summaries is null) throw Unavailable();
                    AiScheduledTaskSummaryV1? summary;
                    async Task SummaryFence(CancellationToken cancelled)
                    {
                        if (await Access(cancelled) != WorkPersonOutcomeV1.Found)
                            throw new WorkCollaborationException(403, "forbidden");
                    }
                    try
                    {
                        summary = await summaries.ComposeAsync(new(companyId, current.TaskId, current.OwnerActorId,
                            AiScheduledTaskSystemExecutionV1.ActorId, latest.SlotUtc, latest.ScheduleVersion, metadata), SummaryFence, ct);
                    }
                    catch (WorkCollaborationException failure) when (failure.Status is 401 or 403)
                    { Fresh(); return Stop(current, "ai_scheduled_task_owner_data_access_revoked"); }
                    catch (AiScheduledTaskException failure) when (failure.Status is 401 or 403)
                    { Fresh(); return Stop(current, "ai_scheduled_task_owner_data_access_revoked"); }
                    if (summary?.Citation is null) throw Unavailable();
                    if (await Access(ct) == WorkPersonOutcomeV1.Denied) return Stop(current);
                    allowDeniedStop = false;
                    return new(200, null, current, new(companyId, current.TaskId, current.OwnerActorId, current.Version,
                        latest.SlotUtc, latest.ScheduleVersion, "summarized", summary.Citation.TargetId, time.GetUtcNow(), summary),
                        "summarized", ErpPermissions.AiPanelUse);
                }
                WorkScheduledMorningReceiptV1? read;
                try { read = await morning!.ReadAsync(new(companyId, owner, latest.SlotUtc, latest.ScheduleVersion), ct); }
                catch (WorkCollaborationException failure) when (failure.Status is 401 or 403)
                { Fresh(); return Stop(current, "ai_scheduled_task_owner_data_access_revoked"); }
                catch (WorkCollaborationException) { throw Unavailable(); }
                Fresh();
                if (await Access(ct) == WorkPersonOutcomeV1.Denied) return Stop(current);
                if (read is null || read.CompanyId != companyId || read.OwnerUserId != owner || read.DigestId == Guid.Empty
                    || read.SlotUtc != latest.SlotUtc || read.ScheduleVersion != latest.ScheduleVersion) throw Unavailable();
                allowDeniedStop = false;
                return new AiScheduledTaskMutationV1(200, null, current, new(companyId, current.TaskId, current.OwnerActorId,
                    current.Version, latest.SlotUtc, latest.ScheduleVersion, "read", read.DigestId, time.GetUtcNow()), "read", ErpPermissions.AiPanelUse);
            }, Fence, token);
            allowDeniedStop = response.Status == 403 && response.Code is ("ai_scheduled_task_owner_authority_revoked"
                or "ai_scheduled_task_owner_data_access_revoked");
            await Fence(token); Fresh();

            async Task<AiScheduledTaskSettingsV1> Config()
            {
                var result = await AiScheduledTaskSettingsReadV1.ReadAsync(companyId, Fresh, options, time, schedules, execution, execution, token);
                Fresh();
                return result ?? throw Unavailable();
            }
            AiScheduledTaskMutationV1 Stop(AiScheduledTaskViewV1 current, string code = "ai_scheduled_task_owner_authority_revoked")
            {
                allowDeniedStop = true;
                return new(403, code, current with
                { State = AiScheduledTaskStateV1.StoppedForAuthority, Version = checked(current.Version + 1), UpdatedAtUtc = time.GetUtcNow() },
                    null, "stopped-authority", ErpPermissions.AiPanelUse);
            }
        }
    }

    private bool Enabled() => AiRuntimeOptionsReader.TryRead(runtime, out var configured) && configured!.Enabled
        && AiScheduledTaskApiOptions.IsEnabled(options);
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static AiScheduledTaskException Unavailable() => new(503, "ai_scheduled_task_unavailable");
}
