using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 over real SQL (SENTETIK, draft §6): Purchasing reports our return invoice to a supplier against an admitted purchase
/// invoice. Finance accepts the producer's exact amount (it computes no return total until Q-06), reduces the payable
/// installment first and keeps the rest as the amount due from the supplier; one return document is credited once.
/// </summary>
public sealed partial class FinanceCustomerReturnAcceptanceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG080_a_supplier_return_reduces_the_purchase_invoices_payable_and_the_paid_part_is_due_from_the_supplier()
    {
        await using var run = await Run.StartAsync();
        var unpaid = PurchaseInvoice();
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("ag080-unpaid", unpaid)).Outcome);
        var unpaidItem = unpaid.Installments[0].OpenItemId;
        Assert.Equal(FinanceOpenItemDirectionCodes.Payable, await run.ScalarAsync<int>(
            "SELECT Direction FROM finance.OpenItems WHERE Id = @id", ("@id", unpaidItem)));

        var first = SupplierReturn(unpaid, "96000.00");
        var accepted = await run.AcceptAsync("ag080-unpaid", first);
        Assert.Equal(CommandOutcome.Succeeded, accepted.Outcome);
        Assert.Equal(("96000.00", "0", (string?)null),
            (Assert.Single(accepted.Reductions).Amount, accepted.DueFromSupplierAmount, accepted.AdvanceAmount));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND OriginalAmountText = N'480000.00' "
            + "AND OutstandingAmountText = N'384000.00' AND Status = 1", ("@id", unpaidItem)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CustomerReturnCredits WHERE Id = @id AND SourceKind = 'official.supplier-return-invoice.v1' "
            + "AND AmountText = N'96000.00'", ("@id", first.AcceptanceId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.supplier-return-credits.accepted.v2' "
            + "AND EntityType = 'Finance.SupplierReturnCredit' AND EntityId = @id", ("@id", first.AcceptanceId.ToString("D"))));
        Assert.True((await run.AcceptAsync("ag080-unpaid", first)).IsReplay);
        Assert.Contains((await run.AcceptAsync("ag080-unpaid-again", first with { AcceptanceId = Guid.NewGuid() })).Issues,
            issue => issue.Code == FinanceInvoiceAcceptanceService.AlreadyAcceptedCode);

        // 430,000.00 already paid (SENTETIK: the outstanding the payment left): 50,000 closes, 46,000 is due from the supplier.
        var paid = PurchaseInvoice();
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("ag080-paid", paid)).Outcome);
        var paidItem = paid.Installments[0].OpenItemId;
        await run.ScalarAsync<int>("UPDATE finance.OpenItems SET OutstandingAmountText = N'50000.00' WHERE Id = @id; SELECT 0",
            ("@id", paidItem));
        var second = await run.AcceptAsync("ag080-paid", SupplierReturn(paid, "96000.00"));
        Assert.Equal(CommandOutcome.Succeeded, second.Outcome);
        Assert.Equal(("50000.00", "46000.00", (string?)null),
            (Assert.Single(second.Reductions).Amount, second.DueFromSupplierAmount, second.AdvanceAmount));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND OutstandingAmountText = N'0' AND Status = 2",
            ("@id", paidItem)));

        // A customer return cannot name a purchase invoice, and a supplier return cannot name a sales invoice.
        var sales = Invoice(Installment(1, "100.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("ag080-sales", sales)).Outcome);
        var wrongSide = await run.AcceptAsync("ag080-wrong-side", SupplierReturn(sales, "10.00"));
        Assert.Contains(wrongSide.Issues, issue => issue.Code == FinanceInvoiceAcceptanceService.NotAdmittedCode);
        var customerOnPurchase = await run.AcceptAsync("ag080-customer-on-purchase", Return(unpaid, "10.00"));
        Assert.Contains(customerOnPurchase.Issues, issue => issue.Code == FinanceInvoiceAcceptanceService.NotAdmittedCode);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    private static FinanceInvoiceOpenItemAdmissionV1 PurchaseInvoice() =>
        new(Guid.NewGuid(), FinanceInvoiceProducerV1.Purchasing, Guid.NewGuid(), "invoice-v1", Party, Account, Lira, null,
            [Installment(1, "480000.00")]);

    private static FinanceInvoiceAcceptanceV2 SupplierReturn(FinanceInvoiceOpenItemAdmissionV1 invoice, string amount) =>
        new(Guid.NewGuid(), FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.SupplierReturn, Guid.NewGuid(),
            "return-v1", invoice.InvoiceId, invoice.InvoiceVersion, Party, Account, Lira, amount, null, new DateOnly(2026, 11, 14));
}
