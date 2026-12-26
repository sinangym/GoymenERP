using GoymenERP.BuildingBlocks.Monetary;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>FNS-D253: what is still to be invoiced on an approved order. SENTETIK values.</summary>
public sealed class PurchaseOrderUninvoicedTests
{
    private static readonly Guid General = Guid.Parse("7cd30000-0000-4000-8000-000000000001");
    private static readonly PurchaseOrderUninvoicedLine Line = new(General, General, false, 10m, 0m, 0m, 0m, 0m, 0m, new(1000m));

    private static decimal? Payable(CommercialLineTaxInput tax, params PurchaseOrderUninvoicedLine[] lines) =>
        PurchaseOrderUninvoiced.Payable(lines, lines.ToDictionary(line => line.LineId, _ => tax), 2);

    [Fact]
    public void The_remainder_is_payable_with_VAT_and_less_the_withholding_at_the_orders_own_price()
    {
        Assert.Equal(12000m, Payable(CommercialLineTaxInput.Vat(20m, null), Line));
        Assert.Equal(11000m, Payable(CommercialLineTaxInput.Vat(20m, 0.5m), Line));
        Assert.Equal(7200m, Payable(CommercialLineTaxInput.Vat(20m, null), Line with { Accepted = 6m, Invoiced = 3m, Cancelled = 1m }));
    }

    [Fact]
    public void An_unknown_price_or_rate_makes_the_amount_unknown_only_while_the_line_still_has_a_remainder()
    {
        Assert.Null(Payable(CommercialLineTaxInput.Vat(20m, null), Line with { Price = null }));
        Assert.Null(Payable(CommercialLineTaxInput.VatNotComputable("unknown"), Line));
        Assert.Null(Payable(CommercialLineTaxInput.VatWithWithholdingNotComputable(20m, "unknown"), Line));
        Assert.Null(PurchaseOrderUninvoiced.Payable([Line], new Dictionary<Guid, CommercialLineTaxInput>(), 2));
        var billed = Line with { LineId = Guid.NewGuid(), Price = null, Accepted = 10m, Invoiced = 10m };
        Assert.Equal(12000m, Payable(CommercialLineTaxInput.Vat(20m, null), Line, billed with { GeneralLineId = billed.LineId }));
    }

    [Fact]
    public void A_slice_is_priced_on_its_general_line()
    {
        var slice = new PurchaseOrderUninvoicedLine(Guid.NewGuid(), General, false, 4m, 0m, 0m, 0m, 0m, 1m, null);
        Assert.Equal(9000m, Payable(CommercialLineTaxInput.Vat(0m, null), Line with { Committed = 6m }, slice));
    }

    [Fact]
    public void An_order_is_complete_only_when_nothing_is_to_come_and_everything_is_invoiced()
    {
        Assert.False(PurchaseOrderUninvoiced.Complete([Line]));
        Assert.False(PurchaseOrderUninvoiced.Complete([Line with { Accepted = 10m, Invoiced = 9m }]));
        Assert.True(PurchaseOrderUninvoiced.Complete([Line with { Accepted = 10m, Invoiced = 10m }]));
        Assert.True(PurchaseOrderUninvoiced.Complete([Line with { Accepted = 7m, Closed = 3m, Invoiced = 7m }]));
        // Six were invoiced and four of them returned for good: the four still to come are still to be invoiced.
        var returned = Line with { Accepted = 2m, DefinitiveReturned = 4m, Invoiced = 6m };
        Assert.Equal(4m, PurchaseOrderUninvoiced.Quantity(returned));
        Assert.False(PurchaseOrderUninvoiced.Complete([returned]));
        // 4 received, 3 invoiced, 1 returned, 6 closed: one of the 3 kept pieces may have no invoice, unless the return is proved to be before it.
        var closed = Line with { Accepted = 3m, DefinitiveReturned = 1m, Invoiced = 3m, Closed = 6m };
        Assert.Equal(1m, PurchaseOrderUninvoiced.Quantity(closed));
        Assert.False(PurchaseOrderUninvoiced.Complete([closed]));
        Assert.True(PurchaseOrderUninvoiced.Complete([closed with { ReturnedUninvoiced = 1m }]));
        // 100 ordered and received, 80 invoiced, then 20 returned: the invoice of the other 20 may still come.
        var later = Line with { Committed = 100m, Accepted = 80m, DefinitiveReturned = 20m, Invoiced = 80m };
        Assert.Equal((20m, false), (PurchaseOrderUninvoiced.Quantity(later), PurchaseOrderUninvoiced.Complete([later])));
        // Everything was invoiced before the return: complete. Everything went back without an invoice: nothing to invoice.
        Assert.True(PurchaseOrderUninvoiced.Complete([closed with { Invoiced = 4m }]));
        Assert.Equal(0m, PurchaseOrderUninvoiced.Quantity(closed with { Accepted = 0m, DefinitiveReturned = 4m, Invoiced = 0m }));
        // A service line is never received; its invoice alone completes it.
        Assert.True(PurchaseOrderUninvoiced.Complete([Line with { IsService = true, Invoiced = 10m }]));
        Assert.False(PurchaseOrderUninvoiced.Complete([Line with { IsService = true, Invoiced = 9m }]));
    }
}
