using System.Text.Json;
using GoymenERP.Api.InventoryRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Costing;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using ProcessingCodes = GoymenERP.Modules.Inventory.Application.InventorySubcontractProcessingCodesV1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>URT-D127 on real SQL: 10.000 kg at 30 TL leave, coated goods come back, the coating is invoiced at 50.000 TL. SENTETIK.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Goods_a_subcontractor_made_carry_their_material_from_the_return_on_and_the_invoiced_service_stays_beside_it()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddSubcontractProcessings().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var material = Assert.Single((await way.ReadAsync()).Materials);
        Assert.Equal((way.Label, "10000", way.Party), (material.LabelId, material.QuantityKg, material.SubcontractorPartyId));

        var metadata = Metadata(run);
        var request = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 10000m)]);
        var recorded = await way.RecordAsync(request, metadata);
        Assert.Equal((false, "Recorded", "10000", "0"), (recorded.IsReplay, recorded.Processing.Status, recorded.Processing.OutputKg, recorded.Processing.LossPercent));
        Assert.True((await way.RecordAsync(request, metadata)).IsReplay);
        Assert.Equal((409, ProcessingCodes.DocumentAlreadyRecorded), await way.RefusalAsync(() => way.RecordAsync(request with { ProcessingId = Guid.NewGuid() })));
        // The material is gone and the goods are here with its cost; the service is awaited, which is not zero (URT-D131).
        Assert.Empty((await way.ReadAsync()).Materials);
        Assert.Equal(Waiting, await way.CostAsync(request));
        Assert.Equal((10000m, 30m), await way.AverageAsync());
        Assert.Null(Assert.Single((await way.ReadAsync(withCost: false)).Processings).Cost);
        // LOJ-D33: goods that were processed give no right to send again.
        Assert.Equal(("10000", "10000", "0", "0"), await way.Way.RemainingAsync());

        var invoice = way.ServiceInvoice(50000m);
        await ApplyInvoiceCost(run, invoice.Event);
        await ApplyInvoiceCost(run, invoice.Event);
        Assert.Equal(("50000.00", false, false), Assert.Single((await way.ReadAsync()).ServiceInvoices!.Select(line => (line.NetTl, line.IsShared, line.IsLinked))));
        var linking = Metadata(run);
        Assert.False((await way.LinkAsync([invoice.LineId], [request.ProcessingId], linking)).IsReplay);
        Assert.True((await way.LinkAsync([invoice.LineId], [request.ProcessingId], linking)).IsReplay);

        // In stock 30, service 5, 35 for management. What Accounting is told of the stock holds no service, before or after.
        Assert.Equal(new InventorySubcontractProcessingCostV1("Recorded", "300000.00", "30.00", "30.00",
            new("50000.00", "5.00", new("50000.00", "0.00", "0.00", "0.00")), "35.00"), await way.CostAsync(request));
        Assert.Equal((10000m, 30m), await way.AverageAsync());
        await using (var told = run.Context(CompanyA))
        {
            var payload = Assert.Single(await told.OutboxMessages.AsNoTracking().Where(row => row.EventType == InventoryProductionCostOutboxV1.OutputCostRecordedEventType)
                .Select(row => row.PayloadJson).ToListAsync());
            Assert.Contains("\"inputTotalTl\":\"300000.00\"", payload, StringComparison.Ordinal);
            Assert.Contains(InventoryProductionCostOutboxV1.MaterialOnly, payload, StringComparison.Ordinal);
            Assert.DoesNotContain("service", payload, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal((409, ProcessingCodes.CostAlreadyRecorded), await way.RefusalAsync(() => way.LinkAsync([invoice.LineId], [request.ProcessingId])));
        Assert.Equal((409, ProcessingCodes.CostAlreadyRecorded), await way.RefusalAsync(() => way.ReverseAsync(request.ProcessingId)));
        // A cancelled service is awaited again; the stock never had it, and another invoice can be linked.
        await CancelInvoiceCostAsync(run, CancellationOf(invoice.Event));
        Assert.Equal(Waiting, await way.CostAsync(request));
        Assert.Equal((10000m, 30m), await way.AverageAsync());
        var corrected = way.ServiceInvoice(40000m);
        await ApplyInvoiceCost(run, corrected.Event);
        await way.LinkAsync([corrected.LineId], [request.ProcessingId]);
        Assert.Equal("34.00", (await way.CostAsync(request))!.TlPerKg);
        Assert.Equal(52748, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        await using var foreign = run.Store(CompanyB);
        Assert.Empty((await foreign.Store.ReadSubcontractProcessingsAsync(way.Way.OrderId, "SENTETIK", true)).Processings);
    }

    private static readonly InventorySubcontractProcessingCostV1 Waiting = new("WaitingService", "300000.00", "30.00", "30.00", null, null);

    /// <summary>KLN-D123: the amount goes by the kilograms that came back; the parts make the whole.</summary>
    [SqlServerFact]
    public async Task One_service_invoice_is_shared_by_two_returns_to_the_last_kurus()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var first = await way.RequestAsync("IRS-1", 6100m, [("GoodProduct", 6000m)], loss: 100m);
        await way.RecordAsync(first);
        var second = await way.RequestAsync("IRS-2", 3900m, [("GoodProduct", 2000m), ("SecondQuality", 1000m), ("Scrap", 850m)], loss: 50m);
        await way.RecordAsync(second);
        var invoice = way.ServiceInvoice(50000m);
        await ApplyInvoiceCost(run, invoice.Event);
        var unshared = way.ServiceInvoice(100m, Guid.NewGuid());
        await ApplyInvoiceCost(run, unshared.Event);
        Assert.Equal((409, ProcessingCodes.ServiceInvoiceNotAvailable),
            await way.RefusalAsync(() => way.LinkAsync([unshared.LineId], [first.ProcessingId])));

        await way.LinkAsync([invoice.LineId], [first.ProcessingId, second.ProcessingId]);

        // 9.000 kg came back: 50.000 x 6.000 / 9.000 and the rest.
        Assert.Equal(50000m, await run.ScalarAsync<decimal>("SELECT SUM(ShareTl) FROM inventory.SubcontractProcessingServices"));
        Assert.Equal("33333.33", (await way.CostAsync(first))!.Service!.Tl);
        Assert.Equal("16666.67", (await way.CostAsync(second))!.Service!.Tl);
        // 6.100 x 30 / 6.000: the loss stays in the cost of the goods; and 33.333,33 / 6.000 beside it.
        Assert.Equal(("30.50", "5.5556", "36.0556"), (await way.CostAsync(first)) is { } shown ? (shown.StockTlPerKg, shown.Service!.TlPerKg, shown.TlPerKg) : default);
        await using var verify = run.Context(CompanyA);
        var stored = await verify.ManufacturingCostGenerations.AsNoTracking().Select(row => row.LastResultJson).ToListAsync();
        Assert.Equal(2, stored.Count);
        var events = await verify.OutboxMessages.AsNoTracking().Where(row => row.EventType == InventoryProductionCostOutboxV1.OutputCostRecordedEventType).ToListAsync();
        Assert.Equal(2, events.Count);
        Assert.All(events, row => Assert.DoesNotContain("service", row.PayloadJson, StringComparison.OrdinalIgnoreCase));
        Assert.Equal((409, ProcessingCodes.ServiceInvoiceNotAvailable), await way.SpentInvoiceAsync(invoice.LineId, run));
    }

    [SqlServerFact]
    public async Task A_loss_above_the_tolerance_moves_nothing_until_another_person_approves_it()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var request = await way.RequestAsync("IRS-1", 5000m, [("GoodProduct", 4899m)], loss: 101m);
        var waiting = (await way.RecordAsync(request)).Processing;
        Assert.Equal(("Pending", "2.02", "2", true), (waiting.Status, waiting.LossPercent, waiting.TolerancePercent, waiting.IsOwnRecord));
        Assert.Equal("10000", Assert.Single((await way.ReadAsync()).Materials).QuantityKg);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceId = @id", ("@id", request.ProcessingId)));

        await using (var reader = run.Store(CompanyA))
        {
            var open = Assert.Single((await reader.Store.ReadWaitingSubcontractProcessingsAsync("SENTETIK", false)).Items);
            Assert.Equal((request.ProcessingId, false), (open.ProcessingId, open.IsOwnRecord));
        }

        Assert.Equal((409, ProcessingCodes.SamePerson), await way.RefusalAsync(() => way.DecideAsync(request.ProcessingId, true, Metadata(run))));
        var other = Metadata(run) with { ActorId = Guid.NewGuid().ToString("D") };
        Assert.Equal(("Rejected", "SENTETIK karar"), Closed((await way.DecideAsync(request.ProcessingId, false, other)).Processing));
        Assert.Equal((409, ProcessingCodes.StateConflict), await way.RefusalAsync(() => way.DecideAsync(request.ProcessingId, true, other with { IdempotencyKey = "SENTETIK-again" })));

        // A rejected return frees the subcontractor's document number.
        var corrected = await way.RequestAsync("IRS-1", 5000m, [("GoodProduct", 4899m)], loss: 101m);
        await way.RecordAsync(corrected);
        var approved = await way.DecideAsync(corrected.ProcessingId, true, other with { IdempotencyKey = "SENTETIK-approve" });
        Assert.Equal(("Recorded", "SENTETIK karar"), Closed(approved.Processing));
        Assert.Equal("5000", Assert.Single((await way.ReadAsync()).Materials).QuantityKg);
        Assert.Equal(4899m, await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @id",
            ("@id", approved.Processing.Outputs[0].LabelId)));
        // Exactly the tolerance needs nobody.
        Assert.Equal("Recorded", (await way.RecordAsync(await way.RequestAsync("IRS-2", 5000m, [("GoodProduct", 4900m)], loss: 100m))).Processing.Status);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.SubcontractProcessings SET ClosedBy = RecordedBy WHERE Status = 'Recorded' AND ClosedBy IS NOT NULL"))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE inventory.SubcontractProcessings SET ClosedBy = NULL, ClosedAtUtc = NULL, ClosingReason = NULL WHERE LossKg = 101 AND Status = 'Recorded'"))).Number);

        await using (var reader = run.Store(CompanyA))
            Assert.Empty((await reader.Store.ReadWaitingSubcontractProcessingsAsync("SENTETIK", false)).Items);

        static (string, string?) Closed(InventorySubcontractProcessingViewV1 view) => (view.Status, view.ClosingReason);
    }

    [SqlServerFact]
    public async Task A_return_recorded_wrongly_is_taken_back_and_the_material_has_its_old_place_kilograms_and_cost()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var wrong = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 9000m), ("Scrap", 1000m)]);
        var view = (await way.RecordAsync(wrong)).Processing;

        var undone = await way.ReverseAsync(wrong.ProcessingId);

        Assert.Equal(("Reversed", "SENTETIK yanlis"), (undone.Processing.Status, undone.Processing.ClosingReason));
        Assert.Equal((409, ProcessingCodes.StateConflict), await way.RefusalAsync(() => way.ReverseAsync(wrong.ProcessingId)));
        Assert.Equal((way.Label, "10000"), Assert.Single((await way.ReadAsync()).Materials.Select(item => (item.LabelId, item.QuantityKg))));
        foreach (var output in view.Outputs)
            Assert.Equal(0m, await run.ScalarAsync<decimal>("SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @id", ("@id", output.LabelId)));

        // Recorded again under the same document; the goods that were sold cannot be taken back.
        var right = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 10000m)]);
        var again = (await way.RecordAsync(right)).Processing;
        Assert.Equal("300000.00", again.Cost!.MaterialTl);
        var sold = await SellAsync(run, way.Location, again.Outputs[0].LabelId, 4000m);
        Assert.Equal((409, ProcessingCodes.GoodsUsed), await way.RefusalAsync(() => way.ReverseAsync(right.ProcessingId)));

        // Sold before the service was invoiced: the sale costs its material at once, and its part of the service is told beside it.
        Assert.Equal(("WaitingService", null), await ServiceOfAsync());
        var invoice = way.ServiceInvoice(50000m);
        await ApplyInvoiceCost(run, invoice.Event);
        await way.LinkAsync([invoice.LineId], [right.ProcessingId]);
        Assert.Equal((6000m, 30m), await way.AverageAsync());
        Assert.Equal(new InventorySubcontractServiceSplitV1("30000.00", "20000.00", "0.00", "0.00"), (await way.CostAsync(right))!.Service!.Split);
        Assert.Equal(("Recorded", "20000.00"), await ServiceOfAsync());
        await using var verify = run.Context(CompanyA);
        Assert.Equal(120000m, await verify.MovementCostStamps.AsNoTracking().Where(row => row.MovementId == sold
            && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).Select(row => row.Amount).SingleAsync());
        Assert.Empty(await verify.ShipmentCostCompletions.AsNoTracking().ToListAsync());

        async Task<(string, string?)> ServiceOfAsync()
        {
            await using var context = run.Context(CompanyA);
            var service = await SubcontractServiceShares.OfShipmentAsync(context, CompanyA, again.Outputs[0].LabelId, 4000m, default);
            return (service!.Status, service.Tl);
        }
    }

    [SqlServerFact]
    public async Task Goods_whose_scrap_has_no_price_come_in_and_get_their_cost_when_it_is_there()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        way.ScrapPrice = null;
        var request = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 9000m), ("Scrap", 1000m)]);
        var goods = (await way.RecordAsync(request)).Processing.Outputs[0].LabelId;
        Assert.Equal(new InventorySubcontractProcessingCostV1("MaterialCostMissing", "300000.00", "30.00", null, null, null), await way.CostAsync(request));
        Assert.Null(await way.AverageAsync());
        await SellAsync(run, way.Location, goods, 1000m);
        var invoice = way.ServiceInvoice(45000m);
        await ApplyInvoiceCost(run, invoice.Event);
        Assert.Equal((409, ProcessingCodes.ScrapPriceMissing), await way.RefusalAsync(() => way.LinkAsync([invoice.LineId], [request.ProcessingId])));

        way.ScrapPrice = 10m;
        await way.LinkAsync([invoice.LineId], [request.ProcessingId]);
        // (300.000 - 1.000 x 10) / 9.000 in stock, 45.000 / 9.000 beside it.
        Assert.Equal(("32.2222", "5.00", "37.2222"), (await way.CostAsync(request)) is { } shown ? (shown.StockTlPerKg, shown.Service!.TlPerKg, shown.TlPerKg) : default);
        await using var verify = run.Context(CompanyA);
        var completion = await verify.ShipmentCostCompletions.AsNoTracking().SingleAsync();
        // The scrap is of the same card here, so the average of the place is 300.000 / 10.000.
        Assert.Equal(30000m, JsonSerializer.Deserialize<StoredShipmentCostCompletion>(completion.ResultJson, WeighingJson)!.ShipmentValue.Value().Round(1));
    }

    /// <summary>URT-D130: goods whose service is awaited are sold and shipped; only the service waits.</summary>
    [SqlServerFact]
    public async Task A_sale_beside_goods_whose_service_is_awaited_costs_the_material_at_once_and_keeps_it()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var first = await way.RequestAsync("IRS-1", 4000m, [("GoodProduct", 4000m)]);
        var finished = (await way.RecordAsync(first)).Processing.Outputs[0].LabelId;
        var one = way.ServiceInvoice(24000m);
        await ApplyInvoiceCost(run, one.Event);
        await way.LinkAsync([one.LineId], [first.ProcessingId]);
        Assert.Equal((4000m, 30m), await way.AverageAsync());
        var before = await SellAsync(run, way.Location, finished, 1000m);

        var second = await way.RequestAsync("IRS-2", 6000m, [("GoodProduct", 6000m)]);
        await way.RecordAsync(second);
        var beside = await SellAsync(run, way.Location, finished, 1000m);
        Assert.Equal((30000m, 30000m), (await AmountAsync(before), await AmountAsync(beside)));

        var two = way.ServiceInvoice(30000m);
        await ApplyInvoiceCost(run, two.Event);
        await way.LinkAsync([two.LineId], [second.ProcessingId]);
        await using var verify = run.Context(CompanyA);
        Assert.Empty(await verify.ShipmentCostCompletions.AsNoTracking().ToListAsync());
        Assert.Equal((8000m, 30m), await way.AverageAsync());
        // 24.000 and 30.000 of service: 2.000 of 4.000 kg were sold, and none of the second return.
        Assert.Equal(new InventorySubcontractServiceSplitV1("12000.00", "12000.00", "0.00", "0.00"), (await way.CostAsync(first))!.Service!.Split);
        Assert.Equal("0.00", (await way.CostAsync(second))!.Service!.Split!.SoldTl);

        async Task<decimal?> AmountAsync(Guid movement)
        {
            await using var context = run.Context(CompanyA);
            return await context.MovementCostStamps.AsNoTracking().Where(row => row.MovementId == movement
                && row.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira).Select(row => row.Amount).SingleAsync();
        }
    }

    [SqlServerFact]
    public async Task Kilograms_that_do_not_balance_and_goods_that_are_not_ours_or_not_there_are_refused()
    {
        await using var run = await Run.StartAsync();
        var way = await ProcessingWay.StartAsync(run, 10000m);
        var request = await way.RequestAsync("IRS-1", 10000m, [("GoodProduct", 9900m)]);
        Assert.Equal((409, ProcessingCodes.KilogramsNotBalanced), await way.RefusalAsync(() => way.RecordAsync(request)));
        Assert.Equal((400, InventoryTransferCodesV1.ValidationFailed),
            await way.RefusalAsync(() => way.RecordAsync(request with { LossKg = "100", LossReason = null })));
        request = request with { LossKg = "100", LossReason = "SENTETIK fire" };
        Assert.Equal((409, ProcessingCodes.MaterialNotAvailable),
            await way.RefusalAsync(() => way.RecordAsync(request with { SubcontractOrderId = Guid.NewGuid() })));
        var here = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: "100");
        Assert.Equal((409, ProcessingCodes.MaterialNotAvailable), await way.RefusalAsync(() => way.RecordAsync(request with
        {
            Inputs = [request.Inputs[0] with { LabelId = here.LabelId }],
        })));
        var more = await way.RequestAsync("IRS-1", 10001m, [("GoodProduct", 10001m)]);
        Assert.Equal((409, ProcessingCodes.MaterialNotEnough), await way.RefusalAsync(() => way.RecordAsync(more)));
        Assert.Equal((409, InventoryTransferCodesV1.LabelVersionConflict), await way.RefusalAsync(() => way.RecordAsync(request with
        {
            Inputs = [request.Inputs[0] with { ExpectedLabelVersion = "999" }],
        })));
        // A customer's goods processed for the customer never enter our cost.
        await run.ExecuteAsync("UPDATE inventory.Balances SET OwnerKind = 2, OwnerId = @owner WHERE LabelId = @id AND QuantityKg > 0",
            ("@owner", Guid.NewGuid()), ("@id", way.Label));
        Assert.Equal((409, ProcessingCodes.MaterialNotAvailable), await way.RefusalAsync(() => way.RecordAsync(request)));
        Assert.True((await way.ReadAsync()).HasOtherGoods);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.SubcontractProcessings"));
    }

    private sealed class ProcessingWay(Run run, SubcontractWay way, Guid location, Guid label, InventoryGoodsReceiptRequestV1 receipt)
    {
        private static Guid Coated { get; } = Guid.Parse("7f052748-0000-4000-8000-000000000001");
        private static readonly InventorySubcontractProcessingFactsV1 Facts = new(
            new Dictionary<Guid, InventorySubcontractProcessingProductV1> { [Coated] = new("SENTETIK-KAPLI", "SENTETIK kaplanmis sac") }, 2m, "SENTETIK/v1");

        public SubcontractWay Way => way;
        public decimal? ScrapPrice { get; set; } = 10m;
        public Guid Label => label;
        public InventoryGoodsReceiptRequestV1 Receipt => receipt;
        public Guid Party => way.Party;
        public Guid Location => location;

        public static async Task<ProcessingWay> StartAsync(Run run, decimal kilograms)
        {
            var way = await SubcontractWay.StartAsync(run);
            var receipt = await SeedInvoiceCostReceipt(run, 30m, documentsComplete: true, quantity: kilograms.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            way.Add(receipt.LabelId, receipt.ProductId);
            await way.MoveAsync(receipt.LabelId, kilograms, back: false);
            return new(run, way, receipt.LocationId, receipt.LabelId, receipt);
        }

        public async Task<RecordInventorySubcontractProcessingV1> RequestAsync(string document, decimal input, (string Class, decimal Kg)[] outputs, decimal loss = 0m)
        {
            var version = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", label));
            return new(Guid.NewGuid(), way.OrderId, document, SettingsManufacturingProcessesV1.Paint, InventoryBusinessDays.DayOf(DateTimeOffset.UtcNow), location,
                [new(label, Text(version), Text(input))],
                [.. outputs.Select(output => new InventorySubcontractProcessingOutputV1(output.Class, Coated, "1", $"SYN-{Guid.NewGuid():N}"[..20], Text(output.Kg)))],
                Text(loss), loss == 0m ? null : "SENTETIK kaplama firesi");

            static string Text(decimal value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        public async Task<InventorySubcontractProcessingResultV1> RecordAsync(RecordInventorySubcontractProcessingV1 request, InventoryCommandMetadata? metadata = null)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.RecordSubcontractProcessingAsync(request, Facts, CalculateAsync, true, metadata ?? Metadata(run), Authorized);
        }

        public async Task<InventorySubcontractProcessingResultV1> DecideAsync(Guid processingId, bool approve, InventoryCommandMetadata metadata)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.DecideSubcontractProcessingAsync(processingId, new(approve, "SENTETIK karar"), CalculateAsync, true, metadata, Authorized);
        }

        public async Task<InventorySubcontractProcessingResultV1> ReverseAsync(Guid processingId)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.ReverseSubcontractProcessingAsync(processingId, new("SENTETIK yanlis"), true, Metadata(run), Authorized);
        }

        public async Task<InventorySubcontractServiceCostResultV1> LinkAsync(Guid[] lines, Guid[] processings, InventoryCommandMetadata? metadata = null)
        {
            var request = new LinkInventorySubcontractServiceCostV1(way.OrderId, lines, processings);
            metadata ??= Metadata(run);
            await using var scope = run.Store(CompanyA);
            return await scope.Store.LinkSubcontractServiceCostAsync(request, CalculateAsync, metadata, Authorized);
        }

        private Task<InventorySubcontractCostAnswerV1> CalculateAsync(InventorySubcontractCostInputV1 input, CancellationToken token) =>
            new InventorySubcontractCostCalculator(new ScrapInCost(), new ScrapAt(ScrapPrice)).CalculateAsync(CompanyA, input, token);

        public async Task<InventorySubcontractProcessingsV1> ReadAsync(bool withCost = true)
        {
            await using var scope = run.Store(CompanyA);
            return await scope.Store.ReadSubcontractProcessingsAsync(way.OrderId, "SENTETIK", withCost);
        }

        public async Task<InventorySubcontractProcessingCostV1?> CostAsync(RecordInventorySubcontractProcessingV1 request) =>
            (await ReadAsync()).Processings.Single(row => row.ProcessingId == request.ProcessingId).Cost;

        public async Task<(decimal? Kg, decimal? TlPerKg)?> AverageAsync()
        {
            await using var context = run.Context(CompanyA);
            var row = await context.AverageCostLedger.AsNoTracking().SingleOrDefaultAsync(row => row.LocationId == location && row.ProductId == Coated);
            return row is null ? null : (row.QuantityKg, row.AverageCostPerKg);
        }

        public async Task<(int, string)> RefusalAsync(Func<Task> act)
        {
            var refused = await Assert.ThrowsAsync<InventoryTransferException>(act);
            return (refused.Status, refused.Code);
        }

        /// <summary>A line that already paid for one return pays for no other.</summary>
        public async Task<(int, string)> SpentInvoiceAsync(Guid lineId, Run owner)
        {
            Assert.Empty((await ReadAsync()).Materials);
            var seeded = await SeedInvoiceCostReceipt(owner, 30m, documentsComplete: true, quantity: "100");
            way.Add(seeded.LabelId, seeded.ProductId);
            way.OrderedKg = 20000m;
            await way.MoveAsync(seeded.LabelId, 100m, back: false);
            var version = await owner.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", seeded.LabelId));
            var third = (await RequestAsync("IRS-3", 100m, [("GoodProduct", 100m)])) with { Inputs = [new(seeded.LabelId, $"{version}", "100")] };
            await RecordAsync(third);
            return await RefusalAsync(() => LinkAsync([lineId], [third.ProcessingId]));
        }

        public (WorkInboxEventV1 Event, Guid LineId) ServiceInvoice(decimal net, params Guid[] alsoFor)
        {
            var line = Guid.NewGuid();
            var tax = new GoymenERP.Modules.Purchasing.Domain.Services.PurchaseServiceTax(false, null, "SENTETIK", false, null, null, 1);
            var source = new PurchaseInvoiceFinalizedPayloadV1(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), SettingsCurrencyIdentitiesV1.TurkishLira, null, net,
                null, CompanyA, net, 0m, 0m, null, null, null,
                [new(line, 1, "Service", "service", 0m, net, 0m, 0m, null, null, null,
                    SubcontractTaxSources: [.. new[] { way.OrderId }.Concat(alsoFor).Select(order => new PurchaseInvoiceSubcontractTaxSourceV1(order, 1, Guid.NewGuid(), tax))])],
                new(2026, 10, 1), "SENTETIK-finalizer", OfficialDocument: new(Guid.NewGuid(), 1, new string('a', 64), Guid.NewGuid()));
            return (new(PurchaseInvoiceFinalizedEventV1.SourceName, Guid.NewGuid(), CompanyA, PurchaseInvoiceFinalizedEventV1.EventType,
                PurchaseInvoiceFinalizedEventV1.SchemaVersion, JsonSerializer.Serialize(source, PurchaseCostJson), GoodsReceiptTime.AddDays(7),
                "SENTETIK-service-invoice", null), line);
        }
    }

    private sealed class ScrapInCost : IManufacturingScrapCostPolicyReadPortV1
    {
        public Task<ManufacturingScrapCostPolicySnapshotV1?> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult<ManufacturingScrapCostPolicySnapshotV1?>(new(companyId, true, "SENTETIK"));
    }

    private sealed class ScrapAt(decimal? price) : IManufacturingMonthlyScrapPriceReaderV1
    {
        public Task<ScrapPriceInput> ReadScrapPriceAsync(Guid companyId, ScrapPricePeriod period, CancellationToken cancellationToken = default) =>
            Task.FromResult(price is { } value ? new ScrapPriceInput(ScrapPriceReadStatus.Value, value) : ScrapPriceInput.Missing);
    }
}
