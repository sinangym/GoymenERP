using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Settings.Infrastructure.Persistence;

/// <summary>No user impersonation: the native store receives an explicit, live owner fence instead.</summary>
public sealed class SettingsAiScheduledAutomationV1(SettingsDbContext database, ICompanyContext company, TimeProvider time)
    : ISettingsAiScheduledAutomationV1
{
    public ISettingsAiScheduledExecutionV1 Bind(Guid companyId, Guid ownerId,
        Func<Guid, Guid, CancellationToken, Task> freshOwnerFence)
    {
        if (companyId == Guid.Empty || ownerId == Guid.Empty || freshOwnerFence is null)
            throw Denied();
        return new Execution(new SettingsAiGatewayStoreV1(database, company, time, async (requested, token) =>
        {
            if (requested != companyId) throw Denied();
            await freshOwnerFence(companyId, ownerId, token);
        }));
    }

    private sealed class Execution(SettingsAiGatewayStoreV1 store) : ISettingsAiScheduledExecutionV1
    {
        private readonly HashSet<Guid> reservations = [];
        public Task<SettingsAiGatewayPolicyV1> GetAiGatewayPolicyAsync(Guid companyId, CancellationToken token = default)
            => store.GetAiGatewayPolicyAsync(companyId, token);
        public Task<SettingsAiBudgetMonthUsageV1> GetCurrentMonthUsageAsync(Guid companyId, CancellationToken token = default)
            => store.GetCurrentMonthUsageAsync(companyId, token);
        public async Task<SettingsAiBudgetReservationV1> ReserveAsync(SettingsAiBudgetReservationRequestV1 request,
            CancellationToken token = default)
        {
            if (request.Feature != AiFeatureV1.Scheduled || request.TaskKind != AiTaskKindV1.Summarize
                || request.ActorId != "ai.scheduled-task.system") throw Denied();
            var result = await store.ReserveAsync(request, token);
            if (result.EntryId is { } entry) reservations.Add(entry);
            return result;
        }
        public Task SettleAsync(Guid companyId, Guid entryId, int usedUnits, CancellationToken token = default)
        {
            if (!reservations.Contains(entryId)) throw Denied();
            return store.SettleAsync(companyId, entryId, usedUnits, token);
        }
    }
    private static SettingsPrerequisiteException Denied() => new SettingsPrerequisiteException(CompanyPolicyProblemCodesV1.AccessDenied);
}
