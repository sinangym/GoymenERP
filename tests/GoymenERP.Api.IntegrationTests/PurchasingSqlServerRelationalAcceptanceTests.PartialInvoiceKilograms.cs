using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D162 on real SQL Server: several invoices of one weighed receipt share its kilograms by the piece and the last one takes what is
/// left; a return is billed by the kilograms that really went back. SENTETIK goods: 10 equal pieces, 1,005 kg.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Two_partial_invoices_of_one_receipt_share_its_kilograms_once_and_returns_are_billed_by_their_own_weight()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run);
        // 4 of 10 pieces are 402 kg, so 20,100 is 50.00 per kg; the 120 kg that went back are 6,000.00, not a quarter of the bill.
        var first = await PartialAsync(run, receipt, 4m, 20_100m, hour: 1);
        var heavy = await StoreRecordedReturnAsync(run, receipt, 1m, 120m);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_000m), await HeldAsync(run, first.Id));
        Assert.Equal(6_000m, await BilledAsync(run, first, heavy, 120m));

        // The last invoice takes the other 603 kg: 30,150 is the same 50.00, so nothing is open and the next returns bill it too.
        var last = await PartialAsync(run, receipt, 6m, 30_150m, hour: 2);
        foreach (var (kilograms, net) in new[] { (80m, 4_000m), (110.4m, 5_520m) })
            Assert.Equal(net, await BilledAsync(run, last, await StoreRecordedReturnAsync(run, receipt, 1m, kilograms), kilograms));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 9_520m), await HeldAsync(run, last.Id));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_000m), await HeldAsync(run, first.Id));

        // 50.00 for all 1,005 kg: had either invoice taken a kilogram of the other, the two prices would differ and there would be none.
        Assert.Equal(50m, await BilledPriceAsync(run, receipt));
    }

    [SqlServerFact]
    public async Task Partial_invoices_of_different_kilogram_prices_bill_a_return_once_at_the_chosen_invoices_own_price()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run);
        var first = await PartialAsync(run, receipt, 4m, 20_100m, hour: 1); // 402 kg at 50.00
        var second = await PartialAsync(run, receipt, 6m, 31_356m, hour: 2); // 603 kg at 52.00
        Assert.Null(await BilledPriceAsync(run, receipt));
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 120m);
        // Until the preparer names the invoice both wait, each at its own price; neither price is averaged or passed to the other.
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_000m), await HeldAsync(run, first.Id));
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 6_240m), await HeldAsync(run, second.Id));
        Assert.All(new[] { await PendingAsync(run, first.Id), await PendingAsync(run, second.Id) }, held => Assert.True(Assert.Single(held.Returns).SharedWithOtherInvoices));

        Assert.Equal(6_240m, await BilledAsync(run, second, returned, 120m));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, first.Id)).State);
        // The same goods are not billed a second time on the other invoice.
        Assert.Equal(PurchaseSupplierReturnInvoice.SourceMismatch, (await Assert.ThrowsAsync<PurchasingRuleException>(() =>
            CreateReturnInvoiceAsync(run, Guid.NewGuid(), first.Id, new(Guid.NewGuid(), 1, first.Lines[0].Id,
                [new(returned.ReturnId, returned.ReturnLineId, 1m, 120m)]), "partial-again"))).Code);
    }

    [SqlServerFact]
    public async Task An_invoice_after_one_of_unknown_kilograms_waits_instead_of_taking_them_a_second_time()
    {
        await using var run = await Run.StartAsync();
        var receipt = await WeighedPiecesAsync(run);
        // One piece left before the first invoice and nobody recorded its weight.
        var unknown = receipt with { Match = receipt.Match with { ReceiptAdjustments = [new(Guid.NewGuid(), 1m, false)] } };
        await PartialAsync(run, unknown, 4m, 20_100m, hour: 1);
        var second = await PartialAsync(run, receipt, 3m, 15_075m, hour: 2);
        Assert.Null(await BilledPriceAsync(run, receipt));

        var created = await ReturnDocumentAsync(run, second, await StoreRecordedReturnAsync(run, receipt, 1m, 100m), 100m);
        Assert.Null(created.LineAmounts);
        Assert.Contains(created.Review!, item => item.Reason == PurchaseSupplierReturnInvoiceReviewReasons.BilledWeightUnknown);
    }

    /// <summary>Two rolls of different weight are two receipts: each invoice takes its own roll's weighing, never half of both.</summary>
    [SqlServerFact]
    public async Task Rolls_of_different_weight_received_under_their_own_labels_keep_their_own_kilograms()
    {
        await using var run = await Run.StartAsync();
        var light = await WeighedPiecesAsync(run, 380m, "1");
        var heavy = await WeighedPiecesAsync(run, 620m, "1");
        var first = await PartialAsync(run, light, 1m, 19_000m, hour: 1);
        var second = await PartialAsync(run, heavy, 1m, 31_000m, hour: 2);
        Assert.Equal((50m, 50m), (await BilledPriceAsync(run, light), await BilledPriceAsync(run, heavy)));
        Assert.Equal(19_000m, await BilledAsync(run, first, await StoreRecordedReturnAsync(run, light, 1m, 380m), 380m));
        Assert.Equal(31_000m, await BilledAsync(run, second, await StoreRecordedReturnAsync(run, heavy, 1m, 620m), 620m));
    }

    private static async Task<ReturnCostReceipt> WeighedPiecesAsync(Run run, decimal kilograms = 1005m, string pieces = "10")
    {
        var seeded = await SeedReturnInvoiceCostReceiptAsync(run, kilograms, accepted: pieces);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 0, UnitPrice = 50, PriceUnitId = @kg WHERE LineId = @line",
            ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@line", seeded.Match.OrderLineId));
        return seeded with { Match = seeded.Match with { AcceptedQuantity = decimal.Parse(pieces, System.Globalization.CultureInfo.InvariantCulture),
            Kilograms = new(false, kilograms), ReceiptAdjustments = [] } };
    }

    private static async Task<PurchaseIncomingInvoice> PartialAsync(Run run, ReturnCostReceipt receipt, decimal pieces, decimal net, int hour,
        bool sameWeight = true)
    {
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, pieces, net, vat: 0m, withholding: 0m, finalizedAt: AcceptanceTime.AddSeconds(hour));
        await AcknowledgeOriginalAsync(run, invoice.Id);
        if (sameWeight) await DeclareEqualAsync(run, invoice);
        return invoice;
    }

    /// <summary>ALS-D162: the pieces of every share that is asked are declared equal in weight, the answer the piece ratio needs.</summary>
    private static async Task DeclareEqualAsync(Run run, PurchaseIncomingInvoice invoice)
    {
        foreach (var share in (await WeighAsync(run, run.Actor, service => service.ReadWeightSharesAsync(invoice.Id))).Shares
            .Where(share => share.State != nameof(PurchaseInvoiceWeightState.NotAsked)))
            await AnswerWeightAsync(run, invoice, share.GoodsAcceptanceId, "0", new(true));
    }

    private static async Task<(string, decimal?)> HeldAsync(Run run, Guid invoice) =>
        await PendingAsync(run, invoice) is var pending ? (pending.State, pending.PendingPayable) : default;

    private static async Task<PurchaseSupplierReturnInvoiceSnapshot> ReturnDocumentAsync(Run run, PurchaseIncomingInvoice invoice,
        PurchaseSupplierReturnDraft item, decimal kilograms) => (await CreateReturnInvoiceAsync(run, Guid.NewGuid(), invoice.Id,
            new(Guid.NewGuid(), 1, invoice.Lines[0].Id, [new(item.ReturnId, item.ReturnLineId, 1m, kilograms)]), "partial-" + item.ReturnId.ToString("N"))).Invoice!;

    private static async Task<decimal> BilledAsync(Run run, PurchaseIncomingInvoice invoice, PurchaseSupplierReturnDraft item, decimal kilograms) =>
        Assert.Single((await ReturnDocumentAsync(run, invoice, item, kilograms)).LineAmounts!).Amounts.Net;

    private static async Task<decimal?> BilledPriceAsync(Run run, ReturnCostReceipt receipt)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return (await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnStore>().FindBilledPriceAsync(receipt.Match.AcceptanceId))?.UnitPriceTry;
    }
}
