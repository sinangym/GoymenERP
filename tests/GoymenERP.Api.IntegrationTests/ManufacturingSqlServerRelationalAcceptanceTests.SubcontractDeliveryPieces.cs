using System.Data;
using System.Globalization;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Piece_tracked_subcontract_delivery_takes_the_entered_pieces_and_refuses_a_missing_count()
    {
        await using var run = await StartManufacturingInventoryRunAsync(); var seed = await SeedSubcontractDeliveryHostAsync(run, "SYN-S3-PIECES");
        // Synthetic: the produced label is made piece tracked (8 pieces in stock) for this acceptance.
        await run.ScalarAsync<int>($"UPDATE inventory.Balances SET PieceCount = 8 WHERE LabelId = '{seed.Output.LabelId}' AND QuantityKg > 0; SELECT 1");
        await using var scope = SubcontractHostScope.Create(run, seed.Party, seed.Account);
        var command = await scope.CommandAsync(seed);
        var created = await scope.Host.CreateAsync(command, new("s3p-create", "SENTETIK-s3p-create", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3p-issue"), S3Hash("s3p-issue"), LogisticsCommands.IssueV1, created.InstructionId,
            (value, now) => value.Issue(long.Parse(created.Version, CultureInfo.InvariantCulture), now), new("logistics.loading-instruction.issued.v1", "Issue", "SENTETIK"));
        var issued = await scope.Host.ReadAsync(created.InstructionId);
        await scope.Host.LoadAsync(created.InstructionId, command.Lines[0].LineId, new(issued.Version, Guid.NewGuid(), "80", "Measured"),
            new("s3p-load", "SENTETIK-s3p-load", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3p-weigh"), S3Hash("s3p-weigh"), LogisticsCommands.RecordWeighingV1, created.InstructionId,
            (value, now) => value.RecordWeighing(value.Version, Guid.NewGuid(), WeighingDirection.TareFirst, S3Kg(100), S3Kg(180), run.Actor.ToString("D"), now), new("logistics.loading-instruction.weighed.v1", "Weigh", "SENTETIK"));
        var current = await scope.Host.ReadAsync(created.InstructionId); var line = Assert.Single(current.Lines);
        Assert.Equal(8, line.LabelPieces);
        var shipment = new SubcontractDeliveryShipmentLineV1(line.LineId, Guid.NewGuid(), Guid.NewGuid(), line.AllocationVersion!, line.LabelVersion!,
            line.Source.SalesOrderId, line.Source.SalesOrderLineId, line.Source.ManufacturingOrderId, line.Source.OutputFactId, line.Source.LabelId);

        var missing = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => scope.Host.ShipAsync(created.InstructionId,
            new(current.Version, At.AddHours(2), [shipment]), new("s3p-missing", "SENTETIK-s3p-missing", null, At)));
        Assert.Equal(422, missing.Status);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM inventory.Movements WHERE Id = '{shipment.MovementId}'"));

        var shipped = await scope.Host.ShipAsync(created.InstructionId, new(current.Version, At.AddHours(2), [shipment with { PieceCount = 8 }]),
            new("s3p-ship", "SENTETIK-s3p-ship", null, At));
        Assert.Equal("80", Assert.Single(shipped.Lines).ShippedKg);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COALESCE(SUM(PieceCount),0) FROM inventory.Balances WHERE LabelId = '{seed.Output.LabelId}'"));
        Assert.Equal(8, await run.ScalarAsync<int>($"SELECT SUM(PieceCount) FROM logistics.LoadingShares WHERE InstructionId = '{created.InstructionId}' AND Kind = 2"));
    }

    [SqlServerFact]
    public async Task Pieces_counted_at_the_production_receipt_reach_the_subcontract_shipment()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await SeedSubcontractDeliveryHostAsync(run, "SYN-S3-TRACE", pieces: new GoymenERP.Modules.Manufacturing.Domain.Orders.OutputPieces(
            new(8), new(10m, "SENTETIK-source")));
        // No test write to the stock: the count comes from the production receipt's own entry.
        Assert.Equal(8, await run.ScalarAsync<int>($"SELECT SUM(PieceCount) FROM inventory.Balances WHERE LabelId = '{seed.Output.LabelId}'"));
        await using var scope = SubcontractHostScope.Create(run, seed.Party, seed.Account);
        var command = await scope.CommandAsync(seed);
        var created = await scope.Host.CreateAsync(command, new("s3t-create", "SENTETIK-s3t-create", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3t-issue"), S3Hash("s3t-issue"), LogisticsCommands.IssueV1, created.InstructionId,
            (value, now) => value.Issue(long.Parse(created.Version, CultureInfo.InvariantCulture), now), new("logistics.loading-instruction.issued.v1", "Issue", "SENTETIK"));
        var issued = await scope.Host.ReadAsync(created.InstructionId);
        await scope.Host.LoadAsync(created.InstructionId, command.Lines[0].LineId, new(issued.Version, Guid.NewGuid(), "80", "Measured"),
            new("s3t-load", "SENTETIK-s3t-load", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3t-weigh"), S3Hash("s3t-weigh"), LogisticsCommands.RecordWeighingV1, created.InstructionId,
            (value, now) => value.RecordWeighing(value.Version, Guid.NewGuid(), WeighingDirection.TareFirst, S3Kg(100), S3Kg(180), run.Actor.ToString("D"), now), new("logistics.loading-instruction.weighed.v1", "Weigh", "SENTETIK"));
        var current = await scope.Host.ReadAsync(created.InstructionId); var line = Assert.Single(current.Lines);
        Assert.Equal(8, line.LabelPieces);
        var shipment = new SubcontractDeliveryShipmentLineV1(line.LineId, Guid.NewGuid(), Guid.NewGuid(), line.AllocationVersion!, line.LabelVersion!,
            line.Source.SalesOrderId, line.Source.SalesOrderLineId, line.Source.ManufacturingOrderId, line.Source.OutputFactId, line.Source.LabelId);

        var missing = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => scope.Host.ShipAsync(created.InstructionId,
            new(current.Version, At.AddHours(2), [shipment]), new("s3t-missing", "SENTETIK-s3t-missing", null, At)));
        Assert.Equal(422, missing.Status);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COUNT(*) FROM inventory.Movements WHERE Id = '{shipment.MovementId}'"));

        var shipped = await scope.Host.ShipAsync(created.InstructionId, new(current.Version, At.AddHours(2), [shipment with { PieceCount = 8 }]),
            new("s3t-ship", "SENTETIK-s3t-ship", null, At));
        Assert.Equal("80", Assert.Single(shipped.Lines).ShippedKg);
        Assert.Equal(0, await run.ScalarAsync<int>($"SELECT COALESCE(SUM(PieceCount),0) FROM inventory.Balances WHERE LabelId = '{seed.Output.LabelId}'"));
        Assert.Equal(8, await run.ScalarAsync<int>($"SELECT SUM(PieceCount) FROM logistics.LoadingShares WHERE InstructionId = '{created.InstructionId}' AND Kind = 2"));
    }
}
