using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>Select actual accepted commercial review identities. No client price, PO, physical quantity or review decision.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseIncomingInvoiceUnorderedMatchRequestV1(string ExpectedVersion, IReadOnlyList<Guid> ReviewIds);
/// <summary>Called within the native invoice SERIALIZABLE transaction under the current Match actor/company fence.
/// A review is not a quantity reservation; the native store must claim the whole genuine receipt separately.</summary>
public interface IPurchaseUnorderedInvoiceMatchSourceV1
{
    // Candidates name only the receipts the scope sees; a page is cut from those.
    Task<PurchaseUnorderedServiceInvoiceMatchOptionsV1> ReadServiceOptionsAsync(Guid invoiceId, long expectedVersion, int pageIndex,
        RecordVisibilityV1 visibility, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default) =>
        throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
    Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch>> ReadServicesAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> selections, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default) =>
        throw new PurchasingServiceException(503, "purchasing_unordered_service_source_unavailable");
    Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadOptionsAsync(Guid invoiceId, long expectedVersion, int pageIndex,
        RecordVisibilityV1 visibility, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");
    Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
        IReadOnlyList<Guid> reviewIds, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken token = default);
}

public static class PurchaseUnorderedInvoiceMatchContractV1
{
    public const int OptionsPageSize = 25;
    public static bool ValidOptions(string? expectedVersion, int pageIndex) =>
        PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(expectedVersion, out _)
        && pageIndex >= 0 && pageIndex <= int.MaxValue / OptionsPageSize;
    public static bool ValidMixed(PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1? request) => request is not null
        && Valid(new(request.ExpectedVersion, request.ReviewIds))
        && ValidService(new(request.ExpectedVersion, request.ServiceSelections));
    public static bool ValidService(PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1? request) => request is not null
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedVersion, out _)
        && request.Selections is { Count: > 0 } && request.Selections.All(x => x is not null && x.InvoiceLineId != Guid.Empty && x.ControlId != Guid.Empty
            && PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(x.Quantity, false, out _))
        && request.Selections.Select(x => (x.InvoiceLineId, x.ControlId)).Distinct().Count() == request.Selections.Count;
    public static bool Valid(PurchaseIncomingInvoiceUnorderedMatchRequestV1? request) => request is not null
        && PurchaseInvoiceAcceptanceSelectionContractV1.TryVersion(request.ExpectedVersion, out _)
        && request.ReviewIds is { Count: > 0 } && request.ReviewIds.All(x => x != Guid.Empty)
        && request.ReviewIds.Distinct().Count() == request.ReviewIds.Count;
}

/// <summary>Native current accepted, unclaimed sources only. All decimal and Int64 values use existing lossless wire conventions.</summary>
public sealed record PurchaseUnorderedInvoiceMatchOptionsV1(Guid InvoiceId, string InvoiceVersion, int PageIndex,
    bool HasMore, IReadOnlyList<PurchaseUnorderedInvoiceMatchOptionV1> Items);
public sealed record PurchaseUnorderedInvoiceMatchOptionV1(Guid ReviewId, Guid InvoiceLineId, Guid AcceptanceId,
    Guid AcceptanceLineId, string AcceptanceVersion, Guid ReceiptId, Guid ProductId, Guid UnitId,
    Guid UnitProfileId, string UnitProfileVersion, string Quantity, Guid CurrencyId,
    PurchaseInvoiceAmountsViewV1 Amounts, PurchaseInvoiceAmountsViewV1? FunctionalAmounts,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AcceptedQuantity = null);

/// <summary>Native accepted service-control identities only. No caller price, PO or fabricated stock receipt.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1(string ExpectedVersion, IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> Selections);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseUnorderedServiceInvoiceSelectionV1(Guid InvoiceLineId, Guid ControlId, string Quantity);

public sealed record PurchaseUnorderedServiceInvoiceMatchOptionsV1(Guid InvoiceId, string InvoiceVersion, int PageIndex,
    bool HasMore, IReadOnlyList<PurchaseUnorderedServiceInvoiceMatchOptionV1> Items);
public sealed record PurchaseUnorderedServiceInvoiceMatchOptionV1(Guid ControlId, Guid AcceptanceId, Guid AcceptanceLineId,
    string AcceptanceVersion, Guid ServiceTypeId, string ServiceTypeVersion, Guid UnitId, Guid UnitProfileId,
    string UnitProfileVersion, int QuantityScale, string AcceptedQuantity, string AvailableQuantity, IReadOnlyList<Guid> InvoiceLineIds);

/// <summary>One native invoice match containing both actual source families. No client price or PO.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1(string ExpectedVersion,
    IReadOnlyList<Guid> ReviewIds, IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> ServiceSelections);
