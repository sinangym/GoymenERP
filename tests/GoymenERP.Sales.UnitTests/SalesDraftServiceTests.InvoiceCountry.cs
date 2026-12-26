using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>SAT-D540 (temporary): a foreign or unknown-country customer's invoice neither goes to approval nor is approved.</summary>
public sealed partial class SalesDraftServiceTests
{
    [Theory]
    [InlineData(SalesPartyCountryV1.Foreign, SalesInvoiceProblemCodesV1.ExportCustomerBlocked)]
    [InlineData(SalesPartyCountryV1.Missing, SalesInvoiceProblemCodesV1.CustomerCountryMissing)]
    [InlineData(SalesPartyCountryV1.Unreadable, SalesInvoiceProblemCodesV1.CustomerCountryUnreadable)]
    public async Task An_invoice_of_a_customer_that_is_not_proven_domestic_stops_at_submission_and_at_approval(
        SalesPartyCountryV1 country, string code)
    {
        var invoicing = await InvoiceWorld.CreateAsync();
        var created = (await invoicing.Service().CreateInvoiceAsync(invoicing.Request(), Metadata("k-cty-create"))).Invoice;

        invoicing.PartyCountry.Country = country;
        var atSubmit = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().SubmitInvoiceAsync(created.Id, Command("1"), Metadata("k-cty-submit")));
        Assert.Equal((409, code), (atSubmit.Status, atSubmit.Code));

        // The refusal is not recorded under the key: once the card is right the same request goes through.
        invoicing.PartyCountry.Country = SalesPartyCountryV1.Domestic;
        var submitted = await invoicing.Service().SubmitInvoiceAsync(created.Id, Command("1"), Metadata("k-cty-submit"));
        Assert.Equal("PendingApproval", submitted.Invoice.State);

        invoicing.PartyCountry.Country = country;
        invoicing.World.User.Id = "synthetic-invoice-approver";
        var atApproval = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            invoicing.Service().ApproveInvoiceAsync(created.Id, Command("2"), Metadata("k-cty-approve")));
        Assert.Equal((409, code), (atApproval.Status, atApproval.Code));
    }

    [Fact]
    public async Task A_subcontract_service_invoice_of_a_foreign_customer_is_not_approved()
    {
        var fixture = new SubcontractLifecycleWorld(pending: true);
        fixture.PartyCountry.Country = SalesPartyCountryV1.Foreign;
        fixture.World.User.Id = "SENTETIK-approver";

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => ((ISalesSubcontractInvoiceLifecycleServiceV1)fixture.Service())
            .ApproveSubcontractInvoiceAsync(fixture.Invoice.Id, Command("2"), Metadata("k-cty-fason-approve")));

        Assert.Equal((409, SalesInvoiceProblemCodesV1.ExportCustomerBlocked), (refused.Status, refused.Code));
    }

    private sealed class FakePartyCountry : ISalesPartyCountryReadPortV1
    {
        public SalesPartyCountryV1 Country { get; set; } = SalesPartyCountryV1.Domestic;

        public Task<SalesPartyCountryV1> GetAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Country);
    }
}
