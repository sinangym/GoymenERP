namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D319 / SAT-D530: the kilograms a shipment's real weighing entered into stock, per product. Inventory's own movements
/// only, read for one company; a company the session does not hold answers "unreadable", never zero.
/// </summary>
public interface IInventoryShipmentWeighingEntryReadPortV1
{
    Task<InventoryProductPhysicalStockReadV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default);
}
