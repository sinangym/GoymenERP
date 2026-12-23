using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Infrastructure;

public sealed partial class InventoryTransferCommandService
{
    /// <summary>
    /// URT-D15/D17, ALS-D158: goods for an outside party leave only on its approved and open subcontract order that names every
    /// label. The order is read again at every dispatch, right before the stock is written; an order that cannot be read stops the
    /// goods. Sending more kilograms than the order names is not decided and not checked.
    /// </summary>
    private async Task RequireSubcontractOrderAsync(Scope scope, string destinationCustodianKind, Guid destinationCustodianId,
        IEnumerable<Guid> labelIds, Guid? orderId, CancellationToken cancellationToken)
    {
        if (!string.Equals(destinationCustodianKind, nameof(StockPartyKind.Counterparty), StringComparison.Ordinal))
        {
            if (orderId is not null) throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
            return;
        }

        if (orderId is not { } id || id == Guid.Empty)
            throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderRequired);
        if (subcontractOrders is null) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);

        InventorySubcontractOrderV1? order;
        try
        {
            order = await subcontractOrders.ReadAsync(scope.CompanyId, id, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await MeasureAsync(scope, cancellationToken);
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        await MeasureAsync(scope, cancellationToken);
        if (order is null) throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderNotFound);
        if (order.OrderId != id) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        if (order.SubcontractorPartyId != destinationCustodianId || labelIds.Any(label => !order.MaterialLabelIds.Contains(label)))
            throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
        if (!order.IsApproved || !order.IsOpen)
            throw new InventoryTransferException(409, InventoryTransferSubcontractCodesV1.OrderNotOpen);
    }
}
