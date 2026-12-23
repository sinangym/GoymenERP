using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Infrastructure;

public sealed partial class InventoryTransferCommandService : IInventorySubcontractShipmentQueryV1
{
    /// <summary>
    /// K04-2: the card of an external warehouse decides what the goods need. Undecided: they wait. Subcontractor: its approved and
    /// open order. Storage: an ordinary transfer of our own goods, without an order. The card is read again at every dispatch.
    /// </summary>
    private async Task<InventoryTransferOutsideDispatchV1?> RequireDestinationPurposeAsync(Scope scope, Guid destinationLocationId, string destinationCustodianKind,
        Guid destinationCustodianId, IReadOnlyCollection<Guid> labelIds, DispatchInventoryTransferV1 request, CancellationToken cancellationToken)
    {
        var orderId = request.SubcontractOrderId;
        if (request.WholeCoilExcess is not null && orderId is null) throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
        if (!string.Equals(destinationCustodianKind, nameof(StockPartyKind.Counterparty), StringComparison.Ordinal))
        {
            if (orderId is not null) throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
            return null;
        }

        if (destination is not IInventoryTransferDestinationPurposePortV1 purposes)
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        switch (await ReadOwnerAsync(scope, () => purposes.ReadPurposeAsync(scope.CompanyId, destinationLocationId, cancellationToken), cancellationToken))
        {
            case InventoryTransferDestinationPurposeV1.Undecided:
                throw new InventoryTransferException(409, InventoryTransferSubcontractCodesV1.DestinationPurposeUndecided);
            case InventoryTransferDestinationPurposeV1.Subcontractor:
                var order = await RequireSubcontractOrderAsync(scope, destinationCustodianId, labelIds, orderId, cancellationToken);
                return new(InventoryTransferDestinationPurposeV1.Subcontractor, order.Materials);
            case InventoryTransferDestinationPurposeV1.Storage:
                if (orderId is not null) throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
                if (reader is not IInventoryTransferOwnGoodsReadPortV1 goods)
                    throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
                if (!await ReadOwnerAsync(scope, () => goods.HoldOnlyOwnGoodsAsync(labelIds, cancellationToken), cancellationToken))
                    throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.StorageOwnGoodsOnly);
                return new(InventoryTransferDestinationPurposeV1.Storage);
            default:
                // The planned custodian is an outside party, so a card that is gone or no longer external contradicts the plan.
                throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        }
    }

    private async Task<T> ReadOwnerAsync<T>(Scope scope, Func<Task<T>> read, CancellationToken cancellationToken)
    {
        T value;
        try
        {
            value = await read();
        }
        catch (InventoryTransferException)
        {
            await MeasureAsync(scope, cancellationToken);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await MeasureAsync(scope, cancellationToken);
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable, exception);
        }

        await MeasureAsync(scope, cancellationToken);
        return value;
    }

    /// <summary>
    /// URT-D15/D17, ALS-D158: goods for an outside party leave only on its approved and open subcontract order that names every
    /// label. The order is read again at every dispatch, right before the stock is written; an order that cannot be read stops the
    /// goods. The store compares the kilograms (K04-3), because only it knows what leaves and what already left.
    /// </summary>
    private async Task<InventorySubcontractOrderV1> RequireSubcontractOrderAsync(Scope scope, Guid destinationCustodianId, IEnumerable<Guid> labelIds, Guid? orderId,
        CancellationToken cancellationToken)
    {
        if (orderId is not { } id || id == Guid.Empty)
            throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderRequired);
        if (subcontractOrders is null) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);

        var order = await ReadOwnerAsync(scope, () => subcontractOrders.ReadAsync(scope.CompanyId, id, cancellationToken), cancellationToken);
        if (order is null) throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderNotFound);
        if (order.OrderId != id) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        if (order.SubcontractorPartyId != destinationCustodianId || labelIds.Any(label => !order.MaterialLabelIds.Contains(label)))
            throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
        if (!order.IsApproved || !order.IsOpen)
            throw new InventoryTransferException(409, InventoryTransferSubcontractCodesV1.OrderNotOpen);
        return order;
    }

    /// <summary>K04-3: ordered, already sent, remaining, this shipment and the excess, read before anything leaves.</summary>
    public async Task<InventorySubcontractShipmentV1> PreviewAsync(Guid transferId, Guid subcontractOrderId, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, cancellationToken);
        var transfer = await ReadTransferAsync(scope, transferId, cancellationToken);
        await MeasureAsync(scope, cancellationToken);
        if (!string.Equals(transfer.DestinationCustodianKind, nameof(StockPartyKind.Counterparty), StringComparison.Ordinal))
            throw new InventoryTransferException(422, InventoryTransferSubcontractCodesV1.OrderMismatch);
        var order = await RequireSubcontractOrderAsync(scope, transfer.DestinationCustodianId, transfer.Lines.Select(line => line.LabelId),
            subcontractOrderId, cancellationToken);
        if (reader is not IInventorySubcontractShipmentReadPortV1 shipments)
            throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        return await ReadOwnerAsync(scope, () => shipments.ReadSubcontractShipmentAsync(transferId, order.OrderId, order.Materials, cancellationToken),
            cancellationToken) ?? throw new InventoryTransferException(404, InventoryTransferCodesV1.TransferNotFound);
    }
}
