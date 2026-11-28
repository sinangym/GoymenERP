namespace GoymenERP.Modules.Inventory.Application;
/// <summary>Native quantity-free transfer identity for Logistics. Never reads a kg getter or substitutes a quantity.</summary>
public sealed record InventoryTransferPhysicalReferenceV2(Guid CompanyId, Guid TransferId, string QuantityKind,
    string Version, string Status, Guid SourceLocationId, string SourceCustodianKind, Guid SourceCustodianId,
    Guid DestinationLocationId, string DestinationCustodianKind, Guid DestinationCustodianId,
    DateTimeOffset PlannedAtUtc, DateTimeOffset? DispatchedAtUtc, IReadOnlyList<Guid> OrderedLineIds);
public interface IInventoryTransferPhysicalReferenceReaderV2
{
    Task<InventoryTransferPhysicalReferenceV2?> ReadPhysicalReferenceAsync(Guid transferId, CancellationToken token = default);
}
