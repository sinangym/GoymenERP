using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A return on an order with an advance, on real SQL: the return's own cost split decides whether an invoice is still to come.
/// The split is written as the return command stores it; that the stock module applies the later invoice is not claimed here. SENTETIK.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_return_of_goods_without_an_invoice_frees_the_advance_and_leaves_nothing_to_invoice()
    {
        await using var run = await Run.StartAsync();
        // 100 received, 80 invoiced, the 20 without an invoice go back.
        var receipt = await HundredReceivedEightyInvoicedAsync(run);
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 240m), await StateAsync(run, receipt.OrderId));
        await ReturnBeforeInvoiceAsync(run, receipt, "20", Split(pending: "20", invoiced: null));
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await StateAsync(run, receipt.OrderId));
        Assert.Null((await FactsAsync(run, receipt.OrderId)).Holds);

        // An invoice for the 20 that went back has no goods here: neither offered nor matched.
        var late = await StoreRateInvoiceAsync(run, receipt, 20m, 35m, finalize: false, recordedOnly: true);
        Assert.Empty(await OfferedAsync(run, late));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, await TryMatchAsync(run, late, receipt, "20"));
    }

    [SqlServerFact]
    public async Task A_return_of_invoiced_goods_keeps_the_advance_until_the_invoice_of_the_goods_that_stayed_is_accepted()
    {
        await using var run = await Run.StartAsync();
        // 100 received, 80 invoiced, 20 of the invoiced go back: 80 are here and 20 of them still have no invoice.
        var receipt = await HundredReceivedEightyInvoicedAsync(run);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "20", Split(pending: "0", invoiced: "20"));
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 240m), await StateAsync(run, receipt.OrderId));
        Assert.Null((await FactsAsync(run, receipt.OrderId)).Holds); // The remainder is certain: an invoice is awaited.

        var rest = await StoreRateInvoiceAsync(run, receipt, 20m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(("20", null), Assert.Single(await OfferedAsync(run, rest)));
        // The invoice of the goods that stayed is owed: that return cannot close it.
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsBilled, await TryCloseAsync(run, rest, receipt, returned, "SENTETIK-rest"));
        var more = await StoreRateInvoiceAsync(run, receipt, 21m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, await TryMatchAsync(run, more, receipt, "21"));
        Assert.Null(await TryMatchAsync(run, rest, receipt, "20", finalize: true));
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await StateAsync(run, receipt.OrderId));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, await TryMatchAsync(run, more, receipt, "1", key: "SENTETIK-over"));
    }

    [SqlServerFact]
    public async Task A_return_that_does_not_say_which_goods_it_took_keeps_the_advance_and_shows_the_reason()
    {
        await using var run = await Run.StartAsync();
        var receipt = await HundredReceivedEightyInvoicedAsync(run);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "20");
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 240m), await StateAsync(run, receipt.OrderId));
        Assert.Equal(new PurchaseOrderAdvanceHoldV1(returned, receipt.AcceptanceId, PurchaseOrderAdvanceHoldReasonsV1.ReturnSourceUnknown, 20m, AcceptanceUnit),
            Assert.Single((await FactsAsync(run, receipt.OrderId)).Holds!));
        var rest = await StoreRateInvoiceAsync(run, receipt, 20m, 35m, finalize: false, recordedOnly: true);
        Assert.Equal(("20", PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown), Assert.Single(await OfferedAsync(run, rest)));
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown, await TryMatchAsync(run, rest, receipt, "20"));
        Assert.Equal(PurchaseIncomingInvoice.ReturnedGoodsSourceUnknown, await TryCloseAsync(run, rest, receipt, returned, "SENTETIK-unknown"));

        // A return that was never deducted from the order also holds it, and is named.
        var apart = await HundredReceivedEightyInvoicedAsync(run);
        var notOnOrder = await ReturnBeforeInvoiceAsync(run, apart, "20", onOrder: false);
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 240m), await StateAsync(run, apart.OrderId));
        Assert.Equal(new PurchaseOrderAdvanceHoldV1(notOnOrder, apart.AcceptanceId, PurchaseOrderAdvanceHoldReasonsV1.ReturnNotOnOrder, 20m, AcceptanceUnit),
            Assert.Single((await FactsAsync(run, apart.OrderId)).Holds!));
    }

    [SqlServerFact]
    public async Task Ten_ordered_four_received_three_invoiced_one_returned_follows_the_split_of_the_return()
    {
        await using var run = await Run.StartAsync();
        // The other 6 are still to come, so the order stays open; what differs is whether the fourth piece still needs an invoice.
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 72m), await RemainderAsync(Split(pending: "1", invoiced: null)));
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 84m), await RemainderAsync(Split(pending: "0", invoiced: "1")));
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 84m), await RemainderAsync(null));

        async Task<(PurchaseOrderAdvanceStateV1, decimal?)> RemainderAsync(PurchaseSupplierReturnCostAllocationV1? split)
        {
            var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit)) with { AcceptedQuantity = 4m, ReceiptAdjustments = [] };
            await StoreRateInvoiceAsync(run, receipt, 3m, 35m, finalize: true);
            await ReturnBeforeInvoiceAsync(run, receipt, "1", split);
            var facts = await FactsAsync(run, receipt.OrderId);
            Assert.Equal(split is null, facts.Holds is not null);
            return (facts.State, facts.UninvoicedAmount);
        }
    }

    [SqlServerFact]
    public async Task One_invoice_that_names_the_return_does_not_speak_for_an_earlier_one_that_does_not()
    {
        await using var run = await Run.StartAsync();
        // 10 received; A bills 4 before the return, so it cannot name it; 1 goes back; B bills 5 and leaves the return out.
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit), 10m, "10")
            with { AcceptedQuantity = 10m, ReceiptAdjustments = [] };
        await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: true);
        var returned = await ReturnBeforeInvoiceAsync(run, receipt, "1");
        var second = await StoreRateInvoiceAsync(run, receipt, 5m, 35m, finalize: false, recordedOnly: true);
        Assert.Null(await TryMatchAsync(run, second, receipt, "5", finalize: true));
        await using (var scope = run.Store(CompanyA))
        {
            var stored = (await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).FindIncomingInvoiceAsync(second.Id))!.Restore();
            Assert.Equal(returned, Assert.Single(Assert.Single(stored.Matches).ReceiptAdjustments!).AdjustmentId);
        }

        // The piece that left may be one of A's four: then one of the nine that stayed has no invoice, and the advance stays held.
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 12m), await StateAsync(run, receipt.OrderId));
        Assert.Equal(new PurchaseOrderAdvanceHoldV1(returned, receipt.AcceptanceId, PurchaseOrderAdvanceHoldReasonsV1.ReturnSourceUnknown, 1m, AcceptanceUnit),
            Assert.Single((await FactsAsync(run, receipt.OrderId)).Holds!));
    }

    private static PurchaseSupplierReturnCostAllocationV1 Split(string pending, string? invoiced) => new("SENTETIK-source",
        new(false, pending, pending), invoiced is null ? [] : [new(Guid.NewGuid(), false, invoiced, invoiced)]);

    private static async Task<PurchaseInvoiceReceiptMatch> HundredReceivedEightyInvoicedAsync(Run run)
    {
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit), 100m, "100")
            with { AcceptedQuantity = 100m, ReceiptAdjustments = [] };
        await StoreRateInvoiceAsync(run, receipt, 80m, 35m, finalize: true);
        return receipt;
    }

    private static Task<(PurchaseOrderAdvanceStateV1 State, decimal? Uninvoiced)> StateAsync(Run run, Guid orderId) => ReadRemainderAsync(run, orderId, 20m);

    private static async Task<PurchaseOrderAdvanceFactsV1> FactsAsync(Run run, Guid orderId)
    {
        await using var context = AdvanceContext(run, CompanyA, out var company);
        return (await new PurchaseOrderAdvanceReadPort(context, company, new RemainderTax(20m)).ReadAsync(CompanyA, orderId)).Order!;
    }

    /// <summary>Null when the invoice was matched (and finalised), otherwise the refusal's code.</summary>
    private static async Task<string?> TryMatchAsync(Run run, PurchaseIncomingInvoice invoice, PurchaseInvoiceReceiptMatch receipt, string quantity,
        bool finalize = false, string key = "SENTETIK-rest-match", string version = "1", string? by = null)
    {
        await using var scope = run.Store(CompanyA);
        var service = by is not null ? ClosingWorkflow(run, scope, by) : InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new()));
        var metadata = new PurchasingCommandMetadata(key + invoice.Id.ToString("N"), run.Correlation, null, AcceptanceTime);
        try
        {
            var matched = await service.MatchAsync(invoice.Id, new(version, [new(invoice.Lines[0].Id, receipt.OrderId, receipt.AcceptanceId, quantity)]), metadata);
            Assert.Empty(matched.Invoice.Restore().Variances);
            if (finalize) await service.FinalizeAsync(invoice.Id, new("2"), metadata with { IdempotencyKey = metadata.IdempotencyKey + "-final" });
            return null;
        }
        catch (PurchasingServiceException refused) { return refused.Code; }
    }

    private static async Task<IReadOnlyList<(string Quantity, string? BlockedCode)>> OfferedAsync(Run run, PurchaseIncomingInvoice invoice)
    {
        await using var scope = run.Store(CompanyA);
        await using var context = AdvanceContext(run, CompanyA, out var company);
        var workspace = new PurchaseIncomingInvoiceWorkspace(context, company, new NumberTestUser { UserId = run.Actor },
            new NumberTestAuthority(run.Actor, CompanyA), InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask)));
        return [.. (await workspace.CandidatesAsync(invoice.Id, invoice.Lines[0].Id, 0)).Items.Select(item => (item.AvailableQuantity, item.BlockedCode))];
    }
}
