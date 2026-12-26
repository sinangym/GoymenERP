namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>A sales invoice holding a share of one shipment's product; released shares are not listed.</summary>
public sealed record SalesShipmentInvoiceV1(Guid ShipmentId, Guid ProductId, Guid InvoiceId, string DocumentNo,
    DateOnly BusinessDate, bool IsFinal);

/// <summary>Label trace, last step: the invoices of shipped products. Company scoped; no prices.</summary>
public interface ISalesShipmentInvoiceReadV1
{
    Task<IReadOnlyList<SalesShipmentInvoiceV1>> ReadShipmentInvoicesAsync(
        IReadOnlyCollection<(Guid ShipmentId, Guid ProductId)> shipped, CancellationToken cancellationToken = default);
}
