using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D277 on real SQL: what Finance is told a finalised invoice asks for each of its orders. SENTETIK.</summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Invoice_order_shares_split_a_final_invoice_among_its_orders_and_answer_nothing_before_that_or_to_another_company()
    {
        await using var run = await Run.StartAsync();
        var first = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var second = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var open = await StoreRateInvoiceAsync(run, await InvoiceRateReceiptAsync(run), 1m, 35m, finalize: false);
        Assert.Equal(PurchaseInvoiceOrderShareOutcomeV1.NotFinal, (await OrderSharesAsync(run, CompanyA, open.Id)).Outcome);

        // One line of 80 + 16 VAT bills two orders at one price, four each.
        var invoice = await StoreReturnCostInvoiceAsync(run, new(first, null!), 4m, 80m, extraAcceptance: new(second with { Quantity = 4m }, null!), vat: 16m, withholding: 0m);
        var answer = await OrderSharesAsync(run, CompanyA, invoice.Id);
        Assert.Equal((PurchaseInvoiceOrderShareOutcomeV1.Found, invoice.CurrencyId, 96m, 0m), (answer.Outcome, answer.CurrencyId, answer.Payable, answer.Unassigned));
        Assert.Equal(new[] { first.OrderId, second.OrderId }.Order().Select(order => new PurchaseInvoiceOrderShareV1(order, 48m)), answer.Orders!);
        Assert.Equal((3L, await run.ScalarAsync<Guid>("SELECT CAST(JSON_VALUE(SnapshotJson, '$.admissionId') AS uniqueidentifier) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Version=3", ("@id", invoice.Id))),
            (answer.InvoiceVersion, answer.AdmissionId));

        // 3 of the first order's goods go back: 30 + 6 VAT, that order's alone. Then 1 of the second's too: one line, two orders, nobody's proved part.
        _ = await StoreRecordedReturnAsync(run, new(first, null!), 3m, 3m);
        var back = await OrderSharesAsync(run, CompanyA, invoice.Id);
        Assert.Equal(new[] { first.OrderId, second.OrderId }.Order().Select(order => new PurchaseInvoiceOrderShareV1(order, 48m, order == first.OrderId ? 36m : 0m)), back.Orders!);
        Assert.Equal((0m, 0m), (back.UnprovenReturnedAmount, back.Unassigned));
        _ = await StoreRecordedReturnAsync(run, new(second, null!), 1m, 1m);
        var both = await OrderSharesAsync(run, CompanyA, invoice.Id);
        Assert.Equal((48m, 96m, 0m), (both.UnprovenReturnedAmount, both.Orders!.Sum(item => item.PayAmount), both.Orders!.Sum(item => item.ReturnedAmount)));
        Assert.Equal(48m, (await PendingAsync(run, invoice.Id)).PendingPayable);

        // The same line over 3 at 13.33 and 4 at 10: which part of the 96 is whose is not proved.
        var dearer = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit)); var third = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        var mixed = await StoreReturnCostInvoiceAsync(run, new(third, null!), 3m, 80m, extraAcceptance: new(dearer with { Quantity = 4m }, null!), vat: 16m, withholding: 0m);
        var unknown = await OrderSharesAsync(run, CompanyA, mixed.Id);
        Assert.Equal((PurchaseInvoiceOrderShareOutcomeV1.Found, 96m, 96m, 0), (unknown.Outcome, unknown.Payable, unknown.Unassigned, unknown.Orders!.Count));

        Assert.Equal(PurchaseInvoiceOrderShareOutcomeV1.NotFound, (await OrderSharesAsync(run, CompanyB, invoice.Id)).Outcome);
        Assert.Equal(PurchaseInvoiceOrderShareOutcomeV1.NotFound, (await OrderSharesAsync(run, CompanyA, Guid.NewGuid())).Outcome);
        await using var context = AdvanceContext(run, CompanyB, out var company);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new PurchaseInvoiceOrderShareReadPort(context, company).ReadAsync(CompanyA, invoice.Id));
    }

    [SqlServerFact]
    public async Task Invoice_order_shares_count_the_service_of_a_mixed_order_in_its_parent()
    {
        await using var run = await Run.StartAsync();
        var (order, acceptance) = await ServiceInvoiceAcceptanceAsync(run);
        var invoice = ServiceInvoice(run, order);
        await using (var scope = run.Store(CompanyA))
        {
            await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope("share-service-record"), Hash("share-service-record"), _ => Task.CompletedTask);
            var workflow = InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new()));
            await workflow.MatchAsync(invoice.Id, new("1", [new(invoice.Lines[0].Id, order.OrderId, acceptance, "4")]),
                new("SENTETIK-share-service-match", run.Correlation, null, AcceptanceTime));
            await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).MutateIncomingInvoiceAsync(invoice.Id, PurchaseIncomingInvoiceCommandsV1.Finalize,
                run.Envelope("share-service-final"), Hash("share-service-final"), [],
                (value, _) => { value.Finalize(2, Guid.NewGuid(), run.Actor, AcceptanceTime); return Task.CompletedTask; }, _ => Task.CompletedTask);
        }

        Assert.Equal([new(order.OrderId, invoice.Amounts.Payable)], (await OrderSharesAsync(run, CompanyA, invoice.Id)).Orders!);
        var parent = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(10m, AcceptanceUnit));
        await run.ExecuteAsync($"""
            INSERT purchasing.PurchaseOrderServiceMemberships (CompanyId, ServiceOrderId, OrderId, PreparedVersion, SupplierPartyId, CompanyAccountId, CurrencyId,
                OrderVersionAfter, MemberNo, MemberCount, RecordedAtUtc, LineIdsJson)
            SELECT TOP 1 CompanyId, OrderId, '{parent.OrderId:D}', Version, NEWID(), NEWID(), NEWID(), 2, 1, 1, '2026-12-23T00:00:00+00:00', '[]'
            FROM purchasing.ServiceOrderRevisions WHERE OrderId = '{order.OrderId:D}' ORDER BY Version
            """);
        Assert.Equal([new(parent.OrderId, invoice.Amounts.Payable)], (await OrderSharesAsync(run, CompanyA, invoice.Id)).Orders!);
    }

    [SqlServerFact]
    public async Task Invoice_order_shares_are_unavailable_while_nothing_bounds_what_went_back()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 1 WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, 2m, 200m, vat: 40m, withholding: 0m);
        // The rest of the receipt is billed in another currency, and the goods that went back may be either half. The store refuses such a match
        // today, so the stored record is changed: the answer must not depend on that refusal.
        var other = await StoreReturnCostInvoiceAsync(run, receipt, 2m, 10m, vat: 2m, withholding: 0m);
        await run.ExecuteAsync("UPDATE purchasing.IncomingInvoiceRevisions SET SnapshotJson = REPLACE(SnapshotJson, @old, @new) WHERE InvoiceId = @id",
            ("@old", other.CurrencyId.ToString("D")), ("@new", Guid.NewGuid().ToString("D")), ("@id", other.Id));
        Assert.Equal(PurchaseInvoiceOrderShareOutcomeV1.Found, (await OrderSharesAsync(run, CompanyA, invoice.Id)).Outcome);
        _ = await StoreRecordedReturnAsync(run, receipt, 1m, 1m, quantityReturn: true);
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.AmountUnavailable, (await PendingAsync(run, invoice.Id)).State);
        var answer = await OrderSharesAsync(run, CompanyA, invoice.Id);
        Assert.Equal((PurchaseInvoiceOrderShareOutcomeV1.Unavailable, 0), (answer.Outcome, answer.Orders?.Count ?? 0));
    }

    private static async Task<PurchaseInvoiceOrderShareAnswerV1> OrderSharesAsync(Run run, Guid companyId, Guid invoiceId, params IInterceptor[] interceptors)
    {
        await using var context = AdvanceContext(run, companyId, out var company, interceptors);
        return await new PurchaseInvoiceOrderShareReadPort(context, company).ReadAsync(companyId, invoiceId);
    }
}
