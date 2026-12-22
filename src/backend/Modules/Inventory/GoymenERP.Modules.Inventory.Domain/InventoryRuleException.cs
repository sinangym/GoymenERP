using GoymenERP.Modules.Inventory.Domain.Balances;

namespace GoymenERP.Modules.Inventory.Domain;

/// <summary>
/// A stock rule refused the operation. <see cref="Code"/> is the stable, machine-readable
/// reason; the message is for people. Nothing is partly applied when this is thrown.
/// </summary>
public sealed class InventoryRuleException : Exception
{
    public InventoryRuleException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>
    /// A negative-stock refusal that names the line it stopped (SAT-D318). The code is always
    /// <see cref="InventoryRuleCodes.NegativePhysicalStock"/>; the shortfall only adds which line and which bucket.
    /// </summary>
    public InventoryRuleException(StockShortfall shortfall, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentNullException.ThrowIfNull(shortfall);
        Code = InventoryRuleCodes.NegativePhysicalStock;
        Shortfall = shortfall;
    }

    public string Code { get; }

    /// <summary>
    /// Set only on a <see cref="InventoryRuleCodes.NegativePhysicalStock"/> refusal raised by the ledger: the refused
    /// movement line and the bucket it would have taken below zero. Null for every other refusal.
    /// </summary>
    public StockShortfall? Shortfall { get; }
}

/// <summary>The stable refusal codes. A consumer maps these, never the message text.</summary>
public static class InventoryRuleCodes
{
    /// <summary>A kilogram value needs more than 3 decimals (Ö2); it is refused, never cut.</summary>
    public const string KilogramPrecisionExceeded = "inventory_kg_precision_exceeded";

    /// <summary>A movement quantity must be a positive kilogram amount.</summary>
    public const string QuantityNotPositive = "inventory_quantity_not_positive";

    /// <summary>The movement would take a physical balance below zero.</summary>
    public const string NegativePhysicalStock = "inventory_negative_physical_stock";

    /// <summary>The same movement was offered to the ledger (or to a reconciliation) a second time.</summary>
    public const string DuplicateMovement = "inventory_duplicate_movement";

    /// <summary>
    /// One label would hold stock in two physical places (company, owner, custodian, location
    /// or product) at once. A label is one physical piece: moving it is a transfer (T13), a
    /// second piece is a split with a new identity (T13). Only its block state may differ.
    /// </summary>
    public const string LabelInTwoPositions = "inventory_label_in_two_positions";

    /// <summary>A required identity (company, owner, location, product, lot, label, …) is missing.</summary>
    public const string MissingReference = "inventory_missing_reference";

    /// <summary>A customer goods receipt that breaks its own shape (AG-042).</summary>
    public const string InvalidCustomerReceipt = "inventory_customer_receipt_invalid";

    /// <summary>The customer's document number and date are missing or only half given.</summary>
    public const string CustomerReceiptDocumentRequired = "inventory_customer_receipt_document_required";

    /// <summary>The weighing ticket number is missing.</summary>
    public const string CustomerReceiptWeighingRequired = "inventory_customer_receipt_weighing_required";

    /// <summary>The movement's lines do not describe a valid movement of its kind.</summary>
    public const string InvalidMovement = "inventory_invalid_movement";

    /// <summary>A cost result contradicts its own status (e.g. an amount while not calculated).</summary>
    public const string InvalidCostResult = "inventory_invalid_cost_result";

    /// <summary>A label document requirement or reprint request is not valid.</summary>
    public const string InvalidLabelOperation = "inventory_invalid_label_operation";

    /// <summary>A split or merge contradicts its same-company, whole-piece or mass-conservation rules.</summary>
    public const string InvalidLabelTransformation = "inventory_invalid_label_transformation";

    /// <summary>
    /// A position names a label of another company. A label is a tenant record of the company
    /// that holds its stock (ADR-INV-001 A); it never appears under another company.
    /// </summary>
    public const string LabelCompanyMismatch = "inventory_label_company_mismatch";

    /// <summary>
    /// A receipt names a label that already holds stock. A label is one physical piece that
    /// arrives once; a second arrival of a stock-bearing label is a double count (ORG #281 P3-1).
    /// A label whose stock has all left may be received again (a return is T13's own kind).
    /// </summary>
    public const string LabelAlreadyInStock = "inventory_label_already_in_stock";

    /// <summary>This source (or source line) already caused a movement of this kind (ORG #281 P3-1).</summary>
    public const string DuplicateSource = "inventory_duplicate_source";

    /// <summary>
    /// The source was already answered at the other grain for this kind: whole after lines, or a
    /// line after the whole. Both would count the same quantity twice (#293 ORG P3-1).
    /// </summary>
    public const string SourceGrainMismatch = "inventory_source_grain_mismatch";

    /// <summary>
    /// An opening count is not a valid count document: no counted piece, a piece counted twice, a lot
    /// given with two sets of facts, a label that does not name its own lot, or a missing sheet reference
    /// (INV-OPEN-1).
    /// </summary>
    public const string InvalidOpeningCount = "inventory_invalid_opening_count";

    /// <summary>
    /// A stock count (ST-05, DEC-STK-007) is not a valid count: no reason, a non-UTC time, a position of
    /// another company, or an adjustment asked of a count without a difference.
    /// </summary>
    public const string InvalidStockCount = "inventory_invalid_stock_count";

    /// <summary>
    /// A scrap write-off is not valid: no reason, a non-UTC time, a position of another company, or a scrap
    /// quantity that is not positive or exceeds the book quantity of the piece.
    /// </summary>
    public const string InvalidStockScrap = "inventory_invalid_stock_scrap";

    /// <summary>
    /// A two-leg transfer contradicts its same-company, whole-label, source-context, version or lifecycle rules.
    /// </summary>
    public const string InvalidTransfer = "inventory_invalid_transfer";

    /// <summary>
    /// KLN-D119: a piece count is not valid — negative or fractional, lines of one label in one movement that disagree
    /// about carrying it, a piece-tracking bucket whose pieces and kilograms are not both zero or both positive, or a
    /// split/merge whose output pieces do not add up to its source pieces.
    /// </summary>
    public const string InvalidPieceCount = "inventory_invalid_piece_count";

    /// <summary>KLN-D119: the label tracks pieces and the movement does not say how many; refused, never guessed (fail-closed).</summary>
    public const string PieceCountRequired = "inventory_piece_count_required";

    /// <summary>KLN-D119: the label holds stock without a piece count (stocked before AK-2); a count is not backfilled onto it.</summary>
    public const string PieceCountNotTracked = "inventory_piece_count_not_tracked";

    /// <summary>KLN-D119: the movement would take a label's piece count below zero.</summary>
    public const string NegativePieceCount = "inventory_negative_piece_count";
}
