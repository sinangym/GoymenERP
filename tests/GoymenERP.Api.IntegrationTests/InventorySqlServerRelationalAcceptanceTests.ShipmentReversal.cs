using System.Data.Common;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-081 step 1: the reversing stock entry of a cancelled definite shipment, on real SQL.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cancelled_shipment_puts_the_stock_the_allocation_and_the_cost_back_exactly_once()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(3));
        var metadata = Metadata(run);
        var labelId = shipment.Request.LabelId;
        Assert.Equal(90m, await ReversalLabelKgAsync(run, labelId));

        var result = await ReverseShipmentAsync(run, request, metadata);
        var replay = await ReverseShipmentAsync(run, request with { OccurredAtUtc = At.AddHours(4) }, metadata);
        var again = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request with { CancellationId = Guid.NewGuid(), MovementId = Guid.NewGuid() }, Metadata(run)));

        Assert.False(result.IsReplay);
        Assert.Equal(result with { IsReplay = true }, replay);
        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.AlreadyReversed), (again.Status, again.Code));
        Assert.Equal(100m, await ReversalLabelKgAsync(run, labelId));
        await using var reads = run.Context(CompanyA);
        var allocation = await reads.Allocations.AsNoTracking().SingleAsync(row => row.Id == shipment.Request.AllocationId);
        Assert.Equal((10m, 10m, 1), (allocation.AllocatedKg, allocation.RemainingKg, allocation.Status));
        var stamp = await reads.MovementCostStamps.AsNoTracking().SingleAsync(row => row.MovementId == request.MovementId
            && row.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira);
        Assert.Equal((shipment.Request.MovementId, 15m), (stamp.SourceIssueMovementId, stamp.UnitCostPerKg));
        Assert.Equal(1, await reads.OutboxMessages.CountAsync(row => row.EventType == InventoryDefiniteShipmentReversalOutboxV1.EventType));
        var cost = await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, shipment.Request.ShipmentId);
        Assert.NotEqual(InventoryShipmentCostReadOutcomeV1.Available, cost.Outcome);
    }

    [SqlServerFact]
    public async Task A_shipment_whose_label_moved_afterwards_or_of_another_company_is_not_reversed()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var request = new InventoryDefiniteShipmentReversalRequestV1(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(),
            Guid.NewGuid(), At.AddHours(5));

        var unknown = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request with { ShipmentId = Guid.NewGuid() }, Metadata(run)));
        Assert.Equal((404, InventoryDefiniteShipmentReversalCodesV1.InvalidReference), (unknown.Status, unknown.Code));

        await using (var owner = run.Store(CompanyA))
        {
            var label = (await owner.Store.FindLabelAsync(shipment.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new StockOwner(StockPartyKind.Company, CompanyA),
                new StockCustodian(StockPartyKind.Company, CompanyA), shipment.LocationId, label, BlockState.Free);
            await owner.Store.RecordMovementAsync(new StockMovement(Guid.NewGuid(), CompanyA, StockMovementKind.CountAdjustment,
                At.AddHours(4), new StockSourceReference("synthetic.count", Guid.NewGuid()),
                [new StockMovementLine(position, StockDirection.Out, Kilograms.Positive(1m))], CostResult.NotCalculated), Metadata(run));
        }

        var moved = await Assert.ThrowsAsync<InventoryDefiniteShipmentReversalException>(() =>
            ReverseShipmentAsync(run, request, Metadata(run)));
        Assert.Equal((409, InventoryDefiniteShipmentReversalCodesV1.StockMoved), (moved.Status, moved.Code));
        Assert.Equal(89m, await ReversalLabelKgAsync(run, shipment.Request.LabelId));
    }

    [SqlServerFact]
    public async Task The_shipment_reversal_migrations_Down_refuses_while_a_reversal_exists()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        var guard = Assert.IsType<SqlOperation>(new AddDefiniteShipmentReversalMovementKind().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        await ReverseShipmentAsync(run, new(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3)),
            Metadata(run));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52631, refused.Number);
    }

    private static async Task<decimal> ReversalLabelKgAsync(Run run, Guid labelId)
    {
        await using var reads = run.Context(CompanyA);
        return await reads.Balances.AsNoTracking().Where(row => row.LabelId == labelId).SumAsync(row => row.QuantityKg);
    }

    private static async Task<InventoryDefiniteShipmentReversalResultV1> ReverseShipmentAsync(Run run,
        InventoryDefiniteShipmentReversalRequestV1 request, InventoryCommandMetadata metadata)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var participant = await InventoryDefiniteShipmentReversalParticipant.EnlistAsync(connection, transaction,
            CompanyA, Settings(run, CompanyA));
        var result = await participant.StageAsync(request, metadata);
        await transaction.CommitAsync();
        return result;
    }
}
