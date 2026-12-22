using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AK-3 / AK-8b (KLN-D119): the undo quantity of a piece purchase line is its piece count for EVERY receipt adjustment — a
/// supplier return, a receipt correction and an undo — so Inventory takes the pieces out of the piece-tracking label with the
/// kilograms. A kilogram line sends none, exactly as before; a fraction of a piece is refused, never converted.
/// </summary>
public sealed class PurchaseReceiptReversalPieceCountTests
{
    [Theory]
    [InlineData("3", false, 3)]
    [InlineData("12", false, 12)]
    [InlineData("3", true, 3)]
    public void A_partial_or_full_undo_of_a_piece_line_carries_its_whole_pieces_to_Inventory(string undoQuantity, bool supplierReturn, int pieces)
    {
        Assert.Equal(pieces, PurchaseReceiptReversalHost.PieceCountOf(unitIsKilogram: false, undoQuantity, supplierReturn));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("2.5")]
    [InlineData(null)]
    public void A_kilogram_line_sends_no_piece_count(string? undoQuantity)
    {
        Assert.Null(PurchaseReceiptReversalHost.PieceCountOf(unitIsKilogram: true, undoQuantity, isSupplierReturn: false));
        Assert.Null(PurchaseReceiptReversalHost.PieceCountOf(unitIsKilogram: true, undoQuantity, isSupplierReturn: true));
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("")]
    [InlineData(null)]
    public void A_fraction_a_zero_or_a_missing_piece_quantity_is_refused_422_with_the_flows_own_code(string? undoQuantity)
    {
        var undo = Assert.Throws<PurchasingServiceException>(() =>
            PurchaseReceiptReversalHost.PieceCountOf(unitIsKilogram: false, undoQuantity, isSupplierReturn: false));
        var supplierReturn = Assert.Throws<PurchasingServiceException>(() =>
            PurchaseReceiptReversalHost.PieceCountOf(unitIsKilogram: false, undoQuantity, isSupplierReturn: true));

        Assert.Equal((422, PurchaseReceiptAdjustmentCodesV1.PieceCountRequired), (undo.Status, undo.Code));
        Assert.Equal((422, PurchaseSupplierReturnCodesV1.PieceCountRequired), (supplierReturn.Status, supplierReturn.Code));
        Assert.Equal("undoQuantity", Assert.Single(undo.Errors).Field);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("7", 7)]
    public void A_correction_replacement_on_a_piece_line_enters_the_new_label_with_its_whole_pieces(string acceptedQuantity, int pieces)
    {
        Assert.Equal(pieces, PurchaseReceiptReversalHost.ReplacementPieceCountOf(unitIsKilogram: false, acceptedQuantity));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("2.5")]
    public void A_correction_replacement_on_a_kilogram_line_sends_no_piece_count(string acceptedQuantity)
    {
        Assert.Null(PurchaseReceiptReversalHost.ReplacementPieceCountOf(unitIsKilogram: true, acceptedQuantity));
    }

    [Theory]
    [InlineData("2.5")]
    [InlineData("0")]
    [InlineData("")]
    [InlineData(null)]
    public void A_correction_replacement_fraction_zero_or_missing_piece_quantity_is_refused_422(string? acceptedQuantity)
    {
        var refused = Assert.Throws<PurchasingServiceException>(() =>
            PurchaseReceiptReversalHost.ReplacementPieceCountOf(unitIsKilogram: false, acceptedQuantity));

        Assert.Equal((422, PurchaseReceiptAdjustmentCodesV1.PieceCountRequired), (refused.Status, refused.Code));
        Assert.Equal("replacementReceipt.acceptedQuantity", Assert.Single(refused.Errors).Field);
    }

    private const string Kg = "1200";

    private static PurchaseReceiptAdjustmentTargetV1 Target(bool kilogram, bool measure = false) => new(Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "7", Guid.NewGuid(), kilogram, "4", Kg, "0") { UnitIsMeasure = measure };

    private static int? Undo(PurchaseReceiptAdjustmentTargetV1 target, string kg, int? entered, int? received, bool supplierReturn = false) =>
        PurchaseReceiptReversalHost.UndoPiecesOf(target, "3", kg, entered, Kg, received, supplierReturn);

    [Fact]
    public void A_kilogram_label_gives_back_all_its_pieces_with_all_its_kilograms_and_keeps_one_with_a_part()
    {
        var target = Target(kilogram: true);
        Assert.Equal(100, Undo(target, "1200.000", 100, 100));
        Assert.Equal(40, Undo(target, "480", 40, 100));

        foreach (var (kg, entered) in new[] { ("1200", 99), ("480", 100), ("480", 101) })
        {
            var refused = Assert.Throws<PurchasingServiceException>(() => Undo(target, kg, entered, 100));
            Assert.Equal((422, PurchaseReceiptAdjustmentCodesV1.PieceCountMismatch), (refused.Status, refused.Code));
            Assert.Equal("pieceCount", Assert.Single(refused.Errors).Field);
        }

        var missing = Assert.Throws<PurchasingServiceException>(() => Undo(target, Kg, null, 100));
        Assert.Equal((422, PurchaseReceiptAdjustmentCodesV1.PieceCountRequired), (missing.Status, missing.Code));
    }

    [Fact]
    public void A_kilogram_label_received_without_a_count_is_undone_and_returned_in_kilograms_alone()
    {
        var target = Target(kilogram: true);
        Assert.Null(Undo(target, Kg, null, null));
        Assert.Null(Undo(target, Kg, null, null, supplierReturn: true));
        var refused = Assert.Throws<PurchasingServiceException>(() => Undo(target, Kg, 100, null));
        Assert.Equal((422, PurchaseReceiptAdjustmentCodesV1.PieceCountNotExpected), (refused.Status, refused.Code));
    }

    [Fact]
    public void A_counted_kilogram_label_is_not_returned_to_its_supplier_without_its_pieces()
    {
        var refused = Assert.Throws<PurchasingServiceException>(() => Undo(Target(kilogram: true), Kg, null, 100, supplierReturn: true));
        Assert.Equal((422, PurchaseSupplierReturnCodesV1.KilogramLinePiecesUnsupported), (refused.Status, refused.Code));
    }

    [Fact]
    public void A_piece_line_keeps_its_undo_quantity_as_the_count_and_a_measure_line_has_none()
    {
        Assert.Equal(3, Undo(Target(kilogram: false), "36", null, 12));
        Assert.Throws<PurchasingServiceException>(() => Undo(Target(kilogram: false), "36", 3, 12));
        Assert.Null(Undo(Target(kilogram: false, measure: true), "36", null, null));
    }

    [Fact]
    public void A_replay_names_the_pieces_of_the_first_attempt()
    {
        Assert.Equal(3, PurchaseReceiptReversalHost.ReplayPiecesOf(Target(kilogram: false), "3", null, isSupplierReturn: false));
        Assert.Equal(40, PurchaseReceiptReversalHost.ReplayPiecesOf(Target(kilogram: true), "480", 40, isSupplierReturn: false));
        Assert.Null(PurchaseReceiptReversalHost.ReplayPiecesOf(Target(kilogram: true), "480", null, isSupplierReturn: false));
        Assert.Null(PurchaseReceiptReversalHost.ReplayPiecesOf(Target(kilogram: false, measure: true), "2.5", null, isSupplierReturn: false));
    }
}
