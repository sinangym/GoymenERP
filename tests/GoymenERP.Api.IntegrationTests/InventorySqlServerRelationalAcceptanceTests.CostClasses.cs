using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D128: goods bought to sell and goods bought to use are averaged apart in one location. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    private const string TradeGoods = InventoryAccountClassV1.Trade;
    private const string ProductionGoods = InventoryAccountClassV1.Production;

    [SqlServerFact]
    public async Task Goods_to_sell_and_goods_to_use_keep_their_own_average_in_one_location_and_a_mixed_sale_takes_each_of_them()
    {
        await using var run = await Run.StartAsync();
        var sell = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        Assert.Equal((InventoryAverageCostReadStatusV1.Value, 30m, null), await PublishedAsync(run, sell));
        var use = await SeedInvoiceCostReceipt(run, 40m, documentsComplete: true, quantity: "50", ProductionGoods);
        Assert.Equal((sell.LocationId, sell.ProductId), (use.LocationId, use.ProductId));
        // A customer's goods of the same card lie beside them.
        var customer = await SeedManufacturingParentAsync(run, "SYN-CLASS-CUSTOMER", 20m, StockPartyKind.Counterparty, Guid.NewGuid());

        Assert.Equal([(1, 100m, 30m), (2, 50m, 40m)], await ClassPoolsAsync(run, sell.LocationId));
        // 33.3333, the common average, is nobody's cost.
        Assert.Equal((InventoryAverageCostReadStatusV1.Unreadable, null, InventoryAverageCostUnreadableCodesV1.CostClassUndecided), await PublishedAsync(run, sell));

        // One sale of both: a shipment is one movement per label.
        var (sold, used) = (await SellAsync(run, sell.LocationId, sell.LabelId, 60m), await SellAsync(run, sell.LocationId, use.LabelId, 10m));
        await SellAsync(run, sell.LocationId, customer.Label.Id, 5m);
        Assert.Equal((1, 60m, 1800m), await ClassExitAsync(run, sold));
        Assert.Equal((2, 10m, 400m), await ClassExitAsync(run, used));
        Assert.Equal([(1, 40m, 30m), (2, 40m, 40m)], await ClassPoolsAsync(run, sell.LocationId));

        // The customer returns the goods: each part goes back to where it came from, at the cost it left with.
        // The last goods of a class leave the other's average alone.
        foreach (var (label, kilograms, sale) in new[] { (sell, 60m, sold), (use, 10m, used) })
            await using (var owner = run.Store(CompanyA))
            {
                var back = Movement(CompanyA, StockMovementKind.Return, new StockSourceReference(InventoryCustomerReturnContractV1.SourceKind, sale, Guid.NewGuid()),
                    In(Position(CompanyA, sell.LocationId, (await owner.Labels.FindLabelAsync(label.LabelId))!, BlockState.Free), kilograms));
                await owner.Store.RecordMovementAsync(back, Metadata(run));
            }

        Assert.Equal([(1, 100m, 30m), (2, 50m, 40m)], await ClassPoolsAsync(run, sell.LocationId));
        await SellAsync(run, sell.LocationId, use.LabelId, 50m);
        Assert.Equal((InventoryAverageCostReadStatusV1.Value, 30m, null), await PublishedAsync(run, sell));

        var today = InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow);
        var ours = Assert.Single((await DayValueAsync(run, today)).Values!, value => value.Status == InventoryDayValueStatusV1.Known);
        Assert.Equal((TradeGoods, 100m, (decimal?)3000m), (ours.AccountClass, ours.Kg, ours.Tl));
    }

    [SqlServerFact]
    public async Task A_transfer_and_a_split_keep_the_class_and_the_value_and_goods_of_two_classes_do_not_become_one_label()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var sell = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var use = await SeedInvoiceCostReceipt(run, 40m, documentsComplete: true, quantity: "100", ProductionGoods);
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(use.LabelId, (sixty, 60m), (forty, 40m));

        await MoveInsideAsync(run, sell.LocationId, there, forty, 40m);
        await MoveInsideAsync(run, sell.LocationId, there, sell.LabelId, 100m);

        Assert.Equal([(1, 0m, 30m), (2, 60m, 40m)], await ClassPoolsAsync(run, sell.LocationId));
        Assert.Equal([(1, 100m, 30m), (2, 40m, 40m)], await ClassPoolsAsync(run, there));
        var refused = await Assert.ThrowsAsync<InventoryLabelGenealogyException>(() => way.MergeAsync(Guid.NewGuid(), 140m, forty, sell.LabelId));
        Assert.Equal((409, InventoryLabelGenealogyCodesV1.AccountClassConflict), (refused.Status, refused.Code));
    }

    [SqlServerFact]
    public async Task A_late_invoice_and_its_cancellation_touch_only_the_class_the_goods_came_in_with()
    {
        await using var run = await Run.StartAsync();
        var sell = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var use = await SeedInvoiceCostReceipt(run, null, documentsComplete: true, quantity: "100", ProductionGoods);
        await SellAsync(run, use.LocationId, use.LabelId, 25m);

        // The first price of the goods to use: 4,000 for 100 kg, a quarter of which has left.
        var first = InvoiceCostEvent(use, 100m, 4000m);
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        Assert.Equal([(1, 100m, 30m), (2, 75m, 40m)], await ClassPoolsAsync(run, use.LocationId));
        // A price difference of the goods to sell.
        var late = InvoiceCostEvent(sell, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(1, 100m, 32m), (2, 75m, 40m)], await ClassPoolsAsync(run, use.LocationId));

        var result = await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal(TradeGoods, Assert.Single(result.Positions).CostClass);
        Assert.Equal([(1, 100m, 30m), (2, 75m, 40m)], await ClassPoolsAsync(run, use.LocationId));
        Assert.Equal(ProductionGoods, Assert.Single((await CancelInvoiceCostAsync(run, CancellationOf(first))).Positions).CostClass);
        await using var verify = run.Context(CompanyA);
        Assert.Equal((100m, 30m), Assert.Single(await verify.AverageCostLedger.Where(row => row.CostClass == InventoryCostClasses.Trade).ToListAsync()) is var kept
            ? (kept.QuantityKg, kept.AverageCostPerKg) : default);
        // Without their only invoice the goods to use have no cost again; the goods to sell never lost theirs.
        var pool = await InventoryStore.ReadCostPoolAsync(verify, Company(CompanyA), use.LocationId, use.ProductId,
            GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira, InventoryCostClasses.Production, default);
        Assert.Equal((75m, 0), (pool.PhysicalKg, pool.CostedKg.Sign));
    }

    [SqlServerFact]
    public async Task Only_goods_of_ours_that_were_bought_may_come_in_with_a_class()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedInvoiceCostReceipt(run, 30m);
        Assert.Equal([(0, 4m, 30m)], await ClassPoolsAsync(run, receipt.LocationId));
        foreach (var refused in new[]
        {
            receipt with { CostClass = InventoryAccountClassV1.FinishedProduced },
            receipt with { CostClass = TradeGoods, OwnerKind = StockPartyKind.Counterparty, OwnerId = Guid.NewGuid() },
        })
            Assert.ThrowsAny<Exception>(() => InventoryGoodsReceiptContractV1.ValidateRequest(refused, CompanyA));
        InventoryGoodsReceiptContractV1.ValidateRequest(receipt with { CostClass = TradeGoods }, CompanyA);
    }

    [SqlServerFact]
    public async Task The_cost_class_migrations_Down_passes_without_a_class_and_refuses_while_goods_are_averaged_by_class()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new SeparateCostPoolsByClass().DownOperations[0]).Sql;
        await SeedInvoiceCostReceipt(run, 30m);
        await run.ExecuteAsync(guard);

        var receipt = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);

        Assert.Equal(52765, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal([(0, 4m, 30m), (1, 100m, 30m)], await ClassPoolsAsync(run, receipt.LocationId));
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("UPDATE inventory.Labels SET CostClass = 5;"));
    }

    /// <summary>Class, kilograms and average of the lira pools of a location; the stored average equals the exact one.</summary>
    private static async Task<IReadOnlyList<(int, decimal?, decimal?)>> ClassPoolsAsync(Run run, Guid location)
    {
        await using var context = run.Context(CompanyA);
        var rows = await context.AverageCostLedger.AsNoTracking().Where(row => row.LocationId == location).OrderBy(row => row.CostClass).ToListAsync();
        foreach (var row in rows)
        {
            var pool = await InventoryStore.ReadCostPoolAsync(context, Company(CompanyA), location, row.ProductId,
                GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira, row.CostClass, default);
            Assert.True(pool.IsConsistent);
        }

        return [.. rows.Select(row => (row.CostClass, row.QuantityKg, row.AverageCostPerKg))];
    }

    private static async Task<(int, decimal, decimal?)> ClassExitAsync(Run run, Guid movementId)
    {
        await using var context = run.Context(CompanyA);
        var exit = await (from stamp in context.MovementCostStamps.AsNoTracking()
            join line in context.MovementLines.AsNoTracking() on new { stamp.MovementId, stamp.LineNumber } equals new { line.MovementId, line.LineNumber }
            where stamp.MovementId == movementId
                && stamp.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira
            select new { stamp.CostClass, line.QuantityKg, stamp.Amount }).SingleAsync();
        return (exit.CostClass, exit.QuantityKg, exit.Amount);
    }

    private static async Task<(InventoryAverageCostReadStatusV1, decimal?, string?)> PublishedAsync(Run run, InventoryGoodsReceiptRequestV1 receipt)
    {
        await using var context = run.Context(CompanyA);
        var here = await new InventoryAverageCostReadPort(context, Company(CompanyA)).ReadAsync(receipt.LocationId, receipt.ProductId);
        var wide = await new InventoryCompanyWideAverageCostReadPort(context, Company(CompanyA)).ReadCompanyWideAsync(receipt.ProductId);
        Assert.Equal((here.Status, here.AverageCostPerKg, here.UnreadableCode), (wide.Status, wide.AverageCostPerKg, wide.UnreadableCode));
        Assert.Equal(wide.Status == InventoryAverageCostReadStatusV1.Value, wide is { CostClass: not null, MissingCostComponents: not null });
        return (here.Status, here.AverageCostPerKg, here.UnreadableCode);
    }

    private static async Task<Guid> SellAsync(Run run, Guid location, Guid labelId, decimal kilograms)
    {
        await using var owner = run.Store(CompanyA);
        await using var context = run.Context(CompanyA);
        var held = await context.Balances.AsNoTracking().SingleAsync(row => row.LabelId == labelId && row.QuantityKg > 0m);
        var movement = Movement(CompanyA, StockMovementKind.Issue,
            new StockSourceReference(InventoryLabelDispositionReader.DefiniteShipmentSourceKind, Guid.NewGuid(), Guid.NewGuid()),
            new StockMovementLine(new StockPosition(CompanyA, new StockOwner((StockPartyKind)held.OwnerKind, held.OwnerId),
                new StockCustodian(StockPartyKind.Company, CompanyA), location, (await owner.Labels.FindLabelAsync(labelId))!, BlockState.Free),
                StockDirection.Out, Kilograms.Positive(kilograms)));
        await owner.Store.RecordMovementAsync(movement, Metadata(run));
        return movement.Id;
    }

    private static async Task MoveInsideAsync(Run run, Guid from, Guid to, Guid labelId, decimal kilograms) =>
        await ArriveInsideAsync(run, await SendInsideAsync(run, from, to, labelId, kilograms));

    private static async Task<PlanInventoryTransferV1> SendInsideAsync(Run run, Guid from, Guid to, Guid labelId, decimal kilograms)
    {
        var version = (await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", labelId))).ToString(CultureInfo.InvariantCulture);
        var plan = new PlanInventoryTransferV1(Guid.NewGuid(), from, "Company", CompanyA, to, "Company", CompanyA, At,
            [new(Guid.NewGuid(), labelId, version, Kilograms.Of(kilograms).ToString())]);
        var dispatch = TransferDispatch();
        await using (var scope = run.Store(CompanyA)) await scope.Store.PlanAsync(plan, Metadata(run), Authorized);
        await using (var scope = run.Store(CompanyA))
            await scope.Store.DispatchAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan, dispatch),
                InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        return plan;
    }

    private static async Task ArriveInsideAsync(Run run, PlanInventoryTransferV1 plan)
    {
        var incoming = await RecordIncomingAcceptanceDocumentAsync(run, plan.TransferId, plan.Lines[0].LineId, At.AddHours(2));
        await using var scope = run.Store(CompanyA);
        await scope.Store.AcceptLineAsync(plan.TransferId, plan.Lines[0].LineId, incoming, Metadata(run), Authorized);
    }
}
