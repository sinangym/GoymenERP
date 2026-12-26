using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryPurchaseInvoiceCancellationCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>YOL-D253, a cancelled invoice whose whole difference is still in the stock; SAT-D544: one whose goods were sold.</summary>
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
    public async Task An_invoice_cancellation_chosen_as_the_deadlock_victim_answers_a_conflict_and_applies_once_on_retry()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        var wrong = InvoiceCostEvent(receipt, 4m, 48m);
        await ApplyInvoiceCost(run, wrong);
        var request = CancellationOf(wrong);

        var refused = await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() => SqlLockRace.AsVictimAsync(run.Factory.DatabaseConnectionString,
            "UPDATE inventory.AverageCostLedger SET UpdatedAtUtc = UpdatedAtUtc WHERE LocationId = @id", receipt.LocationId,
            "SELECT InvoiceId FROM inventory.PurchaseInvoiceCostApplications WITH (XLOCK, ROWLOCK) WHERE InvoiceId = @id", request.InvoiceId,
            () => CancelInvoiceCostAsync(run, request)));
        Assert.Equal((409, Codes.ConcurrentChange), (refused.Status, refused.Code));
        Assert.True(SqlLockRace.CarriesVictim(refused));
        Assert.Equal((4m, 12m), await AverageAsync(run, receipt));

        Assert.False((await CancelInvoiceCostAsync(run, request)).IsReplay);
        Assert.True((await CancelInvoiceCostAsync(run, request)).IsReplay);
        Assert.Equal((4m, 10m), await AverageAsync(run, receipt));
        await using var verify = run.Context(CompanyA);
        Assert.Equal(1, await verify.PurchaseInvoiceCostReversals.CountAsync());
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

    /// <summary>SAT-D544, example a: 1.000 kg, 480 instead of 48 TL/kg, 700 kg sold, the earlier cost was 48.</summary>
    [CounterpartySqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_invoice_returns_the_rest_to_its_earlier_cost_and_corrects_the_sold_part_apart(bool clocksDisagree)
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddShipmentCostCorrections().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var receipt = await SeedInvoiceCostReceipt(run, 48m, documentsComplete: true, quantity: "1000");
        var wrong = InvoiceCostEvent(receipt, 1000m, 480_000m);
        // The average's versions tell what was sold after the invoice; a clock may not.
        if (clocksDisagree) await ApplyInvoiceCostAtAsync(run, wrong, new AheadClock()); else await ApplyInvoiceCost(run, wrong);
        var sale = await ShipReceiptAsync(run, receipt, 700m, 700m);
        Assert.Equal((300m, 480m), await AverageAsync(run, receipt));
        var request = CancellationOf(wrong);

        var result = await CancelInvoiceCostAsync(run, request);
        var replay = await CancelInvoiceCostAsync(run, request);

        Assert.Equal((300m, 48m), await AverageAsync(run, receipt));
        Assert.True(replay.IsReplay);
        Assert.Equal(-129_600m, Exact(Assert.Single(result.Positions).PoolValueEffect.Value()));
        var corrected = Assert.Single(result.Shipments!);
        Assert.Equal((sale.ShipmentId, sale.MovementId, 1, 480m, 48m, -302_400m), (corrected.ShipmentId, corrected.MovementId, corrected.Sequence,
            corrected.PreviousUnitCostPerKg, corrected.UnitCostPerKg, Exact(corrected.CostOfSalesAdjustment.Value())));
        var announced = Assert.Single(await ReversedCostsAsync(run));
        Assert.Equal((result.CostOfSalesEventId, request.CancellationId, (Guid?)wrong.EventId, -129_600m, (Guid?)null, 0m), (announced.EventId,
            announced.CancellationId, announced.InvoiceCostEventId, Exact(announced.StockValueEffect.Value()), announced.ReversedCostDifferenceEventId,
            Exact(announced.ReversedCostDifferenceEffect.Value())));
        Assert.Equal(corrected, Assert.Single(announced.Shipments));
        Assert.Equal(52721, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        await using (var reads = run.Context(CompanyA))
        {
            var cost = await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, sale.ShipmentId);
            Assert.Null(cost.LateCompletion);
            Assert.Equal(corrected, Assert.Single(cost.Corrections!));
            Assert.Empty((await WaitingCostsAsync(reads, CompanyA))!.Items);
        }

        // The right invoice agrees with the earlier cost: nothing is corrected a second time.
        var right = InvoiceCostEvent(receipt, 1000m, 48_000m);
        await ApplyInvoiceCost(run, right);
        await ApplyInvoiceCost(run, right);
        await ApplyInvoiceCost(run, wrong);
        Assert.Equal((300m, 48m), await AverageAsync(run, receipt));
        await using var verify = run.Context(CompanyA);
        Assert.Equal(1, await verify.ShipmentCostCorrections.CountAsync());
        Assert.Single(await ReversedCostsAsync(run));
    }

    /// <summary>SAT-D544, example b: no earlier cost, 400 kg sold at 480, then 100 kg more while the right cost, 48, is not known.</summary>
    [SqlServerFact]
    public async Task Goods_whose_only_cost_was_cancelled_wait_with_their_sales_until_the_right_invoice_comes()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, null, documentsComplete: true, quantity: "1000");
        var wrong = InvoiceCostEvent(receipt, 1000m, 480_000m);
        await ApplyInvoiceCostCore(run, wrong, new FirstCostPrerequisites());
        var first = await ShipReceiptAsync(run, receipt, 400m, 400m);

        var result = await CancelInvoiceCostAsync(run, CancellationOf(wrong));

        Assert.Equal((-288_000m, -192_000m), (Exact(Assert.Single(result.Positions).PoolValueEffect.Value()),
            Exact(Assert.Single(result.Shipments!).CostOfSalesAdjustment.Value())));
        Assert.Null(result.Shipments![0].UnitCostPerKg);
        var second = await ShipReceiptAsync(run, receipt, 100m, 100m);
        await using (var reads = run.Context(CompanyA))
        {
            var waiting = (await WaitingCostsAsync(reads, CompanyA))!.Items;
            Assert.Equal(new[] { first.MovementId, second.MovementId }.Order(), waiting.Select(row => row.MovementId).Order());
            Assert.All(waiting, row => Assert.Equal(InventoryWaitingShipmentCostStatesV1.Waiting, row.State));
            Assert.Equal(InventoryWaitingShipmentCostReasonsV1.InvoiceCancelled, waiting.Single(row => row.MovementId == first.MovementId).Reason);
            Assert.Null((await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, first.ShipmentId)).LateCompletion);
        }

        var right = InvoiceCostEvent(receipt, 1000m, 48_000m);
        await ApplyInvoiceCostCore(run, right, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, right, new FirstCostPrerequisites());

        await using (var reads = run.Context(CompanyA))
        {
            Assert.Empty((await WaitingCostsAsync(reads, CompanyA))!.Items);
            Assert.Equal((48m, 500m), await ReceiptPoolAsync(reads, receipt));
            foreach (var (sale, value) in new[] { (first, 19_200m), (second, 4_800m) })
            {
                var late = (await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, sale.ShipmentId)).LateCompletion!;
                // The right invoice charges the sold kilograms itself; the shipments add nothing to that.
                Assert.Equal((48m, value, 0m), (late.UnitCostTl, Exact(late.ShipmentValueTl.Value()), Exact(late.CostOfSalesAdjustmentTl.Value())));
            }

            var charged = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>((await reads.OutboxMessages.AsNoTracking()
                .SingleAsync(row => row.EventType == InventoryPurchaseInvoiceCostDifferenceV1.EventType)).PayloadJson, WeighingJson)!;
            Assert.Equal(24_000m, Exact(charged.UnabsorbedTlDifference.Value()));
            Assert.Equal(2, await reads.OutboxMessages.CountAsync(row => row.EventType == InventoryShipmentCostCompletedOutboxV1.EventType));
            Assert.Equal(new[] { 1, 2 }, await reads.ShipmentCostCorrections.OrderBy(row => row.Sequence).Select(row => row.Sequence).ToArrayAsync());
        }

        // The right one is cancelled as well: both sales were made before it, so its own charge and its stock value go, and all waits again.
        var again = await CancelInvoiceCostAsync(run, CancellationOf(right));
        Assert.Equal(-24_000m, Exact(Assert.Single(again.Positions).PoolValueEffect.Value()));
        Assert.Equal(-24_000m, Exact((await ReversedCostsAsync(run)).Single(row => row.EventId == again.CostOfSalesEventId).ReversedCostDifferenceEffect.Value()));
        await using (var reads = run.Context(CompanyA))
        {
            Assert.Equal(2, (await WaitingCostsAsync(reads, CompanyA))!.Items.Count);
        }

        await ApplyInvoiceCostCore(run, InvoiceCostEvent(receipt, 1000m, 50_000m), new FirstCostPrerequisites());
        await using var last = run.Context(CompanyA);
        Assert.Empty((await WaitingCostsAsync(last, CompanyA))!.Items);
        Assert.Equal((50m, 500m), await ReceiptPoolAsync(last, receipt));
        var final = await ShipmentCostReader(last, CompanyA).GetByShipmentAsync(CompanyA, second.ShipmentId);
        Assert.Equal((50m, 1), (final.LateCompletion!.UnitCostTl, final.Corrections!.Count));
    }

    [CounterpartySqlServerTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Sold_goods_come_back_at_the_cost_in_force_after_the_cancellation(bool earlierCost, bool soldBeforeInvoice)
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, earlierCost ? 10m : null, documentsComplete: true);
        var wrong = InvoiceCostEvent(receipt, 4m, 60m);
        InventoryDefiniteShipmentResultV1? sale = null;
        if (soldBeforeInvoice) sale = await ShipReceiptAsync(run, receipt, 4m);
        await ApplyInvoiceCostCore(run, wrong, new FirstCostPrerequisites());
        sale ??= await ShipReceiptAsync(run, receipt, 4m);

        var result = await CancelInvoiceCostAsync(run, CancellationOf(wrong));

        // Goods sold before the invoice were charged by it alone, so their shipment takes nothing back itself.
        Assert.Equal(earlierCost ? -20m : soldBeforeInvoice ? 0m : -60m, Exact(Assert.Single(result.Shipments!).CostOfSalesAdjustment.Value()));
        await ReverseShipmentAsync(run, new(CompanyA, sale.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn,
            GoodsBackReference), Metadata(run));
        await using (var reads = run.Context(CompanyA))
        {
            if (earlierCost) Assert.Equal((10m, 4m), await ReceiptPoolAsync(reads, receipt));
            else Assert.NotEqual((int)InventoryMovementCostStampStatusV1.Known, (await reads.MovementCostStamps.AsNoTracking()
                .Where(row => row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).OrderByDescending(row => row.RecordedAtUtc).FirstAsync()).Status);
        }

        if (earlierCost) return;
        // The goods are in stock again without a cost; the right invoice gives it to them.
        await ApplyInvoiceCostCore(run, InvoiceCostEvent(receipt, 4m, 48m), new FirstCostPrerequisites());
        await using var last = run.Context(CompanyA);
        Assert.Equal((12m, 4m), await ReceiptPoolAsync(last, receipt));
    }

    [SqlServerFact]
    public async Task An_invoice_whose_goods_were_all_sold_before_it_takes_only_its_own_charge_back()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 10m);
        await ShipInvoicedGoodsAsync(run, receipt, 4m);
        var wrong = InvoiceCostEvent(receipt, 4m, 60m);
        await ApplyInvoiceCost(run, wrong);

        var result = await CancelInvoiceCostAsync(run, CancellationOf(wrong));

        Assert.Empty(result.Positions);
        Assert.Null(result.Shipments);
        var announced = Assert.Single(await ReversedCostsAsync(run));
        Assert.NotNull(announced.ReversedCostDifferenceEventId);
        Assert.Empty(announced.Shipments);
        Assert.Equal((0m, -20m), (Exact(announced.StockValueEffect.Value()), Exact(announced.ReversedCostDifferenceEffect.Value())));
    }

    [SqlServerFact]
    public async Task An_invoice_is_not_cancelled_when_sold_goods_lay_with_another_receipt_or_left_another_way()
    {
        await using (var run = await Run.StartAsync())
        {
            var receipt = await SeedInvoiceCostReceipt(run, 10m);
            var wrong = InvoiceCostEvent(receipt, 4m, 60m);
            await ApplyInvoiceCost(run, wrong);
            await SeedInvoiceCostReceipt(run, 10m);
            await ShipInvoicedGoodsAsync(run, receipt, 1m);
            var before = await AverageAsync(run, receipt);
            await AssertCancellationRefusedAsync(run, wrong, Codes.CostMixed);
            Assert.Equal(before, await AverageAsync(run, receipt));
        }

        await using (var run = await Run.StartAsync())
        {
            var receipt = await SeedInvoiceCostReceipt(run, 10m);
            var wrong = InvoiceCostEvent(receipt, 4m, 60m);
            await ApplyInvoiceCost(run, wrong);
            await ShipInvoicedGoodsAsync(run, receipt, 1m);
            await ShipInvoicedGoodsAsync(run, receipt, 1m, sourceKind: "SENTETIK-production");
            await AssertCancellationRefusedAsync(run, wrong, Codes.GoodsLeft);
            Assert.Equal((2m, 15m), await AverageAsync(run, receipt));
        }

        await using (var run = await Run.StartAsync())
        {
            var receipt = await SeedInvoiceCostReceipt(run, null);
            var half = InvoiceCostEvent(receipt, 2m, 30m);
            await ApplyInvoiceCostCore(run, half, new FirstCostPrerequisites());
            await AssertCancellationRefusedAsync(run, half, Codes.CostMixed);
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

        // The record of the cancellation is neither changed nor deleted.
        foreach (var statement in new[] { "UPDATE inventory.PurchaseInvoiceCostReversals SET Reason = N'SENTETIK'", "DELETE FROM inventory.PurchaseInvoiceCostReversals" })
            Assert.Equal(52753, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(statement))).Number);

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

    private static async Task<InventoryPurchaseInvoiceCostReversedV1[]> ReversedCostsAsync(Run run)
    {
        await using var reads = run.Context(CompanyA);
        return [.. (await reads.OutboxMessages.AsNoTracking().Where(row => row.EventType == InventoryPurchaseInvoiceCostReversedOutboxV1.EventType)
            .Select(row => row.PayloadJson).ToListAsync())
            .Select(json => JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostReversedV1>(json, WeighingJson)!)];
    }

    private static async Task ShipInvoicedGoodsAsync(Run run, InventoryGoodsReceiptRequestV1 receipt,
        decimal kilograms, string sourceKind = InventoryLabelDispositionReader.DefiniteShipmentSourceKind)
    {
        await using var owner = run.Store(CompanyA);
        var label = (await owner.Labels.FindLabelAsync(receipt.LabelId))!;
        var movement = Movement(CompanyA, StockMovementKind.Issue, new StockSourceReference(sourceKind, Guid.NewGuid(), Guid.NewGuid()),
            Out(Position(CompanyA, receipt.LocationId, label, BlockState.Free), kilograms));
        await owner.Store.RecordMovementAsync(movement, Metadata(run));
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
