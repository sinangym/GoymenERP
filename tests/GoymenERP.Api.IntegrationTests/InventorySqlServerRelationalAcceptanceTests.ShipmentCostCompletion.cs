using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D534, SENTETIK: two equal receipts are in stock, one at 30 TL/kg and one without a cost. One leaves, then the invoice of the
/// second says 40 TL/kg: the average of the day of the sale is 35 TL.
/// </summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [CounterpartySqlServerTheory]
    [InlineData(false, "0", "-5")]
    [InlineData(false, "0.02", "-5")]
    [InlineData(true, "0", "35")]
    public async Task A_late_invoice_completes_the_waiting_shipment_at_the_average_of_its_day_and_charges_nothing_twice(bool pricedLeaves,
        string excess, string adjustmentPerKg)
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddShipmentCostCompletions().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var priced = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true);
        var unpriced = await SeedInvoiceCostReceipt(run, null, documentsComplete: true);
        var kg = decimal.Parse(unpriced.QuantityKg, CultureInfo.InvariantCulture);
        var entryKg = decimal.Parse(excess, CultureInfo.InvariantCulture);
        var shipment = await ShipReceiptAsync(run, pricedLeaves ? priced : unpriced, kg + entryKg);
        await using (var before = run.Context(CompanyA))
        {
            Assert.Single((await WaitingCostsAsync(before, CompanyA))!.Items);
        }

        var invoice = InvoiceCostEvent(unpriced, 4m, 40m * kg);
        await ApplyInvoiceCostCore(run, invoice, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, invoice, new FirstCostPrerequisites());

        await using (var reads = run.Context(CompanyA))
        {
            Assert.Empty((await WaitingCostsAsync(reads, CompanyA))!.Items);
            var cost = await ShipmentCostReader(reads, CompanyA).GetByShipmentAsync(CompanyA, shipment.ShipmentId);
            var late = cost.LateCompletion!;
            Assert.Null(cost.Lines.Single().Tl.Amount);
            Assert.Equal((35m, 35m * (kg + entryKg), 35m * entryKg, "SENTETIK-finalizer"), (late.UnitCostTl, Exact(late.ShipmentValueTl.Value()),
                Exact(late.WeighingEntryValueTl.Value()), late.CompletedBy));
            Assert.Equal(decimal.Parse(adjustmentPerKg, CultureInfo.InvariantCulture) * kg + 35m * entryKg,
                Exact(late.CostOfSalesAdjustmentTl.Value()));

            // What is left is worth what both receipts cost less what the shipment took of them.
            Assert.Equal((35m, kg), await ReceiptPoolAsync(reads, unpriced));
            var announced = JsonSerializer.Deserialize<InventoryShipmentCostCompletedV1>((await reads.OutboxMessages.AsNoTracking()
                .SingleAsync(row => row.EventType == InventoryShipmentCostCompletedOutboxV1.EventType)).PayloadJson, WeighingJson)!;
            Assert.Equal((shipment.ShipmentId, shipment.MovementId, late.CompletionId), (announced.ShipmentId, announced.MovementId, announced.CompletionId));
            // Both days travel: the sale's month may be closed when the cost comes.
            var days = (IstanbulDay(At.AddHours(2)), IstanbulDay(late.CompletedAtUtc));
            Assert.NotEqual(days.Item1, days.Item2);
            Assert.Equal(days, (announced.SaleDate, announced.CompletedOn));
            var valued = await reads.OutboxMessages.AsNoTracking().Where(row =>
                row.EventType == InventoryWeighingDifferenceOutboxV1.ValuedEventType).Select(row => row.PayloadJson).ToListAsync();
            Assert.Equal(entryKg > 0m ? 1 : 0, valued.Count);
            Assert.All(valued, json =>
            {
                var entry = JsonSerializer.Deserialize<InventoryWeighingDifferenceEntryValuedV1>(json, WeighingJson)!;
                Assert.Equal((days.Item1, (DateOnly?)days.Item2), (entry.SaleDate, entry.CompletedOn));
            });
            // Accounting finds the stock exit again: what the label gave and what entered with the shipment.
            var physical = (await reads.OutboxMessages.AsNoTracking().Select(row => row.PayloadJson).ToListAsync())
                .Where(json => json.Contains("weighingEntryKg", StringComparison.Ordinal) && json.Contains("physicalSourceJson", StringComparison.Ordinal));
            Assert.Equal(entryKg > 0m && !pricedLeaves ? 1 : 0, physical.Count());
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = @type",
            ("@type", InventoryShipmentCostCompletedOutboxV1.SourceOperation)));
        Assert.Equal(52678, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);

        // The goods come back at the cost the shipment got, so the stock is worth both receipts again.
        await ReverseShipmentAsync(run, new(CompanyA, shipment.ShipmentId, Guid.NewGuid(), Guid.NewGuid(), At.AddHours(3), GoodsBackOn,
            GoodsBackReference), Metadata(run));
        await using var after = run.Context(CompanyA);
        Assert.Equal((35m, 2m * kg), await ReceiptPoolAsync(after, unpriced));
    }

    [SqlServerFact]
    public async Task A_shipment_waits_until_the_whole_entry_is_invoiced()
    {
        await using var run = await Run.StartAsync();
        await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true);
        var unpriced = await SeedInvoiceCostReceipt(run, null, documentsComplete: true);
        var kg = decimal.Parse(unpriced.QuantityKg, CultureInfo.InvariantCulture);
        await ShipReceiptAsync(run, unpriced, kg);

        await ApplyInvoiceCostCore(run, InvoiceCostEvent(unpriced, 2m, 25m * kg), new FirstCostPrerequisites());
        await using (var half = run.Context(CompanyA))
        {
            Assert.Single((await WaitingCostsAsync(half, CompanyA))!.Items);
            Assert.Equal(0, await half.ShipmentCostCompletions.CountAsync());
        }

        await ApplyInvoiceCostCore(run, InvoiceCostEvent(unpriced, 2m, 15m * kg), new FirstCostPrerequisites());

        await using var reads = run.Context(CompanyA);
        var row = await reads.ShipmentCostCompletions.AsNoTracking().SingleAsync();
        var stored = JsonSerializer.Deserialize<StoredShipmentCostCompletion>(row.ResultJson, WeighingJson)!;
        // 25 + 15 TL for the two halves: both invoices' own charges count.
        Assert.Equal((35m, 40m * kg, -5m * kg), (row.UnitCostPerKg, Exact(stored.RecognizedShare.Value()),
            Exact(stored.CostOfSalesAdjustment.Value())));

        // The next invoice of the same product has nothing to do with the completed shipment: it goes through and leaves it alone.
        var next = await SeedInvoiceCostReceipt(run, null, documentsComplete: true);
        await ApplyInvoiceCostCore(run, InvoiceCostEvent(next, 4m, 65m * kg), new FirstCostPrerequisites());

        await using var later = run.Context(CompanyA);
        Assert.Equal(row.ResultJson, (await later.ShipmentCostCompletions.AsNoTracking().SingleAsync()).ResultJson);
        Assert.Equal(1, await later.OutboxMessages.CountAsync(message => message.EventType == InventoryShipmentCostCompletedOutboxV1.EventType));
        Assert.Equal((50m, 2m * kg), await ReceiptPoolAsync(later, next));
    }

    private static DateOnly IstanbulDay(DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(TimeSpan.FromHours(3)).DateTime);

    private static async Task<InventoryDefiniteShipmentResultV1> ShipReceiptAsync(Run run, InventoryGoodsReceiptRequestV1 receipt, decimal kg,
        decimal? reservedKg = null)
    {
        var allocationId = Guid.NewGuid();
        await using (var owner = run.Store(CompanyA))
        {
            await owner.Store.CreateAsync(new(allocationId, Guid.NewGuid(), Guid.NewGuid(), receipt.ProductId, "product-v1", receipt.LabelId,
                await LabelVersionAsync(owner.DbContext, receipt.LabelId),
                reservedKg?.ToString(CultureInfo.InvariantCulture) ?? receipt.QuantityKg, "Sentetik onaylı satış talebi referansı.", null),
                Metadata(run));
        }

        await using var context = run.Context(CompanyA);
        return await ShipReservedAsync(run, new(CompanyA, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), allocationId, "1", receipt.LabelId,
            await LabelVersionAsync(context, receipt.LabelId), Guid.NewGuid(), kg.ToString("0.###", CultureInfo.InvariantCulture),
            At.AddHours(2), RecordWeighingDifference: true), Metadata(run));

        static async Task<string> LabelVersionAsync(InventoryDbContext db, Guid labelId) =>
            (await db.Labels.AsNoTracking().Where(row => row.Id == labelId).Select(row => row.Version).SingleAsync())
                .ToString(CultureInfo.InvariantCulture);
    }

    private static async Task<(decimal? Average, decimal? Kilograms)> ReceiptPoolAsync(InventoryDbContext reads, InventoryGoodsReceiptRequestV1 receipt)
    {
        var pool = await reads.ExactCostPools.AsNoTracking().SingleAsync(row => row.ProductId == receipt.ProductId
            && row.LocationId == receipt.LocationId && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira);
        return (pool.AverageCostPerKg, Exact(JsonSerializer.Deserialize<InventoryExactCostRatioV1>(pool.QuantityRatioJson!, WeighingJson)!.Value()));
    }
}
