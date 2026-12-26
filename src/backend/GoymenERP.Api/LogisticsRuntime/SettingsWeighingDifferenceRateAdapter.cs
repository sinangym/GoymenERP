using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>
/// Merge trial 7, provisional: the A2 SAT-D344 adapter had the same name as H's adapter
/// (<see cref="SettingsWeighingDifferencePolicyAdapter"/>); until the design is decided it stays a separate, unregistered class.
/// Host composition seam (SAT-D344): Settings owns the published rate, Logistics reads it through its own port. No publication,
/// another company's answer and any failure other than cancellation all answer "unreadable": the excess then waits for an approver
/// and never completes by itself. The SAT-D324 bands stay unread because their values are still open (OPEN-004).
/// </summary>
internal sealed partial class SettingsWeighingDifferenceRateAdapter(
    ISettingsWeighingDifferencePolicyProviderV1 settings,
    ILogger<SettingsWeighingDifferenceRateAdapter> logger) : ILogisticsWeighingDifferencePolicyReadPortV1
{
    public async Task<LogisticsWeighingDifferencePolicyReadV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        try
        {
            var policy = await settings.GetAsync(companyId, cancellationToken);
            return policy is not null && policy.CompanyId == companyId
                ? new LogisticsWeighingDifferencePolicyReadV1(policy.ExcessApprovalRatePercent, null, null, null)
                : LogisticsWeighingDifferencePolicyReadV1.Unreadable;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogUnreadable(logger, exception, companyId);
            return LogisticsWeighingDifferencePolicyReadV1.Unreadable;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "The weighing-difference rate could not be read; the excess waits for an approver. CompanyId={CompanyId}")]
    private static partial void LogUnreadable(ILogger logger, Exception exception, Guid companyId);
}
