using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>FNS-D277: what an invoice asks for each order it bills. SENTETIK.</summary>
public sealed partial class PurchaseIncomingInvoiceTests
{
    private static readonly Guid[] ShareOrders = [.. Enumerable.Range(1, 10).Select(index => new Guid(index, 0, 0, new byte[8]))];

    [Theory]
    // The line asks 120,00 for ten units: one order takes all of it, also from two receipts.
    [InlineData("0:10:100", "120")]
    [InlineData("0:4:40|0:6:60", "120")]
    // One order is not a split: its own price, or a quantity difference another person accepted, moves nothing to anybody else.
    [InlineData("0:4:40|0:6:90", "120")]
    [InlineData("0:9:90", "120")]
    // Several orders at one price: the matched quantity at the invoice's price.
    [InlineData("0:4:40|1:6:60", "48|72")]
    [InlineData("0:3:30|0:1:10|1:6:60", "48|72")]
    // An agreed price of zero is a price.
    [InlineData("0:4:0|1:6:0", "48|72")]
    // Different prices, inside one of the orders too, or quantities that are not the whole line: nobody is named.
    [InlineData("0:5:25|1:5:75", "")]
    [InlineData("0:2:20|0:2:24|1:6:60", "")]
    [InlineData("0:4:40|1:5:50", "")]
    [InlineData("0:4:40|1:7:70", "")]
    public void An_invoice_line_names_an_order_only_for_what_its_matches_prove(string matches, string expected)
    {
        var invoice = Invoice();
        invoice.Match(1, ShareMatches(invoice, matches), Policy(), "matcher");
        var shares = PurchaseInvoiceOrderShares.Of(invoice);
        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(value => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)),
            shares.OrderBy(share => share.Key).Select(share => share.Value));
    }

    [Fact]
    public void The_service_documents_of_one_order_are_one_order()
    {
        var invoice = Invoice();
        invoice.Match(1, ShareMatches(invoice, "0:5:25|1:5:75"), Policy(), "matcher");
        Assert.Equal([new(ShareOrders[9], 120m)], PurchaseInvoiceOrderShares.Of(invoice, _ => ShareOrders[9]));
    }

    [Theory]
    [InlineData("100", "33.33|33.33|33.33")]
    // Too little for ten orders: nobody is given a kuruş that the split does not prove.
    [InlineData("0.05", "0|0|0|0|0|0|0|0|0|0")]
    public void The_kurus_that_rounding_leaves_belongs_to_no_order(string net, string expected)
    {
        var total = decimal.Parse(net, System.Globalization.CultureInfo.InvariantCulture); var parts = expected.Split('|');
        var source = Invoice(); var few = new PurchaseInvoiceAmounts(total, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(source.Id, source.CompanyId, source.SupplierPartyId, source.CompanyAccountId, source.CurrencyId,
            source.FunctionalCurrencyId, 2, 2, null, source.Source, few, null, [source.Lines[0] with { Amounts = few, VatPercent = 0m, Quantity = parts.Length }],
            [source.Installments[0] with { Amount = total }], "recorder", Now);
        invoice.Match(1, ShareMatches(invoice, string.Join('|', Enumerable.Range(0, parts.Length).Select(index => $"{index}:1:1"))), Policy(), "matcher");
        Assert.Equal(parts.Select(value => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)), PurchaseInvoiceOrderShares.Of(invoice).Values);
    }

    /// <summary>The shares divide by the matched quantity. A match of nothing is refused, stored ones too, so that sum is never zero.</summary>
    [Fact]
    public void A_line_is_never_matched_with_nothing_so_its_shares_have_a_weight()
    {
        var invoice = Invoice();
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, Refused(() => invoice.Match(1, ShareMatches(invoice, "0:0:0"), Policy(), "matcher")));
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, Refused(() => invoice.Match(1, ShareMatches(invoice, "0:0:0|1:10:0"), Policy(), "matcher")));
        invoice.Match(1, ShareMatches(invoice, "0:10:0"), Policy(), "matcher");
        var stored = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch, Refused(() => (stored with { Matches = [stored.Matches[0] with { Quantity = 0m }] }).Restore()));
    }

    /// <summary>"order:quantity:expected net", one receipt each.</summary>
    private static PurchaseInvoiceReceiptMatch[] ShareMatches(PurchaseIncomingInvoice invoice, string matches) => [.. matches.Split('|').Select(item => item.Split(':'))
        .Select(part => Match(invoice) with { OrderId = ShareOrders[int.Parse(part[0], System.Globalization.CultureInfo.InvariantCulture)],
            Quantity = decimal.Parse(part[1], System.Globalization.CultureInfo.InvariantCulture),
            ExpectedNet = decimal.Parse(part[2], System.Globalization.CultureInfo.InvariantCulture) })];
}
