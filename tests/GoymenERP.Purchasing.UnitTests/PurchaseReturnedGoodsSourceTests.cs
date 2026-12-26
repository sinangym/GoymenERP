using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>What the finalised invoices of a receipt of 10 prove about a return of 3, without the preparer's split.</summary>
public sealed class PurchaseReturnedGoodsSourceTests
{
    [Theory]
    [InlineData("", "", 3)] // No invoice before the return.
    [InlineData("", "7", 3)] // The only invoice already left the return out.
    [InlineData("10", "", 0)] // The whole receipt was billed: invoiced goods went back.
    [InlineData("6;4", "", 0)] // Together the earlier invoices billed the whole receipt.
    [InlineData("8", "", null)] // Between: nothing says which goods went back.
    [InlineData("8", "2", null)] // An invoice that names the return does not speak for the one that does not.
    public void Finalised_invoices_prove_where_a_return_came_from_or_nothing_is_said(string silent, string naming, int? uninvoiced)
    {
        var (id, receipt) = (Guid.NewGuid(), Guid.NewGuid());
        PurchaseReturnedGoodsSource.FinalShare[] invoices = [.. Quantities(silent).Select(quantity => new PurchaseReturnedGoodsSource.FinalShare(receipt, quantity, [])),
            .. Quantities(naming).Select(quantity => new PurchaseReturnedGoodsSource.FinalShare(receipt, quantity, [id]))];

        Assert.Equal((decimal?)uninvoiced, PurchaseReturnedGoodsSource.Proved(id, 3m, 10m, invoices));

        static IEnumerable<decimal> Quantities(string text) => text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(decimal.Parse);
    }

    [Fact]
    public void A_receipt_whose_quantity_cannot_be_read_proves_nothing() =>
        Assert.Null(PurchaseReturnedGoodsSource.Proved(Guid.NewGuid(), 3m, 0m, [new(Guid.NewGuid(), 10m, [])]));
}
