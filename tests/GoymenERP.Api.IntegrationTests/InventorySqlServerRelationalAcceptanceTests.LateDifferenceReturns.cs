using System.Globalization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Place = GoymenERP.Modules.Inventory.Application.InventoryLateDifferencePlaceV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>ALS-D176: however often goods come back and are sent out again, each kilogram keeps its own part of a later price. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>One sale of bought goods that come back rejected and are sent out again, through the real participants.</summary>
    private sealed class SaleAndReturns(Run run, InventoryGoodsReceiptRequestV1 goods, InventoryDefiniteShipmentResultV1 sale, Guid instruction, decimal sold)
    {
        private int step;
        internal decimal AtCustomer { get; private set; } = sold;
        internal List<(Guid Id, decimal ToSend)> Returns { get; } = [];
        internal List<(Guid Id, int Return, decimal Kilograms)> Sendings { get; } = [];
        internal decimal InStock => decimal.Parse(goods.QuantityKg, CultureInfo.InvariantCulture) - AtCustomer;

        internal static async Task<SaleAndReturns> StartAsync(Run run, InventoryGoodsReceiptRequestV1 goods, decimal sold)
        {
            var sale = await ShipReceiptAsync(run, goods, sold);
            return new(run, goods, sale, await run.ScalarAsync<Guid>("SELECT SourceLineId FROM inventory.Movements WHERE Kind = 2"), sold);
        }

        internal async Task ReturnAsync(decimal kilograms)
        {
            var returned = new InventoryCustomerReturnRequestV1(CompanyA, Guid.NewGuid(), sale.ShipmentId, instruction, Guid.NewGuid(), Text(kilograms), Next(), null, null);
            await CommitReturnAsync(run, returned, Fresh(AllocationMetadata(run)));
            await DecideReturnAsync(run, returned.CustomerReturnId, new(Guid.NewGuid(), "1", "0", Text(kilograms), "SENTETIK ret", null, null),
                Fresh(AllocationMetadata(run)) with { ActorId = "SENTETIK-ikinci-kisi" });
            Returns.Add((returned.CustomerReturnId, kilograms));
            AtCustomer -= kilograms;
        }

        internal async Task SendAsync(int from, decimal kilograms)
        {
            var send = new InventoryCustomerReturnSendBackRequestV1(CompanyA, Guid.NewGuid(), Returns[from].Id, Guid.NewGuid(), Text(kilograms), Next(), null);
            await InventorySqlServerRelationalAcceptanceTests.SendAsync(run, send, Fresh(AllocationMetadata(run)));
            Returns[from] = Returns[from] with { ToSend = Returns[from].ToSend - kilograms };
            Sendings.Add((send.SendBackId, from, kilograms));
            AtCustomer += kilograms;
        }

        internal async Task CancelSendingAsync(int index)
        {
            var (id, from, kilograms) = Sendings[index];
            await CancelSendAsync(run, new(CompanyA, id, Guid.NewGuid(), Next()), Fresh(AllocationMetadata(run)));
            Sendings.RemoveAt(index);
            Returns[from] = Returns[from] with { ToSend = Returns[from].ToSend + kilograms };
            AtCustomer -= kilograms;
        }

        private DateTimeOffset Next() => At.AddHours(3).AddMinutes(++step);
        private static string Text(decimal kilograms) => kilograms.ToString("0.###", CultureInfo.InvariantCulture);
    }

    [SqlServerFact]
    public async Task Goods_returned_sent_back_and_returned_in_parts_bring_only_their_own_part_of_a_later_price()
    {
        await using var run = await Run.StartAsync();
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var way = await SaleAndReturns.StartAsync(run, goods, 9000m);
        var late = InvoiceCostEvent(goods, 10000m, 320000m);
        await ApplyInvoiceCost(run, late);

        await way.ReturnAsync(9000m);
        Assert.Equal([(Place.InStock, 20000m)], await PlacesAsync(run, late.EventId));
        await way.SendAsync(0, 9000m);
        Assert.Equal([(Place.InStock, 2000m), (Place.Sold, 18000m)], await PlacesAsync(run, late.EventId));
        await way.ReturnAsync(4500m);
        Assert.Equal([(Place.InStock, 11000m), (Place.Sold, 9000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((5500m, 32m), await PoolOfAsync(run, goods.ProductId));
        await way.ReturnAsync(1500m);
        Assert.Equal([(Place.InStock, 14000m), (Place.Sold, 6000m)], await PlacesAsync(run, late.EventId));
        await way.ReturnAsync(3000m);
        Assert.Equal([(Place.InStock, 20000m)], await PlacesAsync(run, late.EventId));
        Assert.Equal((10000m, 32m), await PoolOfAsync(run, goods.ProductId));
        // An invoice whose goods came back through the return record cannot be cancelled yet; the refusal moves nothing.
        await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() => CancelInvoiceCostAsync(run, CancellationOf(late)));
        Assert.Equal((10000m, 32m), await PoolOfAsync(run, goods.ProductId));
    }

    /// <summary>
    /// Sales returns, sendings, cancelled sendings, two part invoices and a refused cancellation of one, in any order. After every step each invoice's parts add
    /// up to its difference, each place has its kilograms times the difference, and the average is the price plus the differences in force.
    /// </summary>
    [CounterpartySqlServerTheory]
    [InlineData(11, 9000)]
    [InlineData(29, 9000)]
    [InlineData(47, 6000)]
    [InlineData(83, 10000)]
    [InlineData(101, 10000)]
    public async Task Every_kilogram_keeps_its_part_of_each_later_price_in_any_order_of_returns_and_sendings(int seed, int sold)
    {
        await using var run = await Run.StartAsync();
        var order = new Random(seed);
        var goods = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "10000", TradeGoods);
        var way = await SaleAndReturns.StartAsync(run, goods, sold);
        // 4,000 kg at 32 and 6,000 kg at 29: +8,000 and -6,000 over the same 10,000 kg.
        var waiting = new Queue<(WorkInboxEventV1 Invoice, decimal PerKilogram)>([(InvoiceCostEvent(goods, 4000m, 128000m), 0.8m), (InvoiceCostEvent(goods, 6000m, 174000m), -0.6m)]);
        var placed = new List<(WorkInboxEventV1 Invoice, decimal PerKilogram)>();
        var history = new List<string>();
        for (var step = 1; step <= 24; step++)
        {
            if (step % 7 == seed % 7 && waiting.TryDequeue(out var next))
            {
                history.Add("invoice");
                await ApplyInvoiceCost(run, next.Invoice);
                placed.Add(next);
            }
            else if (step == 20 && placed.Count > 0)
            {
                history.Add("invoice-cancel refused");
                await Assert.ThrowsAsync<InventoryPurchaseInvoiceCancellationException>(() => CancelInvoiceCostAsync(run, CancellationOf(placed[0].Invoice)));
            }
            else
            {
                var sendable = Enumerable.Range(0, way.Returns.Count).Where(index => way.Returns[index].ToSend > 0m).ToArray();
                var cancellable = Enumerable.Range(0, way.Sendings.Count).Where(index => way.Sendings[index].Kilograms <= way.AtCustomer).ToArray();
                var choices = new List<Func<Task>>();
                if (way.AtCustomer > 0m) choices.Add(() => { var kilograms = Pick(way.AtCustomer); history.Add($"return {kilograms}"); return way.ReturnAsync(kilograms); });
                if (sendable.Length > 0)
                    choices.Add(() => { var from = sendable[order.Next(sendable.Length)]; var kilograms = Pick(way.Returns[from].ToSend); history.Add($"send {kilograms}"); return way.SendAsync(from, kilograms); });
                if (cancellable.Length > 0)
                    choices.Add(() => { var index = cancellable[order.Next(cancellable.Length)]; history.Add($"cancel {way.Sendings[index].Kilograms}"); return way.CancelSendingAsync(index); });
                await choices[order.Next(choices.Count)]();
            }

            var told = $"seed {seed}: {string.Join(", ", history)}";
            foreach (var (invoice, perKilogram) in placed)
            {
                var (amounts, kilograms) = await SharesAsync(run, invoice.EventId);
                // The parts add up exactly; each was cut to a whole kuruş when the invoice came.
                Assert.True(10000m * perKilogram == amounts.Item1 + amounts.Item2 && Math.Abs(way.InStock * perKilogram - amounts.Item1) <= 0.02m && (way.InStock, way.AtCustomer) == kilograms,
                    $"{told}: stock {way.InStock}, customer {way.AtCustomer}, places {amounts}, kilograms {kilograms}");
            }

            if (way.InStock > 0m)
            {
                var pool = await PoolOfAsync(run, goods.ProductId);
                // The average has four decimals: on 10,000 kg a step may round away half a lira, once for the goods and once for each invoice.
                Assert.True(way.InStock == pool.Item1 && Math.Abs(way.InStock * (30m + placed.Sum(item => item.PerKilogram) - pool.Item2!.Value)) <= 1.5m * step, $"{told}: pool {pool}");
            }
        }

        // A quarter of the time everything, otherwise some part with odd grams.
        decimal Pick(decimal most) => order.Next(4) == 0 ? most : Math.Max(0.001m, Math.Round(most * (decimal)order.NextDouble(), 3));
    }

    /// <summary>In the stock and with the customer; no other place may hold anything here.</summary>
    private static async Task<((decimal, decimal) Amounts, (decimal, decimal) Kilograms)> SharesAsync(Run run, Guid source)
    {
        Assert.All(await PlacesAsync(run, source), place => Assert.True(place.Item1 is Place.InStock or Place.Sold, place.ToString()));
        await using var context = run.Context(CompanyA);
        var entries = await context.LateDifferenceEntries.AsNoTracking().Where(row => row.SourceEventId == source).ToListAsync();
        return ((Of(Place.InStock, row => row.AmountRatioJson), Of(Place.Sold, row => row.AmountRatioJson)),
            (Of(Place.InStock, row => row.QuantityKgRatioJson), Of(Place.Sold, row => row.QuantityKgRatioJson)));

        decimal Of(Place place, Func<LateDifferenceEntryRow, string> figure) => LateDifferenceParts.Sum(entries.Where(row => row.Place == (int)place)
            .Select(row => System.Text.Json.JsonSerializer.Deserialize<InventoryExactCostRatioV1>(figure(row), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!.Value())).Round(8);
    }

    /// <summary>URT-D128: finished goods bought from somebody else and other goods bought for sale are one class with one average.</summary>
    [SqlServerFact]
    public async Task Bought_finished_goods_join_the_average_of_trade_goods()
    {
        await using var run = await Run.StartAsync();
        var trade = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "1000", InventoryAccountClassV1.Trade);
        await SeedInvoiceCostReceipt(run, 36m, documentsComplete: true, quantity: "500", InventoryAccountClassV1.FinishedPurchased);

        Assert.Equal([(1, 1500m, 32m)], await ClassPoolsAsync(run, trade.LocationId));
        Assert.Equal(InventoryAccountClassV1.Trade, InventoryCostClasses.NameOf(InventoryCostClasses.Of(InventoryAccountClassV1.FinishedPurchased)));
    }
}
