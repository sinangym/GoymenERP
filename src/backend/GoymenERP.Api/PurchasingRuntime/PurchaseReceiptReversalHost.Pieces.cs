using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>
/// AG-020 / KIM-D128 (KLN-D119): the pieces of a KILOGRAM purchase line's label in an undo or a correction. The label itself decides
/// for the undo — a label received with pieces gives them back with their kilograms, a label received without a count (a card without
/// the ADET unit, or a receipt older than the count) is undone in kilograms alone. The replacement is a new receipt, so the product
/// card decides, as in the goods receipt.
/// </summary>
internal sealed partial class PurchaseReceiptReversalHost
{
    /// <summary>The pieces leaving the label; null for a label without a count. Nothing is derived from the kilograms.</summary>
    internal static int? UndoPiecesOf(PurchaseReceiptAdjustmentTargetV1 target, string? undoQuantity, string undoKg, int? enteredPieces,
        string originalKg, int? originalPieces, bool isSupplierReturn)
    {
        if (IsPieceLine(target))
        {
            if (enteredPieces is not null) throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountNotExpected);
            return PieceCountOf(unitIsKilogram: false, undoQuantity, isSupplierReturn);
        }

        if (originalPieces is not { } received)
            return enteredPieces is null ? null : throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountNotExpected);
        if (isSupplierReturn) throw PieceRefusal(PurchaseSupplierReturnCodesV1.KilogramLinePiecesUnsupported);
        if (enteredPieces is not { } pieces) throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountRequired);
        // The whole label leaves with every piece and a part of it leaves at least one behind; Inventory enforces what is left after
        // earlier partial undos.
        if (QuantityText(undoKg) == QuantityText(originalKg) ? pieces != received : pieces >= received)
            throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountMismatch);
        return pieces;
    }

    /// <summary>
    /// The pieces the first attempt sent to Inventory, for its same-key replay: a piece line's undo quantity or a kilogram line's
    /// entered count. The line's unit never changes, so no current state decides the answer of a recorded command.
    /// </summary>
    internal static int? ReplayPiecesOf(PurchaseReceiptAdjustmentTargetV1 target, string? undoQuantity, int? enteredPieces, bool isSupplierReturn) =>
        IsPieceLine(target) ? PieceCountOf(unitIsKilogram: false, undoQuantity, isSupplierReturn) : enteredPieces;

    /// <summary>The replacement label's pieces: a piece line's accepted quantity, or a kilogram line's count when the card has ADET.</summary>
    private async Task<int?> ReplacementPiecesAsync(PurchaseReceiptAdjustmentTargetV1 target, RecordPurchaseGoodsReceiptV1 next,
        Func<CancellationToken, Task> freshAuthority, CancellationToken token)
    {
        const string field = "replacementReceipt.pieceCount";
        if (!target.UnitIsKilogram)
        {
            if (next.PieceCount is not null) throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountNotExpected, field);
            return IsPieceLine(target) ? ReplacementPieceCountOf(unitIsKilogram: false, next.AcceptedQuantity) : null;
        }

        var port = services.GetService<IPurchaseProductPieceUnitPortV1>() ?? throw Unavailable();
        var answer = await port.ReadAsync(target.ProductId, token);
        await freshAuthority(token);
        return answer switch
        {
            PurchaseProductPieceUnitAnswerV1.OnCard => next.PieceCount
                ?? throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountRequired, field),
            PurchaseProductPieceUnitAnswerV1.NotOnCard => next.PieceCount is null ? null
                : throw PieceRefusal(PurchaseReceiptAdjustmentCodesV1.PieceCountNotExpected, field),
            PurchaseProductPieceUnitAnswerV1.Denied => throw new PurchasingServiceException(403, "forbidden"),
            _ => throw Unavailable(),
        };
    }

    /// <summary>Inventory's own piece rule refused an entered count (e.g. more than what earlier undos left on the label).</summary>
    private static bool IsPieceMismatch(InventoryGoodsReceiptReversalException exception, bool countEntered) => countEntered
        && exception is { Status: 400, InnerException: InventoryRuleException };

    private static bool IsPieceLine(PurchaseReceiptAdjustmentTargetV1 target) => !target.UnitIsKilogram && !target.UnitIsMeasure;

    private static PurchasingServiceException PieceRefusal(string code, string field = "pieceCount") =>
        new(422, code, [new PurchasingFieldError(field, code)]);
}
