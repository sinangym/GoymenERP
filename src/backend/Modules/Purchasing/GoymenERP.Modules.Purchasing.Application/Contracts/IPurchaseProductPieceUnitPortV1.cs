namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>
/// AG-020 / KIM-D66 / KIM-D128 (KLN-D119): the Purchasing-owned boundary for one fact of the product card — does the card carry
/// the ADET unit? Such goods are counted, so a receipt on a KILOGRAM order line then also names its pieces; a card without the unit
/// keeps the kilogram-only receipt. The criterion is the card's own unit list, never a product family. The host reads the Product
/// owner; the answer carries no count and no conversion. Unwired or unreadable is 503: nothing is guessed.
/// </summary>
public interface IPurchaseProductPieceUnitPortV1
{
    Task<PurchaseProductPieceUnitAnswerV1> ReadAsync(Guid productId, CancellationToken cancellationToken = default);
}

public enum PurchaseProductPieceUnitAnswerV1
{
    /// <summary>The owner cannot answer (or the card is unknown): 503, nothing recorded.</summary>
    Unavailable = 0,

    /// <summary>The actor/company may not read the product: 403.</summary>
    Denied = 1,

    /// <summary>The card has no ADET unit: the receipt is kilogram-only, exactly as before.</summary>
    NotOnCard = 2,

    /// <summary>The card has the ADET unit: a receipt on a kilogram line names its pieces.</summary>
    OnCard = 3,
}
