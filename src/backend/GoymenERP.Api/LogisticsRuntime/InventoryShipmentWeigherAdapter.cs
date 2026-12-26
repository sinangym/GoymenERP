using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>Host composition seam: Logistics keeps who loaded, weighed and corrected; Inventory asks before a weight residue is approved.</summary>
internal sealed class InventoryShipmentWeigherAdapter(ICompanyContext company, ILogisticsInstructionStore store)
    : IInventoryShipmentWeigherReadPortV1
{
    public async Task<IReadOnlyList<string>?> ReadWeighersAsync(Guid companyId, Guid loadingInstructionId, Guid loadingInstructionLineId,
        CancellationToken cancellationToken = default)
    {
        if (!company.IsResolved || company.CompanyId != companyId) return null;
        var actors = store as ILogisticsWeightEntryActorReadStoreV1
            ?? throw new InvalidOperationException("logistics_weight_entry_actors_unavailable");
        return await actors.ReadWeightEnteredByAsync(loadingInstructionId, loadingInstructionLineId, cancellationToken);
    }
}
