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
            "other-material" => order with { Materials = [order.Materials.First()] },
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
        var outside = Assert.Single(world.Writer.Outside)!;
        Assert.Equal(InventoryTransferDestinationPurposeV1.Subcontractor, outside.Purpose);
        Assert.Same(world.SubcontractOrders.Order!.Materials, outside.OrderMaterials);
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
        Assert.Null(Assert.Single(world.Writer.Outside));
    }

    [Theory]
    [InlineData(InventoryTransferDestinationPurposeV1.Undecided, false, true, 409, InventoryTransferSubcontractCodesV1.DestinationPurposeUndecided)]
    [InlineData(InventoryTransferDestinationPurposeV1.Undecided, true, true, 409, InventoryTransferSubcontractCodesV1.DestinationPurposeUndecided)]
    [InlineData(InventoryTransferDestinationPurposeV1.Subcontractor, false, true, 422, InventoryTransferSubcontractCodesV1.OrderRequired)]
    [InlineData(InventoryTransferDestinationPurposeV1.Storage, true, true, 422, InventoryTransferSubcontractCodesV1.OrderMismatch)]
    [InlineData(InventoryTransferDestinationPurposeV1.Storage, false, false, 422, InventoryTransferSubcontractCodesV1.StorageOwnGoodsOnly)]
    [InlineData(InventoryTransferDestinationPurposeV1.Internal, false, true, 503, InventoryTransferCodesV1.Unavailable)]
    [InlineData(null, false, true, 503, InventoryTransferCodesV1.Unavailable)]
    public async Task The_kind_on_the_external_warehouse_card_decides_and_a_refusal_records_nothing(
        InventoryTransferDestinationPurposeV1? purpose, bool withOrder, bool ownGoods, int status, string code)
    {
        var world = new CommandWorld().Dispatchable();
        world.Destination.Purpose = purpose;
        world.Reader.OwnGoods = ownGoods;

        await Refused(world.Service().DispatchAsync(world.Reader.Result!.TransferId,
            DispatchRequest() with { SubcontractOrderId = withOrder ? SubcontractOrder : null }, Transport("actor")), status, code);

        Assert.Equal((Company, world.Reader.Result.DestinationLocationId), Assert.Single(world.Destination.PurposeReads));
        Assert.Empty(world.Writer.DispatchBindings);
        Assert.Empty(world.Writer.RecordedRefusals);
    }

    [Fact]
    public async Task Own_goods_leave_for_a_storage_warehouse_without_an_order()
    {
        var world = new CommandWorld().Dispatchable();
        world.Destination.Purpose = InventoryTransferDestinationPurposeV1.Storage;

        await world.Service().DispatchAsync(world.Reader.Result!.TransferId, DispatchRequest() with { SubcontractOrderId = null },
            Transport("actor"));

        Assert.Equal(world.Reader.Result.Lines.Select(line => line.LabelId), world.Reader.OwnGoodsReads);
        Assert.Empty(world.SubcontractOrders.Reads);
        Assert.Equal(InventoryTransferDestinationPurposeV1.Storage, Assert.Single(world.Writer.Outside)!.Purpose);
    }

    [Fact]
    public async Task An_unreadable_warehouse_card_stops_the_goods()
    {
        var world = new CommandWorld().Dispatchable();
        world.Destination.PurposeFails = true;

        await Refused(world.Service().DispatchAsync(world.Reader.Result!.TransferId, DispatchRequest(), Transport("actor")), 503,
            InventoryTransferCodesV1.Unavailable);

        Assert.Empty(world.Writer.DispatchBindings);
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

    [Fact]
    public async Task The_kilograms_are_shown_from_the_order_before_anything_leaves()
    {
        var world = new CommandWorld().Dispatchable();
        var id = world.Reader.Result!.TransferId;
        var shown = new InventorySubcontractShipmentV1(id, "1", SubcontractOrder, InventorySubcontractShipmentOutcomesV1.WithinOrder, "0", [], [], []);
        world.Reader.Shipment = () => shown;

        Assert.Same(shown, await world.Service().PreviewAsync(id, SubcontractOrder));

        var read = Assert.Single(world.Reader.ShipmentReads);
        Assert.Equal((id, SubcontractOrder), (read.TransferId, read.OrderId));
        Assert.Same(world.SubcontractOrders.Order!.Materials, read.Materials);
        Assert.Empty(world.Writer.DispatchBindings);
    }

    [Theory]
    [InlineData("own-warehouse", 422, InventoryTransferSubcontractCodesV1.OrderMismatch)]
    [InlineData("not-open", 409, InventoryTransferSubcontractCodesV1.OrderNotOpen)]
    [InlineData("gone", 404, InventoryTransferCodesV1.TransferNotFound)]
    [InlineData("store-refusal", 409, InventoryTransferCodesV1.TransferStateConflict)]
    [InlineData("store-fault", 503, InventoryTransferCodesV1.Unavailable)]
    [InlineData("forbidden", 403, InventoryTransferCodesV1.Forbidden)]
    public async Task The_kilograms_are_not_shown_when_the_order_the_transfer_or_the_right_is_missing(string fault, int status, string code)
    {
        var world = new CommandWorld().Dispatchable();
        if (fault == "own-warehouse") world.Reader.Result = world.Reader.Result! with { DestinationCustodianKind = "Company", DestinationCustodianId = Company };
        if (fault == "not-open") world.SubcontractOrders.Order = world.SubcontractOrders.Order! with { IsOpen = false };
        if (fault == "store-refusal") world.Reader.Shipment = () => throw new InventoryTransferException(409, InventoryTransferCodesV1.TransferStateConflict);
        if (fault == "store-fault") world.Reader.Shipment = () => throw new InvalidOperationException("SENTETIK");
        if (fault == "forbidden") world.Authority.Granted = false;

        await Refused(world.Service().PreviewAsync(world.Reader.Result!.TransferId, SubcontractOrder), status, code);
    }

    [Theory]
    [InlineData("Company")]
    [InlineData("Counterparty")]
    public async Task An_excess_statement_without_an_order_is_refused(string destination)
    {
        var world = new CommandWorld().Dispatchable();
        world.Reader.Result = world.Reader.Result! with { DestinationCustodianKind = destination };

        await Refused(world.Service().DispatchAsync(world.Reader.Result.TransferId,
            DispatchRequest() with { SubcontractOrderId = null, WholeCoilExcess = new("400", true, true, "SENTETIK") }, Transport("actor")), 400,
            InventoryTransferCodesV1.ValidationFailed);

        Assert.Empty(world.Writer.DispatchBindings);
    }

    [Fact]
    public void The_coil_excess_migration_only_adds_its_table_and_its_Down_refuses_first()
    {
        var migration = new AddTransferCoilExcesses();

        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("TransferCoilExcesses", table.Name);
        Assert.Equal(InventoryDbContext.TransferCoilExcessCheck, Assert.Single(table.CheckConstraints).Sql);
        Assert.All(migration.UpOperations.Skip(1), operation => Assert.IsType<CreateIndexOperation>(operation));
        Assert.Contains("THROW 52718", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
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
