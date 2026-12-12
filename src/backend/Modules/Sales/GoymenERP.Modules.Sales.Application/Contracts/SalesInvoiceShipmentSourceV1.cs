namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// The immutable source share of a normal <c>sales.invoice.finalized.v1</c> line (SAT-D94, SAT-D424/D425).
/// The invoice claims the whole shipment share; these identities and the invoice quantity are copied from that frozen share.
/// <paramref name="InvoicedQuantity"/> is the stored invoice quantity text in <paramref name="UnitId"/>, not proof of the
/// Inventory issue's physical kilograms or its cost. The Inventory owner resolves that separate evidence by the shipment.
/// Previously recorded events are not enriched or rewritten.
/// </summary>
public sealed record SalesInvoiceShipmentSourceV1(
    Guid ShipmentId,
    Guid DispatchNoteId,
    int DispatchNoteLineNo,
    Guid SalesOrderId,
    Guid SalesOrderLineId,
    int PriceBasisRevision,
    Guid ProductId,
    Guid UnitId,
    string InvoicedQuantity);

/// <summary>
/// B2c-3 (SINAN-CEVAP #1189 7592231410): the source of a service (HZM) line of a <c>sales.invoice.finalized.v1</c> event — the
/// order line it invoices without a dispatch note, its price basis revision and the invoiced quantity text in
/// <paramref name="UnitId"/>. Such a line carries no <c>shipmentSource</c> (no goods moved, no cost evidence to resolve).
/// </summary>
public sealed record SalesInvoiceServiceLineSourceV1(
    Guid SalesOrderId,
    Guid SalesOrderLineId,
    int PriceBasisRevision,
    Guid ProductId,
    Guid UnitId,
    string InvoicedQuantity);
