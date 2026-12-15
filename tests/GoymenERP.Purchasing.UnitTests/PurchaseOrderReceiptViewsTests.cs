using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// hubvogal H-12: the purchase order list's per-unit quantity totals and receipt badge. Units are never converted (S-3): a piece
/// line is never added to the kilograms. SENTETIK.
/// </summary>
public sealed class PurchaseOrderReceiptViewsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Supplier = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid KgUnit = Guid.Parse("44444444-4444-4444-8444-444444444442");
    private static readonly Guid PieceUnit = Guid.Parse("44444444-4444-4444-8444-444444444441");
    private static readonly Guid Product = Guid.Parse("55555555-5555-4555-8555-555555555555");

    private static (PurchaseOrder Order, PurchaseOrderLine KgA, PurchaseOrderLine KgB, PurchaseOrderLine Piece) ApprovedOrder()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Company, Supplier, T0, "SENTETIK-hazirlayan");
        var kgA = order.AddLine(order.Version, Guid.NewGuid(), Product, KgUnit, Quantity.Of(1500.5m, QuantityUnit.Kilogram), T0);
        var piece = order.AddLine(order.Version, Guid.NewGuid(), Product, PieceUnit, Quantity.Of(40m, QuantityUnit.Piece), T0);
        var kgB = order.AddLine(order.Version, Guid.NewGuid(), Product, KgUnit, Quantity.Of(499.5m, QuantityUnit.Kilogram), T0);
        order.Approve(order.Version, "SENTETIK-onaylayan", T0);
        return (order, kgA, kgB, piece);
    }

    [Fact]
    public void Kilogram_lines_are_summed_together_and_a_piece_line_stays_in_its_own_unit_never_converted()
    {
        var (order, kgA, _, _) = ApprovedOrder();
        order.RecordAcceptance(order.Version, Guid.NewGuid(), kgA.Id, Quantity.Of(1000m, QuantityUnit.Kilogram), T0);

        var totals = PurchaseOrderReceiptViews.QuantityTotals(order);

        Assert.Equal(
            [
                new PurchaseOrderQuantityTotalView(KgUnit, "Kilogram", "2000.0", "1000", "1000.0"),
                new PurchaseOrderQuantityTotalView(PieceUnit, "Piece", "40", "0", "40"),
            ],
            totals);
    }

    [Fact]
    public void The_receipt_badge_is_none_then_partial_then_complete_as_every_line_is_accepted()
    {
        var (order, kgA, kgB, piece) = ApprovedOrder();
        Assert.Equal(PurchaseOrderReceiptStatesV1.None, PurchaseOrderReceiptViews.ReceiptState(order));

        order.RecordAcceptance(order.Version, Guid.NewGuid(), piece.Id, Quantity.Of(40m, QuantityUnit.Piece), T0);
        Assert.Equal(PurchaseOrderReceiptStatesV1.Partial, PurchaseOrderReceiptViews.ReceiptState(order));

        order.RecordAcceptance(order.Version, Guid.NewGuid(), kgA.Id, Quantity.Of(1500.5m, QuantityUnit.Kilogram), T0);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), kgB.Id, Quantity.Of(499.5m, QuantityUnit.Kilogram), T0);
        Assert.Equal(PurchaseOrderReceiptStatesV1.Complete, PurchaseOrderReceiptViews.ReceiptState(order));
    }

    [Fact]
    public void A_line_closed_short_after_a_partial_receipt_is_closed_short_not_complete()
    {
        var (order, kgA, kgB, piece) = ApprovedOrder();
        order.RecordAcceptance(order.Version, Guid.NewGuid(), piece.Id, Quantity.Of(40m, QuantityUnit.Piece), T0);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), kgB.Id, Quantity.Of(499.5m, QuantityUnit.Kilogram), T0);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), kgA.Id, Quantity.Of(1000m, QuantityUnit.Kilogram), T0);
        order.CloseLine(order.Version, kgA.Id, "SENTETIK-kapatan", "eksik teslim", T0);

        Assert.Equal(PurchaseOrderReceiptStatesV1.ClosedShort, PurchaseOrderReceiptViews.ReceiptState(order));
        Assert.Equal("0.0", PurchaseOrderReceiptViews.QuantityTotals(order)[0].Remaining);
    }
}
