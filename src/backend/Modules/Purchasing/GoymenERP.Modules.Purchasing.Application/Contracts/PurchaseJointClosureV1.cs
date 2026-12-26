using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

public enum PurchaseUnreturnedMaterialOutcomeV1 { None = 1, Found = 2, Unavailable = 3 }
public enum PurchaseUnreturnedMaterialPlaceV1 { AtSubcontractor = 1, OnTheWayOut = 2, OnTheWayBack = 3 }

/// <summary>One label that has not come back; <paramref name="QuantityKg"/> null when its weight is not known. <paramref name="SharedWithOtherSource"/>:
/// the label also holds goods of another purchase.</summary>
public sealed record PurchaseUnreturnedMaterialV1(Guid SubcontractorPartyId, Guid TransferId, PurchaseUnreturnedMaterialPlaceV1 Place, Guid LabelId,
    string LabelCode, Guid ProductId, string? QuantityKg, bool SharedWithOtherSource = false);

public sealed record PurchaseUnreturnedMaterialAnswerV1(PurchaseUnreturnedMaterialOutcomeV1 Outcome, Guid ServiceOrderId,
    IReadOnlyList<PurchaseUnreturnedMaterialV1>? Items);

/// <summary>
/// ALS-D167: the goods of a service order that are still at the subcontractor or on the way. Inventory owns the balance (URT-D126); the host
/// translates its answer. Inside a closure the answer is read on the closing <paramref name="transaction"/>, so nothing can move in between.
/// </summary>
public interface IPurchaseUnreturnedMaterialReadPortV1
{
    Task<PurchaseUnreturnedMaterialAnswerV1> ReadAsync(Guid companyId, Guid serviceOrderId, IDbTransaction? transaction, CancellationToken cancellationToken = default);
}

/// <summary>The version of a service document the person saw while picking.</summary>
public sealed record PurchaseJointClosureServiceVersionV1(Guid ServiceOrderId, string ExpectedVersion);

public sealed record RequestPurchaseJointClosureV1(string ExpectedVersion, Guid? GoodsLineId, IReadOnlyList<PurchaseJointClosureServiceVersionV1> ServiceOrders,
    IReadOnlyList<Guid> ServiceLineIds, bool NoLinkedLine, string Reason);

public sealed record DecidePurchaseJointClosureV1(bool Approved, string? Reason);

public sealed record PurchaseJointClosureRecordV1(Guid ClosureId, PurchaseJointClosurePlan Plan, string Reason, string RequestedBy, DateTimeOffset RequestedAtUtc,
    bool? Approved, string? DecisionReason, string? DecidedBy, DateTimeOffset? DecidedAtUtc);

public sealed record PurchaseJointClosureFactsV1(StoredPurchaseOrder Parent, IReadOnlyList<PurchaseServiceOrderState> Services,
    IReadOnlyList<PurchaseJointClosureRecordV1> Closures);

public sealed record PurchaseJointClosureWriteV1(Guid ClosureId, bool IsReplay, string OriginalCorrelationId);

public interface IPurchaseJointClosureStoreV1
{
    Task<PurchaseJointClosureFactsV1?> ReadJointClosureAsync(Guid orderId, CancellationToken cancellationToken = default);

    /// <summary>The step this key already wrote; a different content or person under the same key is refused.</summary>
    Task<PurchaseJointClosureWriteV1?> FindJointClosureStepAsync(PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default);

    /// <summary>Records a proposal under the order's line locks. <paramref name="guard"/> runs on the open transaction before anything is written.</summary>
    Task<PurchaseJointClosureWriteV1?> RequestJointClosureAsync(Guid orderId, RequestPurchaseJointClosureV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<PurchaseJointClosurePlan, IDbTransaction, CancellationToken, Task> guard,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);

    /// <summary>Approves or refuses the open proposal; an approval closes every line of it, or none, in the same save.</summary>
    Task<PurchaseJointClosureWriteV1?> DecideJointClosureAsync(Guid orderId, Guid closureId, DecidePurchaseJointClosureV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<PurchaseJointClosurePlan, IDbTransaction, CancellationToken, Task> guard,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default);
}

