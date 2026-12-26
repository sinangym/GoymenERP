using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Domain.Orders;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public sealed record PurchaseOrderRevisionPriceRequestV1(Guid LineId, PurchaseOrderLinePriceRequest Price);

public sealed record PurchaseOrderRevisionCertificateRequestV1(Guid LineId, string CertificateRequest);
/// <summary>The new rate and the day it belongs to; both are named by the person, nothing is filled in.</summary>
public sealed record PurchaseOrderRevisionRateRequestV1(string Rate, DateOnly RateDate);

/// <summary>ALS-D9: what changes on an approved order and why; at least one change. <paramref name="CurrencyId"/> only for an order opened
/// without a currency; a foreign one comes with its <paramref name="ExchangeRate"/>.</summary>
public sealed record RequestPurchaseOrderRevisionV1(string ExpectedVersion, IReadOnlyList<PurchaseOrderRevisionPriceRequestV1> Prices, string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CurrencyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseOrderRevisionCertificateRequestV1>? Certificates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseOrderRevisionRateRequestV1? ExchangeRate = null);

public sealed record DecidePurchaseOrderRevisionV1(bool Approved, string? Reason);

public sealed record PurchaseOrderRevisionRecordV1(Guid RevisionId, PurchaseOrderRevisionPlan Plan, string Reason, string RequestedBy, DateTimeOffset RequestedAtUtc,
    bool? Approved, string? DecisionReason, string? DecidedBy, DateTimeOffset? DecidedAtUtc);

/// <param name="Parent">The order as it stands.</param>
/// <param name="InvoicedLineIds">The general lines a matched invoice prices, their technical slices included, and the invoiced lines of bound service documents.</param>
/// <param name="Revisions">Every proposal in the order it was made.</param>
public sealed record PurchaseOrderRevisionFactsV1(StoredPurchaseOrder Parent, IReadOnlySet<Guid> InvoicedLineIds, IReadOnlyList<PurchaseOrderRevisionRecordV1> Revisions);

public sealed record PurchaseOrderRevisionWriteV1(Guid RevisionId, bool IsReplay, string OriginalCorrelationId);

public interface IPurchaseOrderRevisionStoreV1
{
    Task<PurchaseOrderRevisionFactsV1?> ReadOrderRevisionsAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>The step this key already wrote; a different content or person under the same key is refused.</summary>
    Task<PurchaseOrderRevisionWriteV1?> FindOrderRevisionStepAsync(PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default);

    /// <summary>Records a proposal under the order's line locks; the order itself does not change.</summary>
    Task<PurchaseOrderRevisionWriteV1?> RequestOrderRevisionAsync(Guid orderId, long expectedVersion, Func<PurchaseOrderRevisionFactsV1, PurchaseOrderRevisionPlan> plan,
        string reason, PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);

    /// <summary>Approves or refuses the open proposal; an approval puts every value of it in force, or none, in the same save.
    /// <paramref name="guard"/> sees the order and the proposal before anything is written.</summary>
    Task<PurchaseOrderRevisionWriteV1?> DecideOrderRevisionAsync(Guid orderId, Guid revisionId, DecidePurchaseOrderRevisionV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<PurchaseOrder, PurchaseOrderRevisionPlan, CancellationToken, Task> guard, Func<CancellationToken, Task> requireStillAuthorized,
        CancellationToken cancellationToken = default);
}

