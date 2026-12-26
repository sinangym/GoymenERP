using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore;
using Kinds = GoymenERP.Modules.Inventory.Application.InventoryStockCostClassChangeKindV1;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryStockCostClassChangeCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D128: goods change their class, or get their first one, and take their cost along. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_that_came_in_under_the_wrong_class_leave_at_their_own_cost_and_the_sale_since_is_corrected_once()
    {
        await using var run = await Run.StartAsync();
        var sell = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var wrong = await SeedInvoiceCostReceipt(run, 40m, documentsComplete: true, quantity: "100", TradeGoods);
        var sold = await SellAsync(run, sell.LocationId, sell.LabelId, 50m);
        Assert.Equal([(1, 150m, 35m)], await ClassPoolsAsync(run, sell.LocationId));
        var request = new InventoryStockCostClassMoveV1(Kinds.Correction, TradeGoods, ProductionGoods, "SENTETIK yanlis secilmis");
        var second = SecondPerson(run);

        // Whoever received the goods does not correct their class.
        Assert.Equal((409, Codes.SamePerson), await ClassRefusalAsync(run, wrong.LabelId, request, Metadata(run)));
        Assert.Equal((409, Codes.Changed), await ClassRefusalAsync(run, wrong.LabelId, request with { FromCostClass = ProductionGoods, ToCostClass = TradeGoods }, second));
        Assert.Equal((409, Codes.NotApplicable), await ClassRefusalAsync(run, wrong.LabelId, request with { ToCostClass = InventoryAccountClassV1.FinishedProduced }, second));
        Assert.Equal((404, InventoryLabelGenealogyCodesV1.LabelNotFound), await ClassRefusalAsync(run, wrong.LabelId, request, second, CompanyB));
        Assert.Equal([(1, 150m, 35m)], await ClassPoolsAsync(run, sell.LocationId));

        Assert.Equal((TradeGoods, InventoryStockCostClassCommandV1.Change, "Production:PurposeChange+Correction"), await OfferedAsync(run, wrong.LabelId));
        await using (var foreign = run.Store(CompanyB)) Assert.Null(await foreign.Store.ReadStockCostClassAsync(wrong.LabelId));
        var changed = await ChangeClassAsync(run, wrong.LabelId, request, second);
        var again = await ChangeClassAsync(run, wrong.LabelId, request, second);

        Assert.Equal((false, true, changed.Change.ChangeId), (changed.IsReplay, again.IsReplay, again.Change.ChangeId));
        Assert.Equal(("100", (decimal?)4000m, 1), (changed.Change.QuantityKg, changed.Change.TlValue, changed.Change.CorrectedShipments));
        // 1,500 + 4,000 in stock and 1,500 sold: the 7,000 that were paid.
        Assert.Equal([(1, 50m, 30m), (2, 100m, 40m)], await ClassPoolsAsync(run, sell.LocationId));
        var told = Assert.Single(await ClassEventsAsync(run));
        Assert.Equal((TradeGoods, ProductionGoods, -3750m, 4000m), (told.FromAccountClass, told.ToAccountClass, told.ValueOut!.Value().Round(2), told.ValueIn!.Value().Round(2)));
        var sale = Assert.Single(told.Shipments);
        Assert.Equal((sold, 35m, 30m, -250m, TradeGoods, TradeGoods), (sale.MovementId, sale.PreviousUnitCostPerKg, sale.UnitCostPerKg,
            sale.CostOfSalesAdjustment.Value().Round(2), sale.FromAccountClass, sale.ToAccountClass));
        await using (var context = run.Context(CompanyA))
            Assert.Equal((3, 30m), Assert.Single(await context.ShipmentCostCorrections.AsNoTracking().ToListAsync()) is var row ? (row.Kind, row.UnitCostPerKg!.Value) : default);

        // The sale comes back at the cost it has now; the day value follows.
        await ReturnSaleAsync(run, sell.LocationId, sell.LabelId, sold, 50m);
        Assert.Equal([(1, 100m, 30m), (2, 100m, 40m)], await ClassPoolsAsync(run, sell.LocationId));
        Assert.Equal([(ProductionGoods, 100m, 4000m), (TradeGoods, 100m, 3000m)], await DayAsync(run));
    }

    [SqlServerFact]
    public async Task A_sale_keeps_the_class_it_left_with_beside_a_correction_and_a_first_class_is_told_apart()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var sale = await SellAsync(run, goods.LocationId, goods.LabelId, 40m);
        Assert.Equal((TradeGoods, TradeGoods, null), await HistoryAsync(run, sale, goods.LabelId));
        var change = await ChangeClassAsync(run, goods.LabelId, new(Kinds.Correction, TradeGoods, ProductionGoods, "SENTETIK yanlis"), SecondPerson(run));
        var (at, now, corrected) = await HistoryAsync(run, sale, goods.LabelId);
        Assert.Equal((TradeGoods, ProductionGoods), (at, now));
        Assert.Equal((TradeGoods, ProductionGoods, change.Change.ChangeId, "SENTETIK yanlis", false),
            (corrected!.From, corrected.To, corrected.CorrectionId, corrected.Reason, corrected.IsFirstClass));

        await using var other = await Run.StartAsync();
        var unclassed = await SeedInvoiceCostReceipt(other, 30m, documentsComplete: true, quantity: "100");
        var early = await SellAsync(other, unclassed.LocationId, unclassed.LabelId, 40m);
        await ChangeClassAsync(other, unclassed.LabelId, new(Kinds.FirstClass, null, TradeGoods, "SENTETIK ilk sinif"), Metadata(other));
        var (before, after, first) = await HistoryAsync(other, early, unclassed.LabelId);
        Assert.Equal((null, TradeGoods, InventoryAccountClassV1.Unknown, true), (before, after, first!.From, first.IsFirstClass));

        static async Task<(string?, string, InventoryAccountClassCorrectionV1?)> HistoryAsync(Run run, Guid movementId, Guid labelId)
        {
            await using var context = run.Context(CompanyA);
            var stamp = await context.MovementCostStamps.AsNoTracking().SingleAsync(row => row.MovementId == movementId
                && row.CurrencyId == GoymenERP.Modules.Settings.Application.Contracts.V1.SettingsCurrencyIdentitiesV1.TurkishLira);
            return (InventoryCostClasses.NameOf(stamp.CostClass), await InventoryLabelAccountClasses.OfExitAsync(context, labelId, stamp.CostClass, stamp.RecordedAtUtc, default),
                await InventoryLabelAccountClasses.ExitCorrectionAsync(context, labelId, stamp.CostClass, stamp.RecordedAtUtc, default));
        }
    }

    [SqlServerFact]
    public async Task A_part_changes_its_purpose_at_the_average_and_back_and_a_later_return_and_price_follow_the_goods()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));
        var use = new InventoryStockCostClassMoveV1(Kinds.PurposeChange, TradeGoods, ProductionGoods, "SENTETIK uretime ayrildi");

        await ChangeClassAsync(run, forty, use, Metadata(run));
        Assert.Equal([(1, 60m, 30m), (2, 40m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(ProductionGoods, 40m, 1200m), (TradeGoods, 60m, 1800m)], await DayAsync(run));

        var sold = await SellAsync(run, goods.LocationId, sixty, 20m);
        await ChangeClassAsync(run, sixty, use, Metadata(run));
        Assert.Equal([(1, 0m, 30m), (2, 80m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        // What was sold was goods to sell; what comes back joins the rest of its label.
        Assert.Equal((1, 20m, 600m), await ClassExitAsync(run, sold));
        await ReturnSaleAsync(run, goods.LocationId, sixty, sold, 20m);
        Assert.Equal([(1, 0m, 30m), (2, 100m, 30m)], await ClassPoolsAsync(run, goods.LocationId));

        var back = use with { FromCostClass = ProductionGoods, ToCostClass = TradeGoods, Reason = "SENTETIK geri alindi" };
        await ChangeClassAsync(run, sixty, back, Metadata(run));
        await ChangeClassAsync(run, forty, back, Metadata(run));
        Assert.Equal([(1, 100m, 30m), (2, 0m, 30m)], await ClassPoolsAsync(run, goods.LocationId));

        // A later price difference of 200 goes to the goods where they are.
        await ApplyInvoiceCost(run, InvoiceCostEvent(goods, 100m, 3200m));
        Assert.Equal([(1, 100m, 32m), (2, 0m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.All(await ClassEventsAsync(run), item => Assert.Equal((Kinds.PurposeChange, 0), (item.Kind, item.Shipments.Count)));
        // Only goods bought to sell or to use change their purpose, and only when they are here.
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed), await ClassRefusalAsync(run, forty, use with { ToCostClass = InventoryAccountClassV1.SemiFinished }, Metadata(run)));
        await SellAsync(run, goods.LocationId, forty, 40m);
        Assert.Equal((409, Codes.NotInStock), await ClassRefusalAsync(run, forty, use, Metadata(run)));
    }

    [SqlServerFact]
    public async Task A_first_class_keeps_the_paid_total_whether_goods_were_sold_or_used_before()
    {
        await using var run = await Run.StartAsync();
        var first = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100");
        var second = await SeedInvoiceCostReceipt(run, 40m, documentsComplete: true, quantity: "100");
        var use = new InventoryStockCostClassMoveV1(Kinds.FirstClass, null, ProductionGoods, "SENTETIK ilk sinif");
        // Whoever received the goods may give them the class nobody chose, but only in the command for it.
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed), await ClassRefusalAsync(run, second.LabelId, use with { Kind = Kinds.Correction }, Metadata(run)));
        await UseUpAsync(run, first.LocationId, first.LabelId, 50m);
        Assert.Equal([(0, 150m, 35m)], await ClassPoolsAsync(run, first.LocationId));

        Assert.Equal((InventoryAverageCostReadStatusV1.Unreadable, null, InventoryAverageCostUnreadableCodesV1.CostClassNotChosen), await PublishedAsync(run, first));

        // Production used 50 kg at the common 35 and is not opened again: 1,750 + 3,500 + 1,750 = 7,000.
        Assert.Equal((null, InventoryStockCostClassCommandV1.Give, "Trade: Production:"), await OfferedAsync(run, second.LabelId));
        var given = await ChangeClassAsync(run, second.LabelId, use, Metadata(run));
        Assert.Equal((3500m, 0), (given.Change.TlValue, given.Change.CorrectedShipments));
        Assert.Equal([(0, 50m, 35m), (2, 100m, 35m)], await ClassPoolsAsync(run, first.LocationId));
        await ChangeClassAsync(run, first.LabelId, use with { ToCostClass = TradeGoods }, Metadata(run));
        Assert.Equal([(0, 0m, 35m), (1, 50m, 35m), (2, 100m, 35m)], await ClassPoolsAsync(run, first.LocationId));
        Assert.Equal((409, Codes.Changed), await ClassRefusalAsync(run, first.LabelId, use, Metadata(run)));

        // Sold instead of used: each part gets its own cost, and the sale is corrected once.
        await using var other = await Run.StartAsync();
        var sold = await SeedInvoiceCostReceipt(other, 30m, documentsComplete: true, quantity: "100");
        var kept = await SeedInvoiceCostReceipt(other, 40m, documentsComplete: true, quantity: "100");
        await SellAsync(other, sold.LocationId, sold.LabelId, 50m);
        await ChangeClassAsync(other, kept.LabelId, use, Metadata(other));
        await ChangeClassAsync(other, sold.LabelId, use with { ToCostClass = TradeGoods }, Metadata(other));
        Assert.Equal([(0, 0m, 30m), (1, 50m, 30m), (2, 100m, 40m)], await ClassPoolsAsync(other, sold.LocationId));
        var events = await ClassEventsAsync(other);
        Assert.Equal(-250m, events.SelectMany(item => item.Shipments).Sum(item => item.CostOfSalesAdjustment.Value().Round(2)));
        // The second class tells which class the sold goods were of.
        Assert.Equal((InventoryAccountClassV1.Unknown, TradeGoods), (events[^1].Shipments.Single().FromAccountClass, events[^1].Shipments.Single().ToAccountClass));
    }

    [SqlServerFact]
    public async Task One_invoice_over_two_classes_prices_each_of_them_whether_they_came_in_so_or_were_parted_before_it()
    {
        await using var run = await Run.StartAsync();
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, null, documentsComplete: true, quantity: "100", TradeGoods);
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));
        await ChangeClassAsync(run, forty, new(Kinds.PurposeChange, TradeGoods, ProductionGoods, "SENTETIK uretime ayrildi"), Metadata(run));
        await SellAsync(run, goods.LocationId, sixty, 10m);
        var first = InvoiceCostEvent(goods, 100m, 4000m);
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        Assert.Equal([(1, 50m, 40m), (2, 40m, 40m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(TradeGoods, 2000m), (ProductionGoods, 1600m)], Assert.Single((await ResultAsync(first)).InitialRecognitions!).Positions
            .Select(row => (row.CostClass, row.TlValue.Value().Round(2))).OrderByDescending(row => row.Item2));

        await using var other = await Run.StartAsync();
        var sell = await SeedInvoiceCostReceipt(other, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var use = await SeedInvoiceCostReceipt(other, 30m, documentsComplete: true, quantity: "100", ProductionGoods);
        var (one, two) = (InvoiceCostEvent(sell, 100m, 3200m), InvoiceCostEvent(use, 100m, 3500m));
        var (source, more) = (JsonSerializer.Deserialize<PurchaseInvoiceFinalizedPayloadV1>(one.PayloadJson, PurchaseCostJson)!,
            JsonSerializer.Deserialize<PurchaseInvoiceFinalizedPayloadV1>(two.PayloadJson, PurchaseCostJson)!);
        var both = one with { PayloadJson = JsonSerializer.Serialize(source with { Payable = 6700m, Net = 6700m,
            Lines = [source.Lines[0], more.Lines[0] with { LineNo = 2 }] }, PurchaseCostJson) };
        await ApplyInvoiceCost(other, both);
        Assert.Equal([(1, 100m, 32m), (2, 100m, 35m)], await ClassPoolsAsync(other, sell.LocationId));

        async Task<InventoryPurchaseInvoiceCostApplicationResultV1> ResultAsync(WorkInboxEventV1 envelope)
        {
            await using var context = run.Context(CompanyA);
            return JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(
                (await context.PurchaseInvoiceCostApplications.AsNoTracking().SingleAsync(row => row.SourceEventId == envelope.EventId)).ResultJson, PurchaseCostJson)!;
        }
    }

    [SqlServerFact]
    public async Task A_later_price_is_shared_by_the_kilograms_each_class_had_in_the_receipt_and_its_cancellation_takes_the_same_shares_back()
    {
        await using var run = await Run.StartAsync();
        var (goods, sixty, forty) = await PartedAsync(run);
        // 30 of the 60 kg to sell were sold before the price came: they take 60 of the class's 120 along (ALS-D176).
        await SellAsync(run, goods.LocationId, sixty, 30m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(1, 30m, 32m), (2, 40m, 32m)], await ClassPoolsAsync(run, goods.LocationId));
        var result = await AppliedAsync(run, late);
        Assert.Equal([(TradeGoods, 60m, 1920m, 120m), (ProductionGoods, 40m, 1280m, 80m)], Shares(result));
        Assert.Equal((60m, true), (result.UnabsorbedTlDifference.Value().Round(2), result.CostDifferenceEventId is not null));
        Assert.Equal([(ProductionGoods, 40m, 1280m), (TradeGoods, 30m, 960m)], await DayAsync(run));

        var cancelled = await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal([(TradeGoods, -60m), (ProductionGoods, -80m)], cancelled.Positions.Select(row => (row.CostClass, row.PoolValueEffect.Value().Round(2))));
        Assert.Equal([(1, 30m, 30m), (2, 40m, 30m)], await ClassPoolsAsync(run, goods.LocationId));

        // All goods to sell are gone: their 120 is a cost of sales, the goods to use keep their 80.
        await using var sold = await Run.StartAsync();
        (goods, sixty, forty) = await PartedAsync(sold);
        await SellAsync(sold, goods.LocationId, sixty, 60m);
        late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(sold, late);
        Assert.Equal([(1, 0m, 30m), (2, 40m, 32m)], await ClassPoolsAsync(sold, goods.LocationId));
        result = await AppliedAsync(sold, late);
        Assert.Equal((120m, true), (result.UnabsorbedTlDifference.Value().Round(2), result.CostDifferenceEventId is not null));

        // A label that was sold from before its purpose changed: what was sold stays goods to sell. 100 = 33.33 + 66.67.
        await using var before = await Run.StartAsync();
        goods = await SeedInvoiceCostReceipt(before, 30m, documentsComplete: true, quantity: "3", TradeGoods);
        await SellAsync(before, goods.LocationId, goods.LabelId, 1m);
        await ChangeClassAsync(before, goods.LabelId, new(Kinds.PurposeChange, TradeGoods, ProductionGoods, "SENTETIK uretime ayrildi"), Metadata(before));
        late = InvoiceCostEvent(goods, 3m, 190m);
        await ApplyInvoiceCost(before, late);
        result = await AppliedAsync(before, late);
        Assert.Equal([(TradeGoods, 1m, 63.33m, 33.33m), (ProductionGoods, 2m, 126.67m, 66.67m)], Shares(result));
        Assert.Equal(33.33m, result.UnabsorbedTlDifference.Value().Round(4));

        static (string?, decimal, decimal, decimal)[] Shares(InventoryPurchaseInvoiceCostApplicationResultV1 result) => [.. result.Receipts.Select(row =>
            (row.CostClass, row.InvoicedKg.Value().Round(4), row.InvoiceTlValue.Value().Round(4), row.SourceDifference.Value().Round(4)))];
    }

    [SqlServerFact]
    public async Task A_part_that_was_carried_away_with_its_class_takes_its_share_of_a_later_price_there()
    {
        await using var run = await Run.StartAsync();
        var (goods, _, forty) = await PartedAsync(run);
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        await MoveInsideAsync(run, goods.LocationId, there, forty, 40m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(1, 60m, 32m), (2, 0m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(2, 40m, 32m)], await ClassPoolsAsync(run, there));
        Assert.Equal(0, (await AppliedAsync(run, late)).UnabsorbedTlDifference.Value().Sign);
        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal([(2, 40m, 30m)], await ClassPoolsAsync(run, there));
    }

    [SqlServerFact]
    public async Task A_later_price_follows_goods_that_were_all_carried_away()
    {
        await using var run = await Run.StartAsync();
        var there = await TransferLocationAsync(run, CompanyA, offset: 1);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        await MoveInsideAsync(run, goods.LocationId, there, goods.LabelId, 100m);
        var late = InvoiceCostEvent(goods, 100m, 3200m);
        await ApplyInvoiceCost(run, late);
        Assert.Equal([(1, 0m, 30m)], await ClassPoolsAsync(run, goods.LocationId));
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(run, there));
        var result = await AppliedAsync(run, late);
        Assert.Equal((0, null, there), (result.UnabsorbedTlDifference.Value().Sign, result.CostDifferenceEventId, Assert.Single(result.Receipts).LocationId));
        await CancelInvoiceCostAsync(run, CancellationOf(late));
        Assert.Equal([(1, 100m, 30m)], await ClassPoolsAsync(run, there));

        // Carried back after the price came: the 200 come along.
        await using var back = await Run.StartAsync();
        there = await TransferLocationAsync(back, CompanyA, offset: 1);
        goods = await SeedInvoiceCostReceipt(back, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        await MoveInsideAsync(back, goods.LocationId, there, goods.LabelId, 100m);
        await ApplyInvoiceCost(back, InvoiceCostEvent(goods, 100m, 3200m));
        await MoveInsideAsync(back, there, goods.LocationId, goods.LabelId, 100m);
        Assert.Equal([(1, 100m, 32m)], await ClassPoolsAsync(back, goods.LocationId));
        Assert.Equal([(1, 0m, 32m)], await ClassPoolsAsync(back, there));

        // ALS-D176: what was sold before the price came takes its half of the difference along.
        await using var sold = await Run.StartAsync();
        there = await TransferLocationAsync(sold, CompanyA, offset: 1);
        goods = await SeedInvoiceCostReceipt(sold, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        await MoveInsideAsync(sold, goods.LocationId, there, goods.LabelId, 100m);
        await SellAsync(sold, there, goods.LabelId, 50m);
        await ApplyInvoiceCost(sold, InvoiceCostEvent(goods, 100m, 3200m));
        Assert.Equal([(1, 50m, 32m)], await ClassPoolsAsync(sold, there));
    }

    private static async Task<(InventoryGoodsReceiptRequestV1 Goods, Guid Sixty, Guid Forty)> PartedAsync(Run run)
    {
        var way = await SubcontractWay.StartAsync(run);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var (sixty, forty) = (Guid.NewGuid(), Guid.NewGuid());
        await way.SplitAsync(goods.LabelId, (sixty, 60m), (forty, 40m));
        await ChangeClassAsync(run, forty, new(Kinds.PurposeChange, TradeGoods, ProductionGoods, "SENTETIK uretime ayrildi"), Metadata(run));
        return (goods, sixty, forty);
    }

    private static async Task<InventoryPurchaseInvoiceCostApplicationResultV1> AppliedAsync(Run run, WorkInboxEventV1 envelope)
    {
        await using var context = run.Context(CompanyA);
        return JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostApplicationResultV1>(
            (await context.PurchaseInvoiceCostApplications.AsNoTracking().SingleAsync(row => row.SourceEventId == envelope.EventId)).ResultJson, PurchaseCostJson)!;
    }

    [SqlServerFact]
    public async Task Goods_without_a_cost_change_their_class_and_get_the_cost_there_and_the_last_kilogram_takes_the_last_kurus()
    {
        await using var run = await Run.StartAsync();
        var waiting = await SeedInvoiceCostReceipt(run, null, documentsComplete: true, quantity: "3");
        var use = new InventoryStockCostClassMoveV1(Kinds.FirstClass, null, ProductionGoods, "SENTETIK ilk sinif");

        Assert.Null((await ChangeClassAsync(run, waiting.LabelId, use, Metadata(run))).Change.TlValue);
        Assert.Empty(await ClassEventsAsync(run));
        await ApplyInvoiceCostCore(run, InvoiceCostEvent(waiting, 3m, 100m), new FirstCostPrerequisites());
        Assert.Equal([(2, 3m, 33.3333m)], (await ClassPoolsAsync(run, waiting.LocationId)).Where(row => row.Item1 != 0));

        // A correction takes the exact 100.00 along, not three times the rounded average.
        var corrected = await ChangeClassAsync(run, waiting.LabelId, new(Kinds.Correction, ProductionGoods, TradeGoods, "SENTETIK duzeltme"), SecondPerson(run));
        Assert.Equal(100m, corrected.Change.TlValue);
        foreach (var _ in Enumerable.Range(0, 3)) await SellAsync(run, waiting.LocationId, waiting.LabelId, 1m);
        Assert.Equal([(1, 0m), (2, 0m)], (await ClassPoolsAsync(run, waiting.LocationId)).Where(row => row.Item1 != 0).Select(row => (row.Item1, row.Item2!.Value)));
        Assert.DoesNotContain(await DayAsync(run), row => row.Item3 != 0m);
    }

    [SqlServerFact]
    public async Task Opening_goods_take_their_class_from_the_file_and_each_class_its_own_opening_cost_which_a_correction_takes_along()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var code = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(code, location, ("SYN-ERP-1", Product));
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-EMANET", Guid.NewGuid(), Guid.NewGuid(), true));
        byte[] File(params string[] rows) => System.Text.Encoding.UTF8.GetBytes(string.Join(',', InventoryOpeningBatchFormatV1.Columns) + "\n" + string.Concat(rows));
        string Row(int number, decimal kilograms, string account, string owner = "") =>
            FormattableString.Invariant($"SAYIM,C-{number},{code},SYN-CLASS-{number},SYN-ERP-1,MIKRO-1,,,{kilograms},,Weighed,{owner},,{account}\n");

        await using (var scope = BatchService(run, run.Actor, codes))
        {
            var bad = await scope.Service.PreviewAsync("SYN-hatali.csv", File(Row(1, 5m, "154"), Row(2, 5m, "153", "CAR-SYN-EMANET")), CountedOn, default);
            Assert.Equal([(2, "costClass", InventoryOpeningBatchCodesV1.CostClassInvalid), (3, "costClass", InventoryOpeningBatchCodesV1.CostClassNotOurs)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            var file = File(Row(1, 100m, "153"), Row(2, 60m, "153"), Row(3, 40m, ""));
            var preview = await scope.Service.PreviewAsync("SYN-acilis.csv", file, CountedOn, default);
            Assert.Empty(preview.Issues);
            var batch = (await scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, preview.ContentSha256, Metadata(run, "class", "corr-class"), default)).View;
            var approver = Guid.NewGuid();
            await using var other = BatchService(run, approver, codes);
            Assert.Equal(3, (await other.Service.DecideAsync(batch.BatchId, new(true, batch.Version, batch.ContentSha256, null), Approver(run, approver, "class-ok"), default))
                .Result.RecordedPieces);
        }

        Guid[] labels = new Guid[3];
        for (var number = 1; number <= 3; number++)
            labels[number - 1] = await run.ScalarAsync<Guid>("SELECT Id FROM inventory.Labels WHERE Code = @code AND CostClass = @cost",
                ("@code", "SYN-CLASS-" + number), ("@cost", number == 3 ? 0 : 1));

        Assert.Equal((null, InventoryStockCostClassCommandV1.Give, "Trade: Production: SemiFinished: FinishedProduced:"), await OfferedAsync(run, labels[2]));
        await OpenAsync(30m, TradeGoods);
        await OpenAsync(50m, null);
        Assert.Equal([(0, 40m, 50m), (1, 160m, 30m)], await ClassPoolsAsync(run, location));

        // 60 kg were to use, not to sell; 100 kg stay at 30.
        await SellAsync(run, location, labels[0], 10m);
        await ChangeClassAsync(run, labels[1], new(Kinds.Correction, TradeGoods, ProductionGoods, "SENTETIK sayimda yanlis"), SecondPerson(run));
        var first = await ChangeClassAsync(run, labels[2], new(Kinds.FirstClass, null, InventoryAccountClassV1.SemiFinished, "SENTETIK yari mamul"), Metadata(run));
        Assert.Equal(2000m, first.Change.TlValue);
        Assert.Equal([(0, 0m, 0m), (1, 90m, 30m), (2, 60m, 30m), (3, 40m, 50m)], await ClassPoolsAsync(run, location));

        async Task OpenAsync(decimal cost, string? costClass)
        {
            var asked = new SubmitInventoryOpeningCostV1(Guid.NewGuid(), location, Product, cost.ToString(System.Globalization.CultureInfo.InvariantCulture), "SENTETIK acilis", costClass);
            await using var owner = run.Store(CompanyA);
            Assert.Equal(costClass, (await owner.Store.SubmitOpeningCostAsync(asked, Metadata(run), OpeningCostFence)).OpeningCost.CostClass);
            await owner.Store.DecideOpeningCostAsync(asked.OpeningCostId, new(InventoryOpeningCostDecisionKindV1.Approve, "SENTETIK onay"), SecondPerson(run), OpeningCostFence);
        }
    }

    [SqlServerFact]
    public async Task A_cancelled_sale_goes_back_to_the_class_its_label_got_since()
    {
        await using var run = await Run.StartAsync();
        var shipment = await SeedShipmentCostReadAsync(run);
        Assert.Equal([(0, 90m, 15m)], await ClassPoolsAsync(run, shipment.LocationId));
        await ChangeClassAsync(run, shipment.Request.LabelId, new(Kinds.FirstClass, null, TradeGoods, "SENTETIK ilk sinif"), Metadata(run));
        Assert.Equal((1, 90m, 15m), (await ClassPoolsAsync(run, shipment.LocationId))[^1]);

        await ReverseShipmentAsync(run, new(CompanyA, shipment.Request.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3),
            DateOnly.FromDateTime(At.UtcDateTime), "SENTETIK-GIRIS"), Metadata(run));

        var pools = await ClassPoolsAsync(run, shipment.LocationId);
        Assert.Equal((0, 0m), (pools[0].Item1, pools[0].Item2!.Value));
        Assert.Equal((1, 100m, 15m), pools[^1]);
    }

    [SqlServerFact]
    public async Task Slitting_and_profiling_on_one_day_take_the_production_average_and_leave_goods_to_sell_alone()
    {
        await using var run = await Run.StartAsync();
        var sell = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100", TradeGoods);
        var use = await SeedInvoiceCostReceipt(run, 40m, documentsComplete: true, quantity: "100", ProductionGoods);
        var location = sell.LocationId;

        var slit = await MakeAsync(use.LabelId, InventoryAccountClassV1.SemiFinished);
        Assert.Equal([(1, 100m, 30m), (2, 0m, 40m), (3, 100m, 40m)], await ClassPoolsAsync(run, location));
        var profile = await MakeAsync(slit, InventoryAccountClassV1.FinishedProduced);

        Assert.Equal([(1, 100m, 30m), (2, 0m, 40m), (3, 0m, 40m), (4, 100m, 40m)], await ClassPoolsAsync(run, location));
        Assert.Equal((InventoryAccountClassV1.FinishedProduced, InventoryStockCostClassCommandV1.Change, "SemiFinished:Correction"), await OfferedAsync(run, profile));
        await SellAsync(run, location, sell.LabelId, 100m);
        await SellAsync(run, location, profile, 25m);
        Assert.Equal([(InventoryAccountClassV1.FinishedProduced, 75m, 3000m)], (await DayAsync(run)).Where(row => row.Item2 != 0m));

        async Task<Guid> MakeAsync(Guid from, string accountClass)
        {
            var order = Guid.NewGuid();
            var issued = await CommitIssueAsync(run, IssueRequest(order, from, await LabelVersionTextAsync(run, from), "100"), ManufacturingMetadata(run, "same-day-" + accountClass));
            var output = OutputRequest(order, from, issued.ParentLabelVersion, location, "100");
            await CommitOutputV2Async(run, CompanyA, WithAccountClass(output, new(accountClass, FromProductCard: false)), ManufacturingMetadata(run, "same-day-output-" + accountClass));
            await StageCostGenerationAsync(run, Closing(order, output, 100m, 40m, 4000m, new(4000m, 0m, []), ManufacturingAt.AddHours(4)),
                ManufacturingMetadata(run, "same-day-cost-" + accountClass), commit: true);
            return output.LabelId;
        }
    }

    /// <summary>What the label page offers: the command, and the classes with their kinds.</summary>
    private static async Task<(string?, string?, string)> OfferedAsync(Run run, Guid labelId)
    {
        await using var owner = run.Store(CompanyA);
        var view = (await owner.Store.ReadStockCostClassAsync(labelId))!;
        return (view.CostClass, view.Command, string.Join(' ', view.Choices.Select(choice => $"{choice.CostClass}:{string.Join('+', choice.Kinds)}")));
    }

    private static InventoryCommandMetadata SecondPerson(Run run) => Metadata(run) with { ActorId = "SENTETIK-ikinci-kisi" };

    private static async Task<InventoryStockCostClassChangeResultV1> ChangeClassAsync(Run run, Guid labelId, InventoryStockCostClassMoveV1 request,
        InventoryCommandMetadata metadata, Guid? company = null)
    {
        await using var owner = run.Store(company ?? CompanyA);
        return await owner.Store.ChangeStockCostClassAsync(labelId, request, metadata, _ => Task.CompletedTask);
    }

    private static async Task<(int, string)> ClassRefusalAsync(Run run, Guid labelId, InventoryStockCostClassMoveV1 request, InventoryCommandMetadata metadata,
        Guid? company = null)
    {
        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() =>
            ChangeClassAsync(run, labelId, request, metadata with { IdempotencyKey = Guid.NewGuid().ToString("N") }, company));
        return (refused.Status, refused.Code);
    }

    private static async Task<InventoryStockCostClassChangedV1[]> ClassEventsAsync(Run run)
    {
        await using var context = run.Context(CompanyA);
        return [.. (await context.OutboxMessages.AsNoTracking().Where(row => row.EventType == InventoryStockCostClassChangedOutboxV1.EventType)
            .OrderBy(row => row.RecordedAtUtc).Select(row => row.PayloadJson).ToListAsync())
            .Select(json => JsonSerializer.Deserialize<InventoryStockCostClassChangedV1>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)];
    }

    private static async Task ReturnSaleAsync(Run run, Guid location, Guid labelId, Guid sale, decimal kilograms)
    {
        await using var owner = run.Store(CompanyA);
        await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Return,
            new StockSourceReference(InventoryCustomerReturnContractV1.SourceKind, sale, Guid.NewGuid()),
            In(Position(CompanyA, location, (await owner.Labels.FindLabelAsync(labelId))!, BlockState.Free), kilograms)), Metadata(run));
    }

    private static async Task UseUpAsync(Run run, Guid location, Guid labelId, decimal kilograms)
    {
        await using var owner = run.Store(CompanyA);
        await owner.Store.RecordMovementAsync(Movement(CompanyA, StockMovementKind.Issue,
            new StockSourceReference("SyntheticConsumption", Guid.NewGuid(), Guid.NewGuid()),
            Out(Position(CompanyA, location, (await owner.Labels.FindLabelAsync(labelId))!, BlockState.Free), kilograms)), Metadata(run));
    }

    /// <summary>Class, kilograms and lira of our goods at the end of today.</summary>
    private static async Task<IReadOnlyList<(string, decimal, decimal)>> DayAsync(Run run) =>
        [.. (await DayValueAsync(run, InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow))).Values!.Where(value => value.Status == InventoryDayValueStatusV1.Known)
            .Select(value => (value.AccountClass!, value.Kg, value.Tl!.Value)).Order()];
}
