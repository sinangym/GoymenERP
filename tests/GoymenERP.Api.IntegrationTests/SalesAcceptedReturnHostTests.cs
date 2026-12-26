using System.Reflection;
using GoymenERP.Api.SalesRuntime;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;
using LogisticsQuantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Logistics.Domain.Quantities.LogisticsQuantityRefusals>;
using LogisticsQuantityUnit = GoymenERP.BuildingBlocks.Quantities.QuantityUnit;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D554: only goods in stock with a stock decision count, by their accepted part in the shipped unit.</summary>
public sealed class SalesAcceptedReturnHostTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly Guid Shipment = Guid.NewGuid();
    private static readonly Guid Unit = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly DateTimeOffset At = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Only_accepted_kilograms_of_returns_in_stock_count_and_an_unreadable_source_is_null()
    {
        var inStock = Physical();
        inStock.Approve(1, "SENTETIK-second", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), At);
        var noStockRecord = Physical();
        noStockRecord.Approve(1, "SENTETIK-second", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), At);
        var waiting = Physical();

        var returns = DispatchProxy.Create<ILogisticsCustomerReturnStoreV1, ReturnsProxy>();
        ((ReturnsProxy)returns).Items = [inStock, noStockRecord, waiting];
        var stocks = DispatchProxy.Create<IInventoryCustomerReturnStockReadPortV1, StockProxy>();
        ((StockProxy)stocks).Known = inStock.Id;

        var accepted = await new SalesAcceptedReturnHost(returns, stocks).ReadAsync(Company, [Shipment]);

        var only = Assert.Single(accepted!);
        Assert.Equal((Shipment, Product, Unit, 700m), (only.ShipmentId, only.ProductId, only.UnitId, only.Quantity));

        var broken = DispatchProxy.Create<ILogisticsCustomerReturnStoreV1, SalesReturnStockStatusHostTests.ThrowingProxy>();
        Assert.Null(await new SalesAcceptedReturnHost(broken, stocks).ReadAsync(Company, [Shipment]));
    }

    // 10 pieces weighing 120 kg came back, 5 pieces of 60 kg were accepted: the sales line counts pieces, so 5 is the limit, not 60.
    [Fact]
    public async Task A_return_of_goods_sold_by_the_piece_counts_accepted_pieces_and_is_unreadable_without_them()
    {
        var item = Physical(10m, LogisticsQuantityUnit.Piece);
        item.Approve(1, "SENTETIK-second", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), At);
        var returns = DispatchProxy.Create<ILogisticsCustomerReturnStoreV1, ReturnsProxy>();
        ((ReturnsProxy)returns).Items = [item];
        var stocks = DispatchProxy.Create<IInventoryCustomerReturnStockReadPortV1, StockProxy>();
        ((StockProxy)stocks).Known = item.Id;
        ((StockProxy)stocks).AcceptedKg = "60";
        ((StockProxy)stocks).AcceptedPieces = 5;

        Assert.Equal(5m, Assert.Single((await new SalesAcceptedReturnHost(returns, stocks).ReadAsync(Company, [Shipment]))!).Quantity);

        ((StockProxy)stocks).AcceptedPieces = null;
        Assert.Null(await new SalesAcceptedReturnHost(returns, stocks).ReadAsync(Company, [Shipment]));
    }

    private static CustomerReturn Physical(decimal quantity = 1000m, LogisticsQuantityUnit unit = LogisticsQuantityUnit.Kilogram) => CustomerReturn.Request(Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Shipment, Guid.NewGuid(), Guid.NewGuid(), Unit,
        LogisticsQuantity.Positive(quantity, unit), LogisticsQuantity.Positive(quantity, unit),
        "SENTETIK reason", "SENTETIK-first", At, At);

    public class ReturnsProxy : DispatchProxy
    {
        public IReadOnlyList<CustomerReturn> Items { get; set; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Task.FromResult(Items);
    }

    public class StockProxy : DispatchProxy
    {
        public Guid Known { get; set; }
        public string AcceptedKg { get; set; } = "700";
        public int? AcceptedPieces { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Task.FromResult((Guid)args![1]! == Known
            ? new InventoryCustomerReturnStockV1(Known, Shipment, Guid.NewGuid(), Guid.NewGuid(), "SENTETIK", Product,
                Guid.NewGuid(), At, "1000", null, "0", null, AcceptedKg, AcceptedPieces, "300", null, "0", null, "300", null, "2", [])
            : null);
    }
}
