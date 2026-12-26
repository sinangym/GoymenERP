using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

public sealed partial class SalesCustomerReturnServiceTests
{
    [Fact]
    public async Task Stock_status_is_read_for_the_shipments_of_the_return_lines_and_unknown_returns_are_left_out()
    {
        var f = SafetyWorld();
        var shipment = f.Store.Stored!.Lines[0].ShipmentId;
        var port = new FakeStockStatus(new(true, [
            new(Guid.NewGuid(), shipment, SalesReturnedGoodsStatesV1.InStock, "10", "6", "3", "1", "0"),
            new(Guid.NewGuid(), Guid.NewGuid(), SalesReturnedGoodsStatesV1.AwaitingEntry),
        ]));

        var answer = await StockService(f, port).GetAsync([ReturnId, Guid.NewGuid()]);

        var item = Assert.Single(answer.Items);
        Assert.Equal((ReturnId, true, shipment), (item.CustomerReturnId, item.Readable, Assert.Single(item.Goods).ShipmentId));
        Assert.Contains(shipment, port.Asked!);
    }

    [Fact]
    public async Task Stock_status_without_an_owner_is_unreadable_and_needs_the_read_permission()
    {
        var f = SafetyWorld();
        var answer = await StockService(f, null).GetAsync([ReturnId]);
        Assert.False(Assert.Single(answer.Items).Readable);

        f.Authority.Denied.Add(SalesPermissionManifestV1.ReturnsRead);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => StockService(f, null).GetAsync([ReturnId]));
        Assert.Equal(403, refused.Status);
    }

    private static ISalesCustomerReturnStockStatusServiceV1 StockService(ReturnSafetyWorld f, ISalesReturnStockStatusReadPortV1? port) =>
        new SalesCustomerReturnService(f.Company, f.User, f.Authority, new Correlation(), f.Store, f.Invoices.Service,
            TimeProvider.System, stockStatus: port);

    private sealed class FakeStockStatus(SalesReturnStockStatusV1 answer) : ISalesReturnStockStatusReadPortV1
    {
        public IReadOnlyCollection<Guid>? Asked { get; private set; }

        public Task<SalesReturnStockStatusV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> shipmentIds,
            CancellationToken cancellationToken = default)
        {
            Asked = shipmentIds;
            return Task.FromResult(answer);
        }
    }
}
