using System.Text.Json;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Modules.Sales.Application.Contracts;

// AG-109 — Satış tarafında kimlikli ve sürümlü sevk talebi (DEC-SAL-003, K-04 of 19 Dec 2026). Sales asks for the delivery of a share
// of an approved product line (quantity, requested date, optional address); the request keeps its id, every change appends a
// revision, only the last counts; the line's requests never exceed the line (the same quantity is never requested twice); the
// request never moves stock (physical stock leaves only with the definite shipment). Planning reads the open requests through
// ISalesShipmentRequestReadPortV1 (Logistics consumes it to turn a request into a loading instruction).
//
// ASSUMPTION-AG109-1 (reversible, NEEDS-SINAN for a separate name): written under the existing
// `sales.orders.delivery-schedule.write` (DEC-SAL-003: the line delivery is planlama/sevkiyat's), read under `sales.drafts.read`.

public static class SalesShipmentRequestCommands
{
    public const string RequestV1 = "sales.shipment-request.request.v1";
    public const string ReviseV1 = "sales.shipment-request.revise.v1";
    public const string WithdrawRemainderV1 = "sales.shipment-request.withdraw-remainder.v1";

    public static bool IsShipmentRequestCommand(string? name) => name is RequestV1 or ReviseV1 or WithdrawRemainderV1;
}

public static class SalesShipmentRequestApiV1
{
    public const string LineRequestsPath = "/api/v1/sales/drafts/{id}/lines/{lineId}/shipment-requests";
    public const string RequestRevisionsPath = "/api/v1/sales/drafts/{id}/lines/{lineId}/shipment-requests/{requestId}/revisions";
    public const string RequestWithdrawalPath = "/api/v1/sales/drafts/{id}/lines/{lineId}/shipment-requests/{requestId}/remainder-withdrawal";
    public const string OrderRequestsPath = "/api/v1/sales/drafts/{id}/shipment-requests";

    public const int CommandStatus = 200;
}

public static class SalesShipmentRequestProblemCodesV1
{
    /// <summary>422 (recorded under the key): the line's requests would exceed the line's quantity.</summary>
    public const string ExceedsLine = SalesRuleCodes.ShipmentRequestExceedsLine;

    public const string QuantityInvalid = SalesRuleCodes.ShipmentRequestQuantityInvalid;

    /// <summary>422 (R6): the line's requests would exceed its determined product quantity; revise the determination first.</summary>
    public const string AboveDetermination = SalesRuleCodes.ShipmentRequestAboveDetermination;

    public const string AddressTooLong = SalesRuleCodes.ShipmentRequestAddressTooLong;

    public const string Unchanged = SalesRuleCodes.ContractAllocationUnchanged;
}

/// <summary>A new request on a line: the line ledger's expected version ("0" before the first request), quantity, date, address.</summary>
public sealed record CreateSalesShipmentRequestRequest(string ExpectedVersion, string Quantity, DateOnly RequestedDate,
    string? DeliveryAddress = null);

/// <summary>A new revision of a request: the line ledger's expected version, the new total quantity, date, address and a reason.</summary>
public sealed record ReviseSalesShipmentRequestRequest(string ExpectedVersion, string Quantity, DateOnly RequestedDate,
    string? DeliveryAddress = null, string? Reason = null);

/// <summary>Withdraw the not-yet-shipped remainder: the line ledger's expected version and a required reason.</summary>
public sealed record WithdrawSalesShipmentRequestRemainderRequest(string ExpectedVersion, string Reason);

public sealed record SalesShipmentRequestRevisionView(int Revision, string Quantity, string Delta, DateOnly RequestedDate,
    string? DeliveryAddress, string Change, string RecordedBy, DateTimeOffset RecordedAtUtc, string? Reason);

/// <summary>One request with the shipped quantity linked to it (S29 recorded link) and its open part.</summary>
public sealed record SalesShipmentRequestView(Guid RequestId, int Revision, string Quantity, string ShippedQuantity,
    string OpenQuantity, DateOnly RequestedDate, string? DeliveryAddress, IReadOnlyList<SalesShipmentRequestRevisionView> Revisions);

/// <summary>
/// One order line's requests. <see cref="ShippedKnown"/> false: the delivery owner did not answer, so shipped is shown as 0 and the
/// open quantities are upper bounds (never a guess presented as fact; the screen says so).
/// </summary>
/// <para>
/// <see cref="HasUnlinkedLegacyShipment"/>: true only while part of the line's shipment
/// was recorded before the request link existed (neither linked to a request nor declared independent); that part serves no request
/// and the screen says so in a note. A shipment explicitly declared independent leaves it false.
/// </para>
public sealed record SalesLineShipmentRequestsView(Guid OrderId, Guid OrderLineId, Guid UnitId, string LineQuantity,
    string RequestedQuantity, string OpenRequestedQuantity, string AvailableToRequest, bool ShippedKnown, string Version,
    IReadOnlyList<SalesShipmentRequestView> Requests, bool HasUnlinkedLegacyShipment = false);

