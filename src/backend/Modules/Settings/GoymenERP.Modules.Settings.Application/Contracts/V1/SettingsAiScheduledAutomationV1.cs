namespace GoymenERP.Modules.Settings.Application.Contracts.V1;

/// <summary>AI-D33/AI-D53: explicit owner-scoped access to the existing Settings policy and single budget ledger.
/// The host must revalidate the supplied owner at every callback; a company alone never admits automation.</summary>
public interface ISettingsAiScheduledAutomationV1
{
    ISettingsAiScheduledExecutionV1 Bind(Guid companyId, Guid ownerId,
        Func<Guid, Guid, CancellationToken, Task> freshOwnerFence);
}

public interface ISettingsAiScheduledExecutionV1 : ISettingsAiGatewayPolicyProviderV1, ISettingsAiBudgetLedgerV1 { }
