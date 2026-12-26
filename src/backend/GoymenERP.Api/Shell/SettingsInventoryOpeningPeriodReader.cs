using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Shell;

/// <summary>
/// Inventory's <see cref="IInventoryOpeningPeriodReaderV1"/> answered from the Settings company policy registry through
/// <see cref="ISettingsFinancePolicyProviderV1"/>: the same opening period key Finance reads (KIM-S19, B-13), so stock, cost
/// and balance openings share one period. Its own small adapter (the Finance adapter is not shared or changed); it lives in
/// the host because only the host sees both modules.
/// <list type="bullet">
/// <item><b>Never assumed open.</b> As Finance: no recorded period ("Dönem kaydı girilmemiş", Settings' NotRecorded at
/// version 0), a refused or unreadable read, a row of another company or any other
/// failure answers <see cref="InventoryOpeningPeriodAnswerV1.NotAvailable"/>; only cancellation propagates.</item>
/// <item><b>No date rule.</b> Settings holds no opening date or cut-off for the period, so only open/closed is answered.</item>
/// </list>
/// </summary>
public sealed class SettingsInventoryOpeningPeriodReader(ISettingsFinancePolicyProviderV1 policies) : IInventoryOpeningPeriodReaderV1
{
    public async Task<InventoryOpeningPeriodAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            return InventoryOpeningPeriodAnswerV1.NotAvailable;
        }

        SettingsFinancePolicyV1 policy;
        try
        {
            policy = await policies.GetFinancePolicyAsync(companyId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return InventoryOpeningPeriodAnswerV1.NotAvailable;
        }

        // As the Finance adapter: no recorded period (NotRecorded, version 0) is not available (503), never closed or open.
        if (policy is null || policy.CompanyId != companyId || policy.Version <= 0)
        {
            return InventoryOpeningPeriodAnswerV1.NotAvailable;
        }

        return policy.OpeningPeriod switch
        {
            FinanceOpeningPeriodStateV1.Open => new InventoryOpeningPeriodAnswerV1(InventoryOpeningPeriodStateV1.Open, policy.VersionText),
            FinanceOpeningPeriodStateV1.Closed => new InventoryOpeningPeriodAnswerV1(InventoryOpeningPeriodStateV1.Closed, policy.VersionText),
            _ => InventoryOpeningPeriodAnswerV1.NotAvailable,
        };
    }
}
