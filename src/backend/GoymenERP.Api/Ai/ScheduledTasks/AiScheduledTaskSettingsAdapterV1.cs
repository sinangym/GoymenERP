using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Work.Domain;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.Ai.ScheduledTasks;

/// <summary>AI-D53: compose native Work timing and Settings budget evidence under the actual current owner.
/// Budget availability is a read-only preflight, never a reservation or proof of model dispatch. Actual model calls
/// must still use the gateway's atomic reservation. Normal Work has no dependency on this adapter.</summary>
public sealed class AiScheduledTaskSettingsAdapterV1(ICompanyContext company, ICurrentUser user,
    IOptions<AiRuntimeOptions> runtime, IOptions<AiScheduledTaskApiOptions> options, TimeProvider time,
    IWorkDigestScheduleReaderV1? schedules = null, ISettingsAiGatewayPolicyProviderV1? policies = null,
    ISettingsAiBudgetLedgerV1? budget = null) : IAiScheduledTaskSettingsV1
{
    public Task<AiScheduledTaskSettingsV1?> ReadAsync(Guid companyId, string ownerActorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var actor = user.UserId;
        void Fresh()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId || !user.IsAuthenticated
                || string.IsNullOrWhiteSpace(actor) || user.UserId != actor || actor != ownerActorId || !user.CanAccessCompany(companyId))
                throw new AiScheduledTaskException(403, "forbidden");
            if (!AiRuntimeOptionsReader.TryRead(runtime, out var configured) || !configured!.Enabled
                || !AiScheduledTaskApiOptions.IsEnabled(options)) throw new AiScheduledTaskException(503, "ai_scheduled_task_unavailable");
        }
        return AiScheduledTaskSettingsReadV1.ReadAsync(companyId, Fresh, options, time, schedules, policies, budget, cancellationToken);
    }
}
