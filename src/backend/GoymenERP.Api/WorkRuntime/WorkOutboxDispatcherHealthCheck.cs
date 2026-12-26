using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// AG-064: Degraded while the outbox dispatcher is enabled but not started because an event has no consumer. Degraded keeps the
/// liveness answer at 200, so it never restarts the application; the event names are in the log and the authorized list only.
/// </summary>
public sealed class WorkOutboxDispatcherHealthCheck(IWorkOutboxDispatcherStateV1 dispatcher) : IHealthCheck
{
    public const string Name = "work-outbox-dispatcher";

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(dispatcher.State == WorkOutboxDispatcherStatesV1.BlockedMissingConsumer
            ? HealthCheckResult.Degraded("Dağıtıcı kapalı: tüketici eksik.")
            : HealthCheckResult.Healthy());
}
