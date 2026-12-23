using System.Text.Json.Serialization;
namespace GoymenERP.Modules.Inventory.Application;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PlanInventoryTransferLineV2([property: JsonRequired] Guid LineId, [property: JsonRequired] Guid LabelId,
    [property: JsonRequired] string ExpectedLabelVersion, [property: JsonRequired] string PlannedQuantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PlanInventoryTransferV2([property: JsonRequired] Guid TransferId, [property: JsonRequired] Guid SourceLocationId,
    [property: JsonRequired] string SourceCustodianKind, [property: JsonRequired] Guid SourceCustodianId,
    [property: JsonRequired] Guid DestinationLocationId, [property: JsonRequired] string DestinationCustodianKind,
    [property: JsonRequired] Guid DestinationCustodianId, [property: JsonRequired] DateTimeOffset PlannedAtUtc,
    [property: JsonRequired] IReadOnlyList<PlanInventoryTransferLineV2> Lines);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InventoryTransferBaseBucketInputV2([property: JsonRequired] int Sequence, [property: JsonRequired] string ReceivedQuantity);
public sealed record InventoryTransferBaseBucketViewV2(int Sequence, string Block, string DispatchedQuantity, string AcceptedQuantity, string RemainingTransitQuantity);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AcceptInventoryTransferLineV2([property: JsonRequired] string ExpectedTransferVersion,
    [property: JsonRequired] DateTimeOffset AcceptedAtUtc, [property: JsonRequired] InventoryTransferDocumentReferenceV1 IncomingDocument,
    [property: JsonRequired] string ExpectedIncomingDocumentVersion, [property: JsonRequired] string ReceivedQuantity,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryTransferBaseBucketInputV2>? Buckets = null);
public sealed record InventoryTransferLineViewV2(Guid LineId, Guid LabelId, string ExpectedLabelVersion, Guid UnitId,
    Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string PlannedQuantity, string? DispatchedQuantity,
    string AcceptedQuantity, string? RemainingTransitQuantity, string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryTransferBaseBucketViewV2>? Buckets = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<InventoryTransferAcceptanceViewV2>? Acceptances = null);
public sealed record InventoryTransferViewV2(Guid TransferId, Guid CompanyId, string Version, string Status,
    Guid SourceLocationId, string SourceCustodianKind, Guid SourceCustodianId, Guid DestinationLocationId,
    string DestinationCustodianKind, Guid DestinationCustodianId, DateTimeOffset PlannedAtUtc, DateTimeOffset? DispatchedAtUtc,
    IReadOnlyList<InventoryTransferLineViewV2> Lines);
public sealed record InventoryTransferResultV2(InventoryTransferViewV2 Transfer, bool IsReplay, string OriginalCorrelationId);
public interface IInventoryTransferReaderV2
{
    Task<InventoryTransferViewV2?> ReadBaseAsync(Guid transferId, CancellationToken token = default);
}
public interface IInventoryTransferWriterV2 : IInventoryTransferReaderV2
{
    Task<InventoryTransferResultV2?> ReplayBasePlanAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2> PlanBaseAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2?> ReplayBaseDispatchAsync(Guid id, DispatchInventoryTransferV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2> DispatchBaseAsync(Guid id, DispatchInventoryTransferV1 request, InventoryTransferOutgoingDocumentOwnerSnapshotV1 proof,
        GoymenERP.Modules.Inventory.Domain.Transfers.InventoryTransferSourceScaleSetting setting, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default,
        InventoryTransferOutsideDispatchV1? outside = null);
    Task<InventoryTransferResultV2?> RecordBaseDispatchRefusalAsync(Guid id, DispatchInventoryTransferV1 request, InventoryTransferException refusal, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2?> ReplayBaseCancelDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2?> RecordBaseCancelClosureAsync(Guid id, CancelInventoryTransferDispatchV1 request, GoymenERP.Modules.Inventory.Domain.Transfers.InventoryTransferCancelClosureBasis basis, DateTimeOffset closedAtUtc, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2> CancelBaseDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 request, long? logisticsConfirmationVersion, long? eDispatchConfirmationVersion, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferReverseResultV2?> ReplayBaseReverseAsync(Guid originalId, ReverseInventoryTransferV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferReverseResultV2> ReverseBaseAsync(Guid originalId, ReverseInventoryTransferV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2?> ReplayBaseAcceptAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
    Task<InventoryTransferResultV2> AcceptBaseAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default);
}
public interface IInventoryTransferCommandV2
{
    Task<InventoryTransferViewV2> GetBaseAsync(Guid id, CancellationToken token = default);
    Task<InventoryTransferResultV2> PlanBaseAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata, CancellationToken token = default);
    Task<InventoryTransferResultV2> DispatchBaseAsync(Guid id, DispatchInventoryTransferV1 request, InventoryCommandMetadata metadata, CancellationToken token = default);
    Task<InventoryTransferResultV2> CancelBaseDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 request, InventoryCommandMetadata metadata, CancellationToken token = default);
    Task<InventoryTransferReverseResultV2> ReverseBaseAsync(Guid originalId, ReverseInventoryTransferV2 request, InventoryCommandMetadata metadata, CancellationToken token = default);
    Task<InventoryTransferResultV2> AcceptBaseAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request, InventoryCommandMetadata metadata, CancellationToken token = default);
}
