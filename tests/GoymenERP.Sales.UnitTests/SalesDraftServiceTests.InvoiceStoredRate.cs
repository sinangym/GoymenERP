using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// The rate on an issued invoice is a stored fact: a rate the owner changes and approves afterwards, or no longer answers, reaches new
/// documents only (user decision of 23 December 2026; SAT-D172). SENTETIK.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task An_issued_invoice_keeps_its_stored_rate_and_functional_amounts_when_the_rate_is_changed_afterwards()
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var issued = (await invoicing.Service().CreateInvoiceAsync(invoicing.Request(), Metadata("k-stored-rate"))).Invoice;
        Assert.Equal("34.5678", issued.ExchangeRate!.Rate);
        var asked = invoicing.Rates.Asked.Count;

        invoicing.Rates.Rate = "42";
        await invoicing.Service().SubmitInvoiceAsync(issued.Id, Command("1"), Metadata("k-stored-rate-submit"));
        invoicing.World.User.Id = "synthetic-invoice-approver";
        await invoicing.Service().ApproveInvoiceAsync(issued.Id, Command("2"), Metadata("k-stored-rate-approve"));
        invoicing.Rates.State = ExchangeRateResolutionStatesV1.Unavailable;

        var read = await invoicing.Service().GetInvoiceAsync(issued.Id);
        Assert.Equal(("Approved", issued.ExchangeRate, issued.FunctionalTotals), (read.State, read.ExchangeRate, read.FunctionalTotals));
        // Neither the steps nor the read asked the rate owner again.
        Assert.Equal(asked, invoicing.Rates.Asked.Count);
    }
}
