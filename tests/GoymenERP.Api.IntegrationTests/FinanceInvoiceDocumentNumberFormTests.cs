using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D293: one comparison form of an invoice number across Finance and Purchasing. SENTETIK numbers only.</summary>
public sealed class FinanceInvoiceDocumentNumberFormTests
{
    /// <summary>The shared comparison form gives what Purchasing's duplicate rule gives, for every written form.</summary>
    [Theory]
    [InlineData(" snt 2026 000000001 ")]
    [InlineData("SNT-2026-0001")]
    [InlineData("snt\u20132026/00.1")]
    [InlineData("fatura \u0131\u0130 \u015f-7")]
    [InlineData("0007")]
    [InlineData("A\u030A-12")]
    public void The_comparison_form_of_a_document_number_equals_Purchasings(string number) =>
        Assert.Equal(PurchaseInvoiceDuplicateRule.NormalizeNumber(number),
            FinanceInvoiceDocumentNumber.Normalize(number));
}
