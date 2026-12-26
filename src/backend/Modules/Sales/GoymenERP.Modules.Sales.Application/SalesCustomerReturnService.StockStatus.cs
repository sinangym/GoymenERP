using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesCustomerReturnService : ISalesCustomerReturnStockStatusServiceV1
{
    public async Task<SalesCustomerReturnStockStatusResponseV1> GetAsync(IReadOnlyList<Guid> customerReturnIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(customerReturnIds);
        var scope = await RequireAsync(ReadPermission, cancellationToken);
        if (customerReturnIds.Count is 0 or > ISalesCustomerReturnStockStatusServiceV1.MaximumReturns
            || customerReturnIds.Contains(Guid.Empty))
        {
            throw new SalesDraftServiceException(400, "validation_failed");
        }

        var found = new List<(Guid Id, Guid[] Shipments)>();
        foreach (var id in customerReturnIds.Distinct())
        {
            if (await returns.FindCustomerReturnAsync(id, cancellationToken) is { } item)
            {
                found.Add((id, [.. item.Lines.Select(line => line.ShipmentId).Distinct()]));
            }
        }

        var shipments = found.SelectMany(item => item.Shipments).Distinct().ToArray();
        var status = shipments.Length == 0 ? new SalesReturnStockStatusV1(true, [])
            : stockStatus is null ? new SalesReturnStockStatusV1(false, [])
            : await stockStatus.ReadAsync(scope.CompanyId, shipments, cancellationToken);
        await RequireAsync(ReadPermission, cancellationToken);
        return new SalesCustomerReturnStockStatusResponseV1([.. found.Select(item => new SalesCustomerReturnStockStatusItemV1(
            item.Id, status.Readable, [.. status.Goods.Where(goods => item.Shipments.Contains(goods.ShipmentId))]))]);
    }
}