/// <summary>
/// AG-110 Option 3: whether one active line takes new requests now — <c>None</c>, <c>NotOpen</c>, <c>LineRevisionPending</c> (this
/// line changed in the pending revision) or <c>CommonTermsRevisionPending</c> (a common term changed: every line waits).
/// </summary>
public sealed record SalesShipmentRequestLineHoldView(Guid OrderLineId, string Hold);

public sealed record SalesOrderShipmentRequestsResponse(Guid OrderId, IReadOnlyList<SalesLineShipmentRequestsView> Lines,
    IReadOnlyList<SalesShipmentRequestLineHoldView> Holds,
    // AG-049: every active line's four buckets, in the line's unit (lines of different units are never summed).
    IReadOnlyList<SalesOrderLineQuantityBucketsV1>? QuantityBuckets = null);

/// <summary>AG-049: one order line's four buckets (see <see cref="SalesQuantityBucketsV1"/>).</summary>
public sealed record SalesOrderLineQuantityBucketsV1(Guid OrderLineId, Guid UnitId, SalesQuantityBucketsV1 Buckets);

public sealed record SalesShipmentRequestCommandResult(SalesLineShipmentRequestsView Line, bool IsReplay, string OriginalCorrelationId);

public static class SalesShipmentRequestJson
{
    public static CreateSalesShipmentRequestRequest ReadCreate(string json)
    {
        var request = JsonSerializer.Deserialize<CreateSalesShipmentRequestRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion, allowZero: true);
        RequireQuantity(request.Quantity);
        RequireAddress(request.DeliveryAddress);
        return request;
    }

    public static ReviseSalesShipmentRequestRequest ReadRevise(string json)
    {
        var request = JsonSerializer.Deserialize<ReviseSalesShipmentRequestRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion, allowZero: false);
        RequireQuantity(request.Quantity);
        RequireAddress(request.DeliveryAddress);
        if (request.Reason?.Length > SalesShipmentRequestLedger.MaximumReasonLength)
        {
            throw new JsonException("Invalid reason.");
        }

        return request;
    }

    public static WithdrawSalesShipmentRequestRemainderRequest ReadWithdraw(string json)
    {
        var request = JsonSerializer.Deserialize<WithdrawSalesShipmentRequestRemainderRequest>(json, SalesDraftJson.Options)
            ?? throw new JsonException("Request body is required.");
        RequireVersion(request.ExpectedVersion, allowZero: false);
        if (request.Reason is null || request.Reason.Length > SalesShipmentRequestLedger.MaximumReasonLength)
        {
            throw new JsonException("Invalid reason.");
        }

        return request;
    }

    public static long ParseVersion(string text) =>
        long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value)
        && value >= 0
            ? value
            : throw new JsonException("Invalid expected version.");

    private static void RequireVersion(string? text, bool allowZero)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 19
            || !System.Text.RegularExpressions.Regex.IsMatch(text, allowZero ? "\\A(0|[1-9][0-9]*)\\z" : "\\A[1-9][0-9]*\\z"))
        {
            throw new JsonException("Invalid expected version.");
        }
    }

    private static void RequireQuantity(string? text)
    {
        if (text is null)
        {
            throw new JsonException("Invalid quantity.");
        }

        _ = SalesContractJson.ParseDecimal(text, positive: true);
    }

    private static void RequireAddress(string? text)
    {
        if (text?.Length > SalesShipmentRequestLedger.MaximumAddressLength * 2)
        {
            throw new JsonException("Invalid address.");
        }
    }
}

public sealed record SalesShipmentRequestStoreResult(SalesShipmentRequestLedger Ledger, SalesDraftWriteOutcome Outcome,
    string OriginalCorrelationId);

public sealed record SalesShipmentRequestReplay(SalesShipmentRequestLedger? Ledger, SalesDraftTerminalRefusal? Refusal,
    string OriginalCorrelationId);

