using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 / Q-06 over real SQL (SENTETIK): a company card paying a supplier invoice takes the same cap as a payment — a
/// 100,000.00 purchase invoice with 60,000.00 of returned goods pending closes at most 40,000.00 by card. The card record is
/// the payment's one step, so the cap is read in that same command; a refusal writes nothing.
/// </summary>
public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task AG080_a_company_card_closes_at_most_the_invoice_payable_less_its_pending_supplier_return()
    {
        await using var run = await Run.StartAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, today.AddDays(-3), "100000.00");
        var item = invoice.Installments[0].OpenItemId;
        var card = await run.OpenCompanyCardAsync();
        var pending = new CardPendingReturns(invoice.InvoiceId, "60000.00");
        RecordFinanceCompanyCardPayableSpendV1 Pay(string amount) => new(Guid.NewGuid(), card, today.AddDays(-1), amount,
            "SENTETIK-IADE-FATURA", "SENTETIK-harcayan", item, "1", null);

        var over = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context,
            new CommandMetadata("ag080-card-over"), Pay("40000.01"), CancellationToken.None), pending);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceSupplierReturnPaymentCap.ExceedsCode), (over.Outcome, over.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CompanyCardSpends"));
        Assert.Equal("100000.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id", ("@id", item)));

        var within = await run.CardAsync(Actor, (cards, context) => cards.RecordPayableSpendAsync(context,
            new CommandMetadata("ag080-card-within"), Pay("40000.00"), CancellationToken.None), pending);
        Assert.Equal(CommandOutcome.Succeeded, within.Outcome);
        Assert.Equal("60000.00", await run.ScalarAsync<string>(
            "SELECT OutstandingAmountText FROM finance.OpenItems WHERE Id = @id", ("@id", item)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    /// <summary>SENTETIK: Purchasing's pending return read for one invoice (a test input).</summary>
    private sealed class CardPendingReturns(Guid invoice, string amount) : IFinanceSupplierReturnPendingPortV1
    {
        public Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceSupplierReturnPendingResultV1(true, invoiceIds.Select(id =>
                new FinanceSupplierReturnPendingV1(id, Lira, id == invoice ? amount : "0", "1")).ToArray()));
    }
}