public interface IPurchaseJointClosureServiceV1
{
    Task<PurchaseJointClosureViewV1> GetJointClosureAsync(Guid orderId, CancellationToken cancellationToken = default);
    Task<PurchaseJointClosureResponseV1> RequestJointClosureAsync(Guid orderId, RequestPurchaseJointClosureV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
    Task<PurchaseJointClosureResponseV1> DecideJointClosureAsync(Guid orderId, Guid closureId, DecidePurchaseJointClosureV1 request, PurchasingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>An open line with what came and what is left. <c>UnitCode</c> null: the order's own line, whose unit has only its identity here.</summary>
public sealed record PurchaseJointClosureOpenLineV1(Guid? ServiceOrderId, string? DocumentNumber, Guid LineId, int? LineNo, string? Name, Guid UnitId, string? UnitCode,
    string Ordered, string Accepted, string Remaining, bool CanSelect);

public sealed record PurchaseJointClosureServiceOrderV1(Guid ServiceOrderId, string DocumentNumber, string Version, string MaterialState,
    IReadOnlyList<PurchaseUnreturnedMaterialViewV1> Materials);

public sealed record PurchaseUnreturnedMaterialViewV1(Guid SubcontractorPartyId, Guid TransferId, string Place, string LabelCode, string? QuantityKg,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool SharedWithOtherSource = false);

public sealed record PurchaseJointClosureClosingLineV1(Guid? ServiceOrderId, string? DocumentNumber, Guid LineId, int? LineNo, string? Name, Guid UnitId, string? UnitCode,
    string Ordered, string Accepted, string Closing);

public sealed record PurchaseJointClosureItemV1(Guid ClosureId, string State, PurchaseJointClosureClosingLineV1? Goods,
    IReadOnlyList<PurchaseJointClosureClosingLineV1> Services, bool NoLinkedLine, string Reason, DateTimeOffset RequestedAtUtc, string? DecisionReason,
    DateTimeOffset? DecidedAtUtc, bool BalanceChanged, bool CanApprove, bool CanRefuse);

/// <summary><c>IsJoint</c> false: no service document is bound to the order, so its lines are closed one by one as before.</summary>
public sealed record PurchaseJointClosureViewV1(Guid OrderId, string OrderVersion, bool IsJoint, bool CanRequest, bool IsSuggested,
    IReadOnlyList<PurchaseJointClosureOpenLineV1> Goods, IReadOnlyList<PurchaseJointClosureOpenLineV1> Services,
    IReadOnlyList<PurchaseJointClosureServiceOrderV1> ServiceOrders, IReadOnlyList<PurchaseJointClosureItemV1> Closures);

public sealed record PurchaseJointClosureResponseV1(Guid ClosureId, PurchaseJointClosureViewV1 Order,
    bool IsReplay, string OriginalCorrelationId);

public static class PurchaseJointClosureWireV1
{
    public static RequestPurchaseJointClosureV1 ReadRequest(string json)
    {
        var request = Read<RequestPurchaseJointClosureV1>(json);
        _ = Version(request.ExpectedVersion); Reason(request.Reason);
        if (request.GoodsLineId == Guid.Empty || request.ServiceLineIds is not { Count: <= 100 } || request.ServiceOrders is not { Count: <= 100 }
            || request.ServiceLineIds.Any(id => id == Guid.Empty) || request.ServiceLineIds.Distinct().Count() != request.ServiceLineIds.Count
            || request.ServiceOrders.Any(item => item is null || item.ServiceOrderId == Guid.Empty)
            || request.ServiceOrders.Select(item => item.ServiceOrderId).Distinct().Count() != request.ServiceOrders.Count)
            throw new JsonException("Closure lines are invalid.");
        foreach (var item in request.ServiceOrders) _ = Version(item.ExpectedVersion);
        return request;
    }

    public static DecidePurchaseJointClosureV1 ReadDecision(string json)
    {
        var request = Read<DecidePurchaseJointClosureV1>(json);
        if (!request.Approved || request.Reason is not null) Reason(request.Reason);
        return request;
    }

    public static long Version(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0
        && text == value.ToString(CultureInfo.InvariantCulture) ? value : throw new JsonException("Version is required.");

    private static void Reason(string? text)
    {
        try { _ = PurchaseJointClosure.RequireReason(text); }
        catch (ArgumentException exception) { throw new JsonException("Reason is required.", exception); }
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");
}
