namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// K04-3: one whole coil whose real weight took a shipment over its subcontract order, with the totals the user saw and the reason.
/// Written with its dispatch and never changed; the whole coil stays our stock in the outside warehouse.
/// </summary>
internal sealed class InventoryTransferCoilExcessRow : IInventoryTenantRow
{
    public Guid CompanyId { get; set; }
    public Guid TransferId { get; set; }
    public Guid LabelId { get; set; }
    public Guid ProductId { get; set; }
    public Guid SubcontractOrderId { get; set; }
    public string CoilNumber { get; set; } = string.Empty;
    public decimal CoilKg { get; set; }
    public decimal OrderedKg { get; set; }
    public decimal PreviouslySentKg { get; set; }
    public decimal SendingKg { get; set; }
    public decimal ExcessKg { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string RecordedBy { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
}