/// <summary>
/// The shipment request half of the Sales store (ADR-011 §2–§8): one save writes the line ledger (its requested total and version),
/// the appended revisions, the attempt and the audit event. The ledger version is the optimistic token (two concurrent requests of
/// one line never both commit). Nothing of another module is written.
/// </summary>
public interface ISalesShipmentRequestStore
{
    Task<SalesShipmentRequestReplay?> FindShipmentRequestReplayAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, CancellationToken cancellationToken = default);

    /// <summary>
    /// One command on the line's ledger (created empty at version 0 when the line has none): <paramref name="mutate"/> is the
    /// domain's change; a refusal writes nothing.
    /// </summary>
    /// <remarks>R11 (finding 2): <paramref name="orderFence"/> is the order version the hold was read at; the same save carries
    /// it as the order row's concurrency condition, so a revision opened or approved meanwhile refuses the request. (R12: it does
    /// not by itself refuse an approval that read the order earlier — see <see cref="SalesOrderVersionFence"/>.)</remarks>
    Task<SalesShipmentRequestStoreResult> ChangeShipmentRequestsAsync(SalesDraftWriteEnvelope envelope, string requestHash,
        string commandName, Guid orderId, Guid orderLineId, Guid unitId, Action<SalesShipmentRequestLedger, DateTimeOffset> mutate,
        SalesDraftStateAudit audit, SalesOrderVersionFence orderFence, CancellationToken cancellationToken = default,
        SalesDeterminationFence? determinationFence = null, SalesShippedFence? shippedFence = null);

    Task RecordShipmentRequestRefusalAsync(SalesDraftWriteEnvelope envelope, string requestHash, string commandName, Guid orderLineId,
        SalesDraftTerminalRefusal refusal, CancellationToken cancellationToken = default);

    Task<SalesShipmentRequestLedger?> FindShipmentRequestsAsync(Guid orderLineId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SalesShipmentRequestLedger>> ListOrderShipmentRequestsAsync(Guid orderId,
        CancellationToken cancellationToken = default);
}

public interface ISalesShipmentRequestService
{
    Task<SalesShipmentRequestCommandResult> RequestAsync(Guid orderId, Guid orderLineId, CreateSalesShipmentRequestRequest request,
        SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesShipmentRequestCommandResult> ReviseAsync(Guid orderId, Guid orderLineId, Guid requestId,
        ReviseSalesShipmentRequestRequest request, SalesCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<SalesShipmentRequestCommandResult> WithdrawRemainderAsync(Guid orderId, Guid orderLineId, Guid requestId,
        WithdrawSalesShipmentRequestRemainderRequest request, SalesCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<SalesOrderShipmentRequestsResponse> GetOrderRequestsAsync(Guid orderId, CancellationToken cancellationToken = default);
}

/// <summary>
/// AG-109: the Sales-owned read port planning (Logistics) consumes to turn a request into a loading instruction — the open
/// shipment requests of one order, per line, in the caller's server-resolved company. It carries NO authority (the consumer measures
/// its own name), creates nothing, and reports requested totals (the consumer subtracts what IT shipped; Sales never reads
/// Logistics tables). An unknown order answers an empty list.
/// </summary>
public interface ISalesShipmentRequestReadPortV1
{
    Task<IReadOnlyList<SalesShipmentRequestPortItemV1>> ReadOrderShipmentRequestsAsync(Guid orderId,
        CancellationToken cancellationToken = default);
}

/// <summary>One request's last revision as the port publishes it (quantity in the line's order unit, exact).</summary>
public sealed record SalesShipmentRequestPortItemV1(Guid CompanyId, Guid OrderId, Guid OrderLineId, Guid RequestId, int Revision,
    Guid UnitId, decimal Quantity, DateOnly RequestedDate, string? DeliveryAddress, DateTimeOffset FirstRecordedAtUtc);

/// <summary>
/// R11 (finding 2, no schema): the version of the order a request or a bağlantı allocation read the line's hold at. The store
/// re-reads the order row in the same save, refuses when its version moved, and marks the row modified without changing a value,
/// so the save's UPDATE carries the order's existing <c>Version</c> and <c>RowVersion</c> tokens: a revision opened or approved
/// after the read refuses the request. R12 correction: an approval does NOT necessarily refuse in turn — it re-reads the order row
/// tracked in its own store call and adopts the new RowVersion, and its C5 re-check is not repeated in that transaction. A
/// changed line is still protected by HoldOf and the business Version; the approval-side window is a separate K3 candidate.
/// </summary>
public sealed record SalesOrderVersionFence(Guid OrderId, long ExpectedVersion);

/// <summary>
/// S16: the line's product determination (its last bağlantı allocation revision; null = never bound) a
/// shipment request was decided on. The store re-reads it under the sales order line lock in the same transaction and refuses
/// (409 concurrent change) when a bind, revision, withdrawal or release moved it in between.
/// </summary>
public sealed record SalesDeterminationFence(Guid OrderLineId, decimal? Determination);

/// <summary>
/// S16: the version of a line's shipment request ledger (null = the line had none) a bağlantı allocation change was decided on;
/// re-read under the sales order line lock, a moved ledger refuses the change (409 concurrent change).
/// </summary>
public sealed record SalesShipmentRequestLedgerFence(Guid OrderLineId, long? LedgerVersion);

/// <summary>
/// S29 rule (e): the line's shipped total the service read (<see cref="Expected"/>, line unit) and how to read it again. The store
/// reads it again AFTER it holds the sales order line lock; a different (or unknown) total is the store's concurrent change, so a
/// request never records a stale ShippedBefore against a shipment that took the same lock (the lock on Logistics' definite shipment
/// is the Logistics owner's change, reported separately).
/// </summary>
public sealed record SalesShippedFence(decimal Expected, Func<CancellationToken, Task<decimal?>> ReadAgainAsync);
