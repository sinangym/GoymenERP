using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>ALS-D170: both parts of one supplier return as the person read them from its dispatch note, the receipt and the invoices.</summary>
public sealed record RequestPurchaseReturnShareV1(string ExpectedVersion, Guid SupplierReturnId, Guid GoodsAcceptanceId, string InvoicedQuantity,
    string UninvoicedQuantity, string DispatchNo, IReadOnlyList<Guid> InvoiceIds, string Reason);

public sealed record DecidePurchaseReturnShareV1(bool Approved, string? Reason);

public sealed record PurchaseReturnShareRecordV1(Guid ClaimId, PurchaseReturnShareClaim Claim, string Reason, string RequestedBy, DateTimeOffset RequestedAtUtc,
    bool? Approved, string? DecisionReason, string? DecidedBy, DateTimeOffset? DecidedAtUtc);

/// <param name="Uninvoiced">Null: nothing says which goods went back; then, and when somebody <paramref name="Declared"/> it, <paramref name="Room"/> is set.</param>
/// <param name="BilledAgain">What living supplier return invoices bill of this return.</param>
public sealed record PurchaseReturnShareSourceV1(Guid SupplierReturnId, Guid GoodsAcceptanceId, Guid OrderLineId, decimal Quantity, decimal? Uninvoiced, bool Declared,
    PurchaseReturnShareRoom? Room, decimal BilledAgain, DateTimeOffset RecordedAtUtc);

public sealed record PurchaseReturnShareFactsV1(StoredPurchaseOrder Parent, IReadOnlyList<PurchaseReturnShareSourceV1> Returns, IReadOnlyList<PurchaseReturnShareRecordV1> Claims);

public sealed record PurchaseReturnShareWriteV1(Guid ClaimId, bool IsReplay, string OriginalCorrelationId);

public interface IPurchaseReturnShareStoreV1
{
    Task<PurchaseReturnShareFactsV1?> ReadReturnSharesAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>The step this key already wrote; a different content or person under the same key is refused.</summary>
    Task<PurchaseReturnShareWriteV1?> FindReturnShareStepAsync(PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default);

    /// <summary>Records a claim under the order's line locks; nothing reads it before it is approved. Null: no such order.</summary>
    Task<PurchaseReturnShareWriteV1?> RequestReturnShareAsync(Guid orderId, long expectedVersion, Guid supplierReturnId, Func<PurchaseReturnShareSourceV1?, PurchaseReturnShareClaim> claim,
        string reason, PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);

    /// <summary>Approves or refuses the open claim. Neither moves stock nor changes the order, the return or an invoice.</summary>
    Task<PurchaseReturnShareWriteV1?> DecideReturnShareAsync(Guid orderId, Guid claimId, DecidePurchaseReturnShareV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);
}

public interface IPurchaseReturnShareServiceV1
{
    Task<PurchaseReturnSharesViewV1> GetReturnSharesAsync(Guid orderId, CancellationToken cancellationToken = default);
    Task<PurchaseReturnShareResponseV1> RequestReturnShareAsync(Guid orderId, RequestPurchaseReturnShareV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<PurchaseReturnShareResponseV1> DecideReturnShareAsync(Guid orderId, Guid claimId, DecidePurchaseReturnShareV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public static class PurchaseReturnShareStatesV1
{
    /// <summary>Nothing says it and nobody has written it: the advance of this order alone waits.</summary>
    public const string Unknown = "Unknown";
    public const string Waiting = "Waiting";
    public const string Approved = "Approved";

    /// <summary>The records say it now; a claim that still waits can only be refused.</summary>
    public const string Known = "Known";
}

public sealed record PurchaseReturnShareInvoiceViewV1(Guid InvoiceId, string DocumentNo, DateOnly InvoiceDate, string Quantity);

/// <summary><c>Changed</c>: the receipt's invoices or returns moved under the claim; it can only be refused and written again.</summary>
public sealed record PurchaseReturnShareItemV1(Guid ClaimId, string State, string InvoicedQuantity, string UninvoicedQuantity, string DispatchNo,
    IReadOnlyList<Guid> InvoiceIds, string Reason, DateTimeOffset RequestedAtUtc, string? DecisionReason, DateTimeOffset? DecidedAtUtc, bool Changed, bool CanApprove, bool CanRefuse);

/// <summary>A return somebody has to look at, with what its documents allow. <c>Invoices</c>: the finalised invoices of its receipt that can hold the invoiced part.</summary>
public sealed record PurchaseReturnShareReturnV1(Guid SupplierReturnId, Guid GoodsAcceptanceId, Guid LineId, int LineNo, Guid ProductId, Guid UnitId, string Quantity,
    DateTimeOffset ReturnedAtUtc, string State, string MaximumInvoiced, string MaximumUninvoiced, IReadOnlyList<PurchaseReturnShareInvoiceViewV1> Invoices, IReadOnlyList<PurchaseReturnShareItemV1> Claims);

public sealed record PurchaseReturnSharesViewV1(Guid OrderId, string OrderVersion, bool CanRequest, IReadOnlyList<PurchaseReturnShareReturnV1> Returns);

public sealed record PurchaseReturnShareResponseV1(Guid ClaimId, PurchaseReturnSharesViewV1 Order, bool IsReplay, string OriginalCorrelationId);

public static class PurchaseReturnShareWireV1
{
    public static RequestPurchaseReturnShareV1 ReadRequest(string json)
    {
        var request = Read<RequestPurchaseReturnShareV1>(json);
        _ = PurchaseJointClosureWireV1.Version(request.ExpectedVersion); Reason(request.Reason);
        if (request.SupplierReturnId == Guid.Empty || request.GoodsAcceptanceId == Guid.Empty || !Number(request.InvoicedQuantity) || !Number(request.UninvoicedQuantity)
            || request.DispatchNo is not { Length: <= 200 } || request.InvoiceIds is not { Count: <= 100 } || request.InvoiceIds.Contains(Guid.Empty))
            throw new JsonException("The return's parts are invalid.");
        return request;
    }

    public static DecidePurchaseReturnShareV1 ReadDecision(string json)
    {
        var request = Read<DecidePurchaseReturnShareV1>(json);
        if (!request.Approved || request.Reason is not null) Reason(request.Reason);
        return request;
    }

    private static bool Number(string? text) => text is { Length: > 0 and <= 29 } && text[0] != '.' && text[^1] != '.'
        && text.Count(character => character == '.') <= 1 && text.All(character => character is '.' or (>= '0' and <= '9'));

    private static void Reason(string? text)
    {
        try { _ = PurchaseReturnShares.RequireReason(text); }
        catch (ArgumentException exception) { throw new JsonException("Reason is required.", exception); }
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");
}
