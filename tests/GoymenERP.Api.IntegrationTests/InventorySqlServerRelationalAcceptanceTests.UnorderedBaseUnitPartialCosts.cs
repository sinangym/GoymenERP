using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Partial_unordered_base_invoice_cost_is_retained_exactly_until_complete_pool_recognition_and_original_replay() => PartialBaseCostSql(false);

    [SqlServerFact]
    public Task Partial_unordered_base_final_share_failure_rolls_back_without_losing_prior_accepted_cost_and_same_event_retries() => PartialBaseCostSql(true);

    private static async Task PartialBaseCostSql(bool failFinalSave)
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL");
        var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 1m, 20.01m);
        var tail = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 80m);
        var physicalHash = await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId));
        var labelVersion = await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId));
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(labelVersion, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.ExactCostPools WHERE CurrencyId=@currency AND Status=2 AND AverageCostPerBaseUnit IS NULL AND QuantityRatioJson IS NULL", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        var firstJson = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", first.EventId));
        var saved = JsonSerializer.Deserialize<InventoryUnorderedBaseUnitInvoiceShareV1>(firstJson, PurchaseCostJson)!;
        Assert.Equal(1m, saved.MatchedQuantity); Assert.Equal(3m, saved.AcceptedQuantity); Assert.False(saved.PoolRecognized); Assert.Null(saved.Recognition);
        Assert.Equal(0, saved.InvoiceValue.Value().CompareTo(ExactCostRatio.Of(20.01m)));
        if (failFinalSave)
        {
            await Assert.ThrowsAsync<PurchaseInvoiceCostSaveFault>(() => ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites(), new RejectPurchaseInvoiceCostSave()));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
            Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
            Assert.Equal(labelVersion, await run.ScalarAsync<long>("SELECT Version FROM inventory.Labels WHERE Id=@id", ("@id", receipt.Request.LabelId)));
        }
        await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
        await ApplyInvoiceCostCore(run, tail, new FirstCostPrerequisites());
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(firstJson, await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", first.EventId)));
        Assert.Equal(33.3367m, await run.ScalarAsync<decimal>("SELECT AverageCostPerBaseUnit FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        var finalJson = await run.ScalarAsync<string>("SELECT ResultJson FROM inventory.PurchaseInvoiceReceiptCostEffects WHERE SourceEventId=@event", ("@event", tail.EventId));
        var final = JsonSerializer.Deserialize<InventoryUnorderedBaseUnitInvoiceShareV1>(finalJson, PurchaseCostJson)!;
        Assert.True(final.PoolRecognized); Assert.NotNull(final.Recognition);
        Assert.Equal(0, final.CumulativeQuantity.Value().CompareTo(ExactCostRatio.Of(3m)));
        Assert.Equal(0, final.CumulativeInvoiceValue.Value().CompareTo(ExactCostRatio.Of(100.01m)));
        Assert.Equal(0, final.Recognition!.AverageRoundingResidue.Value().CompareTo(ExactCostRatio.Of(-0.0001m)));
        Assert.Equal(3m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
        Assert.Equal(physicalHash, await run.ScalarAsync<string>("SELECT PayloadHash FROM inventory.Movements WHERE Id=@id", ("@id", receipt.Request.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.MovementCostStamps WHERE MovementId=@id AND CurrencyId=@currency AND Status=2 AND BaseAmount IS NULL AND Amount IS NULL", ("@id", receipt.Request.MovementId), ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", InventoryPurchaseInvoiceCostInboxV1.ConsumerName)));
    }

    [SqlServerFact]
    public async Task Concurrent_partial_base_invoices_cannot_value_more_than_the_actual_receipt_quantity()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL-RACE");
        var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 50m);
        var second = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 60m);
        async Task<bool> Deliver(WorkInboxEventV1 source)
        {
            try { await ApplyInvoiceCostCore(run, source, new FirstCostPrerequisites()); return true; }
            catch (InvalidOperationException error) when (error.Message == "purchase_invoice_unordered_cost_pending") { return false; }
            catch (OutboxPermanentFailureException error) when (error.Code == "purchase_invoice_cost_receipt_share_conflict") { return false; }
        }
        var results = await Task.WhenAll(Deliver(first), Deliver(second));
        Assert.Single(results.Where(x => x));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM inventory.ExactCostPools WHERE CurrencyId=@currency", ("@currency", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.False(await Deliver(results[0] ? second : first));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements"));
    }

    [SqlServerFact]
    public async Task Consumed_base_receipt_keeps_later_invoice_share_pending_without_rewriting_the_previously_retained_cost()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "PARTIAL-CONSUMED");
        var first = PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 1m, 20m);
        await ApplyInvoiceCostCore(run, first, new FirstCostPrerequisites());
        await using (var owner = run.Store(CompanyA))
        {
            var label = (await owner.Labels.FindLabelAsync(receipt.Request.LabelId))!;
            var position = new StockPosition(CompanyA, new(StockPartyKind.Company, CompanyA), new(StockPartyKind.Company, CompanyA), receipt.Request.LocationId, label, BlockState.Free);
            await owner.Movements.RecordMovementAsync(new(Guid.NewGuid(), CompanyA, StockMovementKind.Issue, GoodsReceiptTime.AddHours(1),
                new("synthetic.partial-base-consumption", Guid.NewGuid()), [StockMovementLine.InBaseUnit(position, StockDirection.Out, label.BaseUnitBinding!, 1m)], CostResult.NotCalculated), Metadata(run));
        }
        Assert.Equal("purchase_invoice_unordered_cost_pending", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ApplyInvoiceCostCore(run, PartialBaseCostEvent(BaseReceiptCostEvent(receipt.Request, receipt.Result), 2m, 80m), new FirstCostPrerequisites()))).Message);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceCostApplications"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.PurchaseInvoiceReceiptCostEffects"));
        Assert.Equal(2m, await run.ScalarAsync<decimal>("SELECT BaseQuantity FROM inventory.Balances WHERE LabelId=@id", ("@id", receipt.Request.LabelId)));
    }

    private static WorkInboxEventV1 PartialBaseCostEvent(WorkInboxEventV1 whole, decimal quantity, decimal net)
    {
        var invoice = JsonSerializer.Deserialize<InventoryPurchaseInvoiceCostSourceV1>(whole.PayloadJson, PurchaseCostJson)!;
        var line = invoice.Lines![0]; var receipt = line.UnorderedGoodsCostSource!;
        invoice = invoice with { Net = net, Lines = [line with { Net = net, UnorderedGoodsCostSource = null,
            UnorderedGoodsCostShares = [receipt with { MatchedQuantity = quantity, AcceptedQuantity = receipt.MatchedQuantity }],
            QuantityProof = line.QuantityProof! with { Quantity = quantity } }] };
        return whole with { PayloadJson = JsonSerializer.Serialize(invoice, PurchaseCostJson) };
    }
}
