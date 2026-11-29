using GoymenERP.Modules.Settings.Application.Contracts.V1;
namespace GoymenERP.Api.IntegrationTests;

// Behaviour fixtures only; native SQL/DI regression lives in SettingsAiScheduledAutomationTests.
internal sealed class ScheduledAutomationDouble(ISettingsAiGatewayPolicyProviderV1 policy, ISettingsAiBudgetLedgerV1 ledger)
    : ISettingsAiScheduledAutomationV1
{
    public ISettingsAiScheduledExecutionV1 Bind(Guid company, Guid owner, Func<Guid, Guid, CancellationToken, Task> fence)
        => new Bound(policy, ledger, token => fence(company, owner, token));
    private sealed class Bound(ISettingsAiGatewayPolicyProviderV1 policy, ISettingsAiBudgetLedgerV1 ledger,
        Func<CancellationToken, Task> fence) : ISettingsAiScheduledExecutionV1
    {
        public async Task<SettingsAiGatewayPolicyV1> GetAiGatewayPolicyAsync(Guid company, CancellationToken token = default)
        { await fence(token); var result = await policy.GetAiGatewayPolicyAsync(company, token); await fence(token); return result; }
        public async Task<SettingsAiBudgetMonthUsageV1> GetCurrentMonthUsageAsync(Guid company, CancellationToken token = default)
        { await fence(token); var result = await ledger.GetCurrentMonthUsageAsync(company, token); await fence(token); return result; }
        public async Task<SettingsAiBudgetReservationV1> ReserveAsync(SettingsAiBudgetReservationRequestV1 request, CancellationToken token = default)
        { await fence(token); var result = await ledger.ReserveAsync(request, token); await fence(token); return result; }
        public async Task SettleAsync(Guid company, Guid entry, int units, CancellationToken token = default)
        { await fence(token); await ledger.SettleAsync(company, entry, units, token); await fence(token); }
    }
}
