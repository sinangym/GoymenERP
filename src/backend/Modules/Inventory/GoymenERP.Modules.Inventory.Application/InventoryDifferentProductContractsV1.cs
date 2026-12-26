using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>
/// SAT-D564: the one gate of loading another product than the ordered one. A different quality may leave only when the delivery document names
/// what was really loaded; the owner of that document registers its answer. Until then the choice is refused and nothing is stored.
/// </summary>
public interface IInventoryLoadedProductDocumentV1
{
    bool PrintsLoadedProduct { get; }
}

/// <summary>The default until the delivery document prints the loaded product: closed.</summary>
public sealed class InventoryOrderedProductDocumentV1 : IInventoryLoadedProductDocumentV1
{
    public bool PrintsLoadedProduct => false;
}

/// <summary>One product card as the choice shows it; a figure the card does not say is null, never guessed.</summary>
public sealed record InventoryComparedProductV1(Guid ProductId, string ProductVersion, string? ProductCode, string? ProductName,
    decimal? ThicknessMm, decimal? WidthMm, decimal? LengthMm, string? CoatingCode);

/// <summary>
/// What the user sees before choosing a label of another product for an order line. <c>SameQualityAndType</c> is null when a card's technical
/// facts are incomplete. <c>Lots</c> are the label's origins with the quality their certificates declare; <c>LotsComplete</c> is false when
/// they could not all be followed. <c>CanChoose</c> is the gate of <see cref="IInventoryLoadedProductDocumentV1"/>.
/// </summary>
public sealed record InventoryDifferentProductV1(Guid CompanyId, Guid SalesOrderId, Guid SalesOrderLineId, Guid LabelId, string LabelVersion,
    string LabelCode, string UnreservedKg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? UnreservedPieces,
    bool CanChoose, InventoryComparedProductV1 Ordered, InventoryComparedProductV1 Loaded, bool? SameQualityAndType,
    bool LotsComplete, IReadOnlyList<InventoryLotTraceSourceV1> Lots);

public interface IInventoryDifferentProductReaderV1
{
    /// <summary>
    /// Null: the company has no such label. Refuses with <see cref="InventoryAllocationException"/>: 422 a label of the ordered product, 409 a
    /// label without free, unreserved, company-owned stock, 503 facts that cannot be read.
    /// </summary>
    Task<InventoryDifferentProductV1?> ReadAsync(Guid salesOrderId, Guid salesOrderLineId, InventoryProductVersionV1 ordered, Guid labelId,
        CancellationToken cancellationToken = default);
}

public static class InventoryDifferentProductApiV1
{
    public const string Path = "/physical-allocations/different-product";
    public const string GetOperationId = "GetInventoryDifferentProductV1";
}