public interface IPurchaseOrderRevisionServiceV1
{
    Task<PurchaseOrderRevisionsViewV1> GetOrderRevisionsAsync(Guid orderId, CancellationToken cancellationToken = default);
    Task<PurchaseOrderRevisionResponseV1> RequestOrderRevisionAsync(Guid orderId, RequestPurchaseOrderRevisionV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<PurchaseOrderRevisionResponseV1> DecideOrderRevisionAsync(Guid orderId, Guid revisionId, DecidePurchaseOrderRevisionV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public static class PurchaseOrderRevisionLineStatesV1
{
    public const string Open = "Open";
    /// <summary>A matched invoice already prices the line.</summary>
    public const string Invoiced = "Invoiced";
    /// <summary>The company decides expense lines one by one, by department or investment; a revision has no such steps yet.</summary>
    public const string NeedsLineApproval = "NeedsLineApproval";
}

/// <summary>Whether the order's exchange rate may be revised.</summary>
public static class PurchaseOrderRevisionRateStatesV1
{
    /// <summary>The order has no foreign currency.</summary>
    public const string NotApplicable = "NotApplicable";
    public const string Open = "Open";
    /// <summary>An invoice is matched to the order.</summary>
    public const string Invoiced = "Invoiced";
    /// <summary>The order has an expense line and the company decides those line by line: another rate would move their lira amounts past their approvers.</summary>
    public const string NeedsLineApproval = "NeedsLineApproval";
}

public sealed record PurchaseOrderRevisionRateValueV1(string Rate, DateOnly RateDate);
/// <summary><c>Previous</c> null: the order had no rate.</summary>
public sealed record PurchaseOrderRevisionRateChangeV1(PurchaseOrderRevisionRateValueV1? Previous, PurchaseOrderRevisionRateValueV1 Current);
public sealed record PurchaseOrderRevisionCertificateViewV1(Guid LineId, int LineNo, string Previous, string Current);

/// <summary><c>CertificateRequest</c> null: the line's certificate request is not revised (a service, or a cancelled order).
/// A line whose price may be revised, or the reason it may not. <c>Price</c> null while prices are withheld and while the line has none; <c>PricePending</c> says which.</summary>
public sealed record PurchaseOrderRevisableLineV1(Guid LineId, int LineNo, Guid ProductId, Guid UnitId, string Ordered, string Accepted, bool PricePending,
    PurchaseOrderLinePriceView? Price, string State, string? CertificateRequest);

public sealed record PurchaseOrderRevisionPriceViewV1(Guid LineId, int LineNo, bool WasPending, PurchaseOrderLinePriceView? PreviousPrice, PurchaseOrderLinePriceView? Price);

/// <summary><c>Changed</c>: the order moved under the proposal; it can only be refused and made again.</summary>
public sealed record PurchaseOrderRevisionItemV1(Guid RevisionId, int? RevisionNo, string State, string? CurrencyCode, IReadOnlyList<PurchaseOrderRevisionPriceViewV1> Prices,
    IReadOnlyList<PurchaseOrderRevisionCertificateViewV1> Certificates, PurchaseOrderRevisionRateChangeV1? ExchangeRate,
    string Reason, DateTimeOffset RequestedAtUtc, string? DecisionReason, DateTimeOffset? DecidedAtUtc, bool Changed, bool CanApprove, bool CanRefuse);

/// <summary><c>RevisionNo</c>: the one in force. A waiting proposal carries the number it would get.</summary>
public sealed record PurchaseOrderRevisionsViewV1(Guid OrderId, string OrderVersion, int RevisionNo, string PriceDisclosure, PurchaseOrderCurrencyView? Currency,
    PurchaseOrderRevisionRateValueV1? ExchangeRate, string RateState, bool CanRequest, IReadOnlyList<PurchaseOrderRevisableLineV1> Lines, IReadOnlyList<PurchaseOrderRevisionItemV1> Revisions);

public sealed record PurchaseOrderRevisionResponseV1(Guid RevisionId, PurchaseOrderRevisionsViewV1 Order, bool IsReplay, string OriginalCorrelationId);

public static class PurchaseOrderRevisionWireV1
{
    public static RequestPurchaseOrderRevisionV1 ReadRequest(string json)
    {
        var request = Read<RequestPurchaseOrderRevisionV1>(json);
        _ = PurchaseJointClosureWireV1.Version(request.ExpectedVersion); Reason(request.Reason);
        if (request.CurrencyId == Guid.Empty || request.Prices is not { Count: <= 100 }
                || request.Prices.Count == 0 && request.Certificates is null && request.ExchangeRate is null || request.CurrencyId is not null && request.Prices.Count == 0
                || request.Certificates is not null && (request.Certificates.Count is 0 or > 100 || request.Certificates.Any(item => item is null || item.LineId == Guid.Empty
                    || !MaterialCertificateRequestsV1.IsKnown(item.CertificateRequest)) || request.Certificates.Select(item => item.LineId).Distinct().Count() != request.Certificates.Count)
                || request.ExchangeRate is { } rate && (!Number(rate.Rate) || rate.RateDate == default) || request.Prices.Any(item => item is null || item.LineId == Guid.Empty || item.Price is null
                || !Number(item.Price.UnitPrice) || !Optional(item.Price.DiscountPercent) || !Optional(item.Price.DiscountAmount) || !Optional(item.Price.DeferralPercent)
                || !Optional(item.Price.DeferralAmount)) || request.Prices.Select(item => item.LineId).Distinct().Count() != request.Prices.Count)
            throw new JsonException("The revision's changes are invalid.");
        return request;
    }

    public static DecidePurchaseOrderRevisionV1 ReadDecision(string json)
    {
        var request = Read<DecidePurchaseOrderRevisionV1>(json);
        if (!request.Approved || request.Reason is not null) Reason(request.Reason);
        return request;
    }

    private static bool Optional(string? text) => text is null || Number(text);
    private static bool Number(string? text) => text is { Length: > 0 and <= 64 } && text[0] != '.' && text[^1] != '.'
        && text.Count(character => character == '.') <= 1 && text.All(character => character is '.' or (>= '0' and <= '9'));

    private static void Reason(string? text)
    {
        try { _ = PurchaseOrder.RequireRevisionReason(text); }
        catch (ArgumentException exception) { throw new JsonException("Reason is required.", exception); }
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");
}
