using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>URT-D15/D17, ALS-D158: goods leave for an outside party only on its approved and open subcontract order.</summary>
public sealed partial class InventoryTransferTests
{
    private static readonly Guid SubcontractOrder = Guid.Parse("71000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData("no-order", 422, InventoryTransferSubcontractCodesV1.OrderRequired)]
    [InlineData("not-found", 422, InventoryTransferSubcontractCodesV1.OrderNotFound)]
    [InlineData("draft", 409, InventoryTransferSubcontractCodesV1.OrderNotOpen)]
    [InlineData("cancelled", 409, InventoryTransferSubcontractCodesV1.OrderNotOpen)]
    [InlineData("other-subcontractor", 422, InventoryTransferSubcontractCodesV1.OrderMismatch)]
    [InlineData("other-material", 422, InventoryTransferSubcontractCodesV1.OrderMismatch)]
    [InlineData("other-order-answered", 503, InventoryTransferCodesV1.Unavailable)]
    [InlineData("unreadable", 503, InventoryTransferCodesV1.Unavailable)]
    [InlineData("no-port", 503, InventoryTransferCodesV1.Unavailable)]
    public async Task Goods_do_not_leave_for_a_subcontractor_without_its_approved_open_order(string fault, int status, string code)
    {
        var world = new CommandWorld { WithSubcontractOrders = fault != "no-port" }.Dispatchable();
        var order = world.SubcontractOrders.Order!;
        world.SubcontractOrders.Order = fault switch
        {
            "not-found" => null,
            "draft" => order with { IsApproved = false, IsOpen = false },
            "cancelled" => order with { IsApproved = true, IsOpen = false },
            "other-subcontractor" => order with { SubcontractorPartyId = Guid.NewGuid() },
            "other-material" => order with { MaterialLabelIds = [order.MaterialLabelIds.First()] },
            "other-order-answered" => order with { OrderId = Guid.NewGuid() },
            _ => order,
        };
        world.SubcontractOrders.Fails = fault == "unreadable";
        var request = DispatchRequest() with { SubcontractOrderId = fault == "no-order" ? null : SubcontractOrder };

        await Refused(world.Service().DispatchAsync(world.Reader.Result!.TransferId, request, Transport("actor")), status, code);

        Assert.Empty(world.Writer.DispatchBindings);
        Assert.Empty(world.Writer.RecordedRefusals);
    }

    [Fact]
    public async Task Goods_leave_for_a_subcontractor_on_its_approved_open_order()
    {
        var world = new CommandWorld().Dispatchable();

        await world.Service().DispatchAsync(world.Reader.Result!.TransferId, DispatchRequest(), Transport("actor"));

        Assert.Equal((Company, SubcontractOrder), Assert.Single(world.SubcontractOrders.Reads));
        Assert.Single(world.Writer.DispatchBindings);
    }

    [Fact]
    public async Task A_transfer_between_own_warehouses_needs_no_order_and_refuses_one()
    {
        var world = new CommandWorld().Dispatchable();
        world.Reader.Result = world.Reader.Result! with { DestinationCustodianKind = "Company", DestinationCustodianId = Company };
        var id = world.Reader.Result.TransferId;

        await world.Service().DispatchAsync(id, DispatchRequest() with { SubcontractOrderId = null }, Transport("actor"));
        await Refused(world.Service().DispatchAsync(id, DispatchRequest(), Transport("actor")), 400,
            InventoryTransferCodesV1.ValidationFailed);

        Assert.Empty(world.SubcontractOrders.Reads);
        Assert.Single(world.Writer.DispatchBindings);
    }

    [Fact]
    public void The_subcontract_order_migration_adds_one_nullable_column_and_its_Down_refuses_first()
    {
        var migration = new AddTransferSubcontractOrder();

        var column = Assert.Single(migration.UpOperations.OfType<AddColumnOperation>());
        Assert.Equal(("TransferDispatches", "SubcontractOrderId", true), (column.Table, column.Name, column.IsNullable));
        Assert.Equal(InventoryDbContext.TransferDispatchSubcontractOrderCheck,
            Assert.Single(migration.UpOperations.OfType<AddCheckConstraintOperation>()).Sql);
        Assert.Equal(2, migration.UpOperations.Count);
        Assert.Contains("THROW 52681", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
    }

    private sealed class TestSubcontractOrders : IInventorySubcontractOrderReadPortV1
    {
        public InventorySubcontractOrderV1? Order { get; set; }
        public bool Fails { get; set; }
        public List<(Guid CompanyId, Guid OrderId)> Reads { get; } = [];

        public Task<InventorySubcontractOrderV1?> ReadAsync(Guid companyId, Guid orderId, CancellationToken cancellationToken = default)
        {
            Reads.Add((companyId, orderId));
            return Fails ? throw new InvalidOperationException("SENTETIK") : Task.FromResult(Order);
        }
    }
}
