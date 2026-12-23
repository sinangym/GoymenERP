using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>
/// Host composition seam: Settings owns the scale-weight percents, Logistics and Inventory consume them. Any failure other than
/// cancellation answers "unreadable"; the consumer then stops, nothing is evaluated on a guess.
/// </summary>
internal sealed class SettingsWeighingDifferencePolicyAdapter(ISettingsWeighingToleranceProviderV1 settings)
    : ILogisticsWeighingDifferencePolicyReadPortV1
{
    public async Task<LogisticsWeighingDifferencePolicyReadV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
        await FindAsync(settings, companyId, cancellationToken) is { } read
            ? new(read.ExcessApprovalPercent, read.BandWarningPercent, read.BandApprovalPercent, read.BandBlockPercent)
            : LogisticsWeighingDifferencePolicyReadV1.Unreadable;

    internal static async Task<SettingsWeighingTolerancesV1?> FindAsync(ISettingsWeighingToleranceProviderV1? settings, Guid companyId,
        CancellationToken cancellationToken)
    {
        if (settings is null)
        {
            return null;
        }

        try
        {
            var read = await settings.GetWeighingTolerancesAsync(companyId, cancellationToken);
            return read.CompanyId == companyId ? read : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
