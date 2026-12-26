using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.SalesRuntime;

/// <summary>
/// SAT-D554: the accepted part of the physical returns that are in stock, in the unit the return was shipped in: pieces for
/// goods sold by the piece, otherwise kilograms. A piece return whose pieces are unknown makes the whole answer unreadable. A return that came in before goods were
/// blocked has no stock decision and therefore nothing accepted here.
/// </summary>
internal sealed class SalesAcceptedReturnHost(ILogisticsCustomerReturnStoreV1 returns,
    IInventoryCustomerReturnStockReadPortV1 stocks) : ISalesAcceptedReturnReadPortV1
{
    public async Task<IReadOnlyList<SalesAcceptedReturnV1>?> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var accepted = new List<SalesAcceptedReturnV1>();
            foreach (var item in (await returns.ListByShipmentsAsync(shipmentIds, cancellationToken))
                         .Where(item => item.CompanyId == companyId
                             && item.Status is not (CustomerReturnStatus.Pending or CustomerReturnStatus.Rejected)))
            {
                if (await stocks.GetAsync(companyId, item.Id, cancellationToken) is { } stock)
                {
                    accepted.Add(new(item.SourceShipmentId, stock.ProductId, item.UnitId,
                        ReturnedStockUnits.InUnitOf(item, stock.AcceptedKg, stock.AcceptedPieces)));
                }
            }

            return accepted;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
