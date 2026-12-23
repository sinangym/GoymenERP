using System.Data.Common;
using System.Globalization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryPurchaseInvoiceCancellationCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>YOL-D153, the part that needs no open decision: a cancelled invoice whose whole difference is still in the stock.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cancelled_invoice_returns_the_untouched_average_exactly_and_its_corrected_invoice_takes_the_same_goods()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 4m, 50.0003m);
        await ApplyInvoiceCost(run, wrong);
        Assert.Equal((4m, 12.5001m), await AverageAsync(run, receipt));
        var request = CancellationOf(wrong);

        var result = await CancelInvoiceCostAsync(run, request);
        var replay = await CancelInvoiceCostAsync(run, request);

        Assert.False(result.IsReplay);
        Assert.True(replay.IsReplay);
        var position = Assert.Single(result.Positions);
        Assert.Equal((12.5001m, 10m), (position.AverageCostPerKgBefore, position.AverageCostPerKgAfter));
        Assert.Equal((4m, 10m), await AverageAsync(run, receipt));
        await ApplyInvoiceCost(run, wrong);
        Assert.Equal((4m, 10m), await AverageAsync(run, receipt));
        var again = await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
            CancelInvoiceCostAsync(run, request with { CancellationId = Guid.NewGuid() }));
        Assert.Equal((409, Codes.AlreadyCancelled), (again.Status, again.Code));

        await ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 4m, 48m));

        Assert.Equal((4m, 12m), await AverageAsync(run, receipt));
        await using var verify = run.Context(CompanyA);
        Assert.Equal(2, await verify.PurchaseInvoiceCostApplications.CountAsync());
        Assert.Single(await verify.PurchaseInvoiceReceiptCostEffects.ToListAsync());
        Assert.Equal(2, await verify.PurchaseInvoiceReceiptCostEffects.IgnoreQueryFilters().CountAsync());
        Assert.Equal(4m, await verify.Balances.Where(row => row.LabelId == receipt.LabelId).SumAsync(row => row.QuantityKg));
        Assert.False(await verify.OutboxMessages.AnyAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType));
    }

    [SqlServerFact]
    public async Task A_cancelled_invoice_leaves_a_later_receipt_and_another_invoice_in_the_average()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 2m, 40m);
        await ApplyInvoiceCost(run, wrong);
        Assert.Equal((4m, 15m), await AverageAsync(run, receipt));
        await ApplyInvoiceCost(run, InvoiceCostEvent(receipt, 2m, 24m));
        Assert.Equal((4m, 16m), await AverageAsync(run, receipt));
        await SeedInvoiceCostReceipt(run, 10m);
        Assert.Equal((8m, 13m), await AverageAsync(run, receipt));

        await CancelInvoiceCostAsync(run, CancellationOf(wrong));

        // 4 kg at 10 and 4 kg at 11 (its second half invoiced at 12): 84 / 8.
        Assert.Equal((8m, 10.5m), await AverageAsync(run, receipt));
    }

    [SqlServerFact]
    public async Task An_invoice_is_not_cancelled_after_goods_left_and_nothing_is_written()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCost(run, wrong);
        await ShipInvoicedGoodsAsync(run, receipt, 1m);

        await AssertCancellationRefusedAsync(run, wrong, Codes.GoodsLeft);

        Assert.Equal((3m, 15m), await AverageAsync(run, receipt));
    }

    [SqlServerFact]
    public async Task Goods_that_left_are_found_by_the_average_versions_when_the_recorded_times_disagree()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCostAtAsync(run, wrong, new AheadClock());
        await ShipInvoicedGoodsAsync(run, receipt, 1m);

        await AssertCancellationRefusedAsync(run, wrong, Codes.StockCostChanged);

        Assert.Equal((3m, 15m), await AverageAsync(run, receipt));
    }

    [SqlServerFact]
    public async Task An_invoice_is_not_cancelled_when_its_difference_went_to_sold_goods_or_it_gave_the_first_cost()
    {
        await using (var run = await Run.StartAsync())
        {
            var receipt = await SeedInvoiceCostReceipt(run, 10m);
            await ShipInvoicedGoodsAsync(run, receipt, 4m);
            var wrong = InvoiceCostEvent(receipt, 4m, 60m);
            await ApplyInvoiceCost(run, wrong);
            await AssertCancellationRefusedAsync(run, wrong, Codes.DifferenceNotInStock);
        }

        await using (var run = await Run.StartAsync())
        {
            var receipt = await SeedInvoiceCostReceipt(run, null);
            var first = InvoiceCostEvent(receipt, 4m, 60m);
            await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
            await AssertCancellationRefusedAsync(run, first, Codes.FirstCost);
            Assert.Equal((4m, 15m), await AverageAsync(run, receipt));
        }
    }

    [SqlServerFact]
    public async Task An_invoice_the_stock_has_not_taken_yet_or_of_another_company_is_not_cancelled()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var invoice = InvoiceCostEvent(receipt, 4m, 60m);
        await AssertCancellationRefusedAsync(run, invoice, Codes.CostNotApplied);
        await ApplyInvoiceCost(run, invoice);

        var foreign = await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
            CancelInvoiceCostAsync(run, CancellationOf(invoice) with { CompanyId = CompanyB }, CompanyB));

        Assert.Equal(Codes.CostNotApplied, foreign.Code);
        Assert.Equal((4m, 15m), await AverageAsync(run, receipt));
    }

    [SqlServerFact]
    public async Task The_invoice_cost_reversal_migrations_Down_passes_when_empty_and_refuses_while_a_reversal_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseInvoiceCostReversals().DownOperations[0]).Sql;
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCost(run, wrong);
        await run.ExecuteAsync(guard);
        await CancelInvoiceCostAsync(run, CancellationOf(wrong));

        Assert.Equal(52715, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        await using var verify = run.Context(CompanyA);
        Assert.Single(await verify.PurchaseInvoiceCostReversals.ToListAsync());
    }

    private static InventoryPurchaseInvoiceCancellationRequestV1 CancellationOf(WorkInboxEventV1 finalized)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var source = InventoryPurchaseInvoiceCostSourceReaderV1.Read(finalized, company);
        return new(CompanyA, Guid.NewGuid(), source.InvoiceId, source.InvoiceVersion, finalized.EventId, source.AdmissionId,
            new DateOnly(2026, 10, 9), "SENTETIK hatali tutar");
    }

    private static async Task<InventoryPurchaseInvoiceCancellationResultV1> CancelInvoiceCostAsync(Run run,
        InventoryPurchaseInvoiceCancellationRequestV1 request, Guid? company = null)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        await using var inventory = await InventoryPurchaseInvoiceCancellationParticipant.EnlistAsync(connection, transaction, company ?? CompanyA);
        var result = await inventory.StageAsync(request, Metadata(run));
        await transaction.CommitAsync();
        return result;
    }

    /// <summary>The owner commits even after the refusal, so the assertion proves that the participant itself wrote nothing.</summary>
    private static async Task AssertCancellationRefusedAsync(Run run, WorkInboxEventV1 finalized, string code)
    {
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using (var transaction = (DbTransaction)await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryPurchaseInvoiceCancellationParticipant.EnlistAsync(connection, transaction, CompanyA);
            var refused = await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() =>
                inventory.StageAsync(CancellationOf(finalized), Metadata(run)));
            Assert.Equal((409, code), (refused.Status, refused.Code));
            await transaction.CommitAsync();
        }

        await using var verify = run.Context(CompanyA);
        Assert.False(await verify.PurchaseInvoiceCostReversals.AnyAsync());
    }

    private static async Task ShipInvoicedGoodsAsync(Run run, InventoryGoodsReceiptRequestV1 receipt, decimal kilograms)
    {
        await using var owner = run.Store(CompanyA);
        var label = (await owner.Labels.FindLabelAsync(receipt.LabelId))!;
        await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
            new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
            Out(Position(CompanyA, receipt.LocationId, label, BlockState.Free), kilograms)), Metadata(run));
    }

    private static async Task ApplyInvoiceCostAtAsync(Run run, WorkInboxEventV1 envelope, TimeProvider clock)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        await using var db = new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString).Options, company);
        await new InventoryPurchaseInvoiceCostStoreV1(db, company, scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(),
            scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>(), clock).ApplyAsync(envelope);
    }

    private static async Task<(decimal QuantityKg, decimal AverageCostPerKg)> AverageAsync(Run run, InventoryGoodsReceiptRequestV1 receipt)
    {
        await using var verify = run.Context(CompanyA);
        var row = await verify.AverageCostLedger.SingleAsync(item => item.ProductId == receipt.ProductId && item.LocationId == receipt.LocationId);
        return (row.QuantityKg!.Value, row.AverageCostPerKg!.Value);
    }

    private sealed class AheadClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => System.GetUtcNow().AddHours(1);
    }
}
