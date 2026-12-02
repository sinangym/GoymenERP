namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Actual frozen base-unit labels under native transfer-write authority; observation, not stock reservation.</summary>
public interface IInventoryTransferPlanCandidatesV2
{
    Task<InventoryTransferPlanCandidatesV2> SearchBaseAsync(string? query, int limit = 25, CancellationToken token = default);
}
public sealed record InventoryTransferPlanCandidatesV2(Guid CompanyId, string? Query, int Limit,
    IReadOnlyList<InventoryTransferPlanCandidateV2> Items, bool SearchWindowFull);
public sealed record InventoryTransferPlanCandidateV2(InventoryLabelPhysicalViewV2 Physical, bool HasActiveAllocation);
