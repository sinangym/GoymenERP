using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.SalesRuntime;

/// <summary>Logistics says which goods came back from the shipments; Inventory says what was decided about those in stock.</summary>
internal sealed class SalesReturnStockStatusHost(ILogisticsCustomerReturnStoreV1 returns,
    IInventoryCustomerReturnStockReadPortV1 stocks) : ISalesReturnStockStatusReadPortV1
{
    public async Task<SalesReturnStockStatusV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<CustomerReturn> physical;
        try
        {
            physical = await returns.ListByShipmentsAsync(shipmentIds, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(false, []);
        }

        var goods = new List<SalesReturnedGoodsV1>(physical.Count);
        foreach (var item in physical.Where(item => item.CompanyId == companyId))
        {
            goods.Add(item.Status switch
            {
                CustomerReturnStatus.Pending => new(item.Id, item.SourceShipmentId, SalesReturnedGoodsStatesV1.AwaitingEntry),
                CustomerReturnStatus.Rejected => new(item.Id, item.SourceShipmentId, SalesReturnedGoodsStatesV1.NotEntered),
                _ => await InStockAsync(companyId, item, cancellationToken),
            });
        }

        return new(true, goods);
    }

    private async Task<SalesReturnedGoodsV1> InStockAsync(Guid companyId, CustomerReturn item, CancellationToken cancellationToken)
    {
        try
        {
            var stock = await stocks.GetAsync(companyId, item.Id, cancellationToken);
            return stock is null
                ? new(item.Id, item.SourceShipmentId, SalesReturnedGoodsStatesV1.NoStockRecord)
                : new(item.Id, item.SourceShipmentId, SalesReturnedGoodsStatesV1.InStock, stock.ReturnedKg, stock.AcceptedKg,
                    stock.RejectedKg, stock.WaitingKg, stock.SentBackKg);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new(item.Id, item.SourceShipmentId, SalesReturnedGoodsStatesV1.Unreadable);
        }
    }
}
