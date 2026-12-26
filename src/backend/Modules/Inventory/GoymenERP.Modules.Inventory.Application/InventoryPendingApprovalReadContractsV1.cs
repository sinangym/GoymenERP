using GoymenERP.Modules.Inventory.Domain.Labels;

namespace GoymenERP.Modules.Inventory.Application;

public static class InventoryPendingApprovalReadContractV1
{
    public const int MaximumLabelCodeLength = MaterialLabel.MaximumCodeLength;

    public static bool IsCanonicalLabelCode(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length <= MaximumLabelCodeLength
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    /// <summary>Exactly one whole set of figures: the three kilogram texts, or the label's own base unit with its three texts.</summary>
    public static bool HasOneScrapQuantity(InventoryStockScrapPendingApprovalItemV1 item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.BaseQuantity is { } native
            ? item.BookKg is null && item.ScrapKg is null && item.RemainingKg is null
                && native.UnitId != Guid.Empty && native.UnitProfileId != Guid.Empty && native.QuantityScale is >= 0 and <= 28
                && !string.IsNullOrWhiteSpace(native.UnitProfileVersion) && !string.IsNullOrWhiteSpace(native.BookQuantity)
                && !string.IsNullOrWhiteSpace(native.ScrapQuantity) && !string.IsNullOrWhiteSpace(native.RemainingQuantity)
            : !string.IsNullOrWhiteSpace(item.BookKg) && !string.IsNullOrWhiteSpace(item.ScrapKg)
                && !string.IsNullOrWhiteSpace(item.RemainingKg);
    }
}

public static class InventoryPendingApprovalKindsV1
{
    public const string StockCount = "inventory.stock-count.v1";
    public const string StockScrap = "inventory.stock-scrap.v1";
}

public enum InventoryPendingApprovalReadOutcomeV1
{
    Found,
    NotFound,
    Denied,
    Unavailable,
}

public sealed record InventoryPendingApprovalReadContextV1(
    Guid CompanyId,
    string ActorId);

public sealed record InventoryStockCountPendingApprovalItemV1(
    Guid CountId,
    Guid CompanyId,
    Guid LabelId,
    string LabelCode,
    string LabelVersion,
    string OwnerKind,
    Guid OwnerId,
    string CustodianKind,
    Guid CustodianId,
    Guid LocationId,
    Guid ProductId,
    string Block,
    string BookKg,
    string CountedKg,
    string DifferenceKg,
    string Reason,
    string SubmittedBy,
    DateTimeOffset SubmittedAtUtc);

/// <summary>
/// The quantities of a scrap request counted in the label's own base unit (piece, metre…), exact text in <see cref="UnitId"/>. They
/// are never kilograms and nothing here is converted.
/// </summary>
public sealed record InventoryStockScrapPendingBaseQuantityV1(
    Guid UnitId,
    Guid UnitProfileId,
    string UnitProfileVersion,
    int QuantityScale,
    string BookQuantity,
    string ScrapQuantity,
    string RemainingQuantity);

/// <summary>A pending scrap request: either the three kilogram figures or <see cref="BaseQuantity"/> is present, never both.</summary>
public sealed record InventoryStockScrapPendingApprovalItemV1(
    Guid ScrapId,
    Guid CompanyId,
    Guid LabelId,
    string LabelCode,
    string LabelVersion,
    string OwnerKind,
    Guid OwnerId,
    string CustodianKind,
    Guid CustodianId,
    Guid LocationId,
    Guid ProductId,
    string Block,
    string? BookKg,
    string? ScrapKg,
    string? RemainingKg,
    string Reason,
    string SubmittedBy,
    DateTimeOffset SubmittedAtUtc,
    InventoryStockScrapPendingBaseQuantityV1? BaseQuantity = null);

public sealed record InventoryStockCountPendingApprovalPageV1(
    Guid CompanyId,
    IReadOnlyList<InventoryStockCountPendingApprovalItemV1> Items,
    string? NextCursor);

public sealed record InventoryStockScrapPendingApprovalPageV1(
    Guid CompanyId,
    IReadOnlyList<InventoryStockScrapPendingApprovalItemV1> Items,
    string? NextCursor);

public sealed record InventoryStockCountPendingApprovalDetailV1(
    InventoryStockCountPendingApprovalItemV1 Item);

public sealed record InventoryStockScrapPendingApprovalDetailV1(
    InventoryStockScrapPendingApprovalItemV1 Item);

public sealed record InventoryPendingApprovalReadResultV1<T>(
    InventoryPendingApprovalReadOutcomeV1 Outcome,
    T? Resource) where T : class;

/// <summary>
/// Inventory-owned, company-filtered persistence read. Implementations return only undecided rows submitted by
/// another actor and never write, approve or reject anything.
/// </summary>
public interface IInventoryPendingApprovalReaderV1
{
    Task<IReadOnlyList<InventoryStockCountPendingApprovalItemV1>> ReadStockCountsAsync(
        string excludingActorId,
        DateTimeOffset? afterSubmittedAtUtc,
        Guid? afterCountId,
        int limit,
        CancellationToken cancellationToken);

    Task<InventoryStockCountPendingApprovalItemV1?> ReadStockCountAsync(
        Guid countId,
        string excludingActorId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<InventoryStockScrapPendingApprovalItemV1>> ReadStockScrapsAsync(
        string excludingActorId,
        DateTimeOffset? afterSubmittedAtUtc,
        Guid? afterScrapId,
        int limit,
        CancellationToken cancellationToken);

    Task<InventoryStockScrapPendingApprovalItemV1?> ReadStockScrapAsync(
        Guid scrapId,
        string excludingActorId,
        CancellationToken cancellationToken);
}

/// <summary>
/// D-05 read side for non-zero stock counts that still await the existing stock-count decision. The service
/// revalidates label/balance read and stock-count approve authority before and after every owner read.
/// </summary>
public interface IInventoryStockCountPendingApprovalReadServiceV1
{
    Task<InventoryPendingApprovalReadResultV1<InventoryStockCountPendingApprovalPageV1>> ListAsync(
        InventoryPendingApprovalReadContextV1 context,
        string? cursor,
        CancellationToken cancellationToken);

    Task<InventoryPendingApprovalReadResultV1<InventoryStockCountPendingApprovalDetailV1>> GetAsync(
        InventoryPendingApprovalReadContextV1 context,
        Guid countId,
        CancellationToken cancellationToken);
}

/// <summary>
/// D-05 read side for stock scraps that still await the existing stock-scrap decision. The service revalidates
/// label/balance read and stock-scrap approve authority before and after every owner read.
/// </summary>
public interface IInventoryStockScrapPendingApprovalReadServiceV1
{
    Task<InventoryPendingApprovalReadResultV1<InventoryStockScrapPendingApprovalPageV1>> ListAsync(
        InventoryPendingApprovalReadContextV1 context,
        string? cursor,
        CancellationToken cancellationToken);

    Task<InventoryPendingApprovalReadResultV1<InventoryStockScrapPendingApprovalDetailV1>> GetAsync(
        InventoryPendingApprovalReadContextV1 context,
        Guid scrapId,
        CancellationToken cancellationToken);
}
