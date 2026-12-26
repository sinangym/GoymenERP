using System.Reflection;
using GoymenERP.Api.SalesRuntime;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed class SalesReturnStockStatusHostTests
{
    [Fact]
    public async Task A_failed_listing_is_unreadable_and_not_an_empty_list()
    {
        var returns = DispatchProxy.Create<ILogisticsCustomerReturnStoreV1, ThrowingProxy>();
        var stocks = DispatchProxy.Create<IInventoryCustomerReturnStockReadPortV1, ThrowingProxy>();

        var status = await new SalesReturnStockStatusHost(returns, stocks).ReadAsync(Guid.NewGuid(), [Guid.NewGuid()]);

        Assert.Equal((false, 0), (status.Readable, status.Goods.Count));
    }

    public class ThrowingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            throw new InvalidOperationException("SENTETIK owner unavailable");
    }
}
