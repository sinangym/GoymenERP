using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>SAT-D546: <c>Quantity</c> is in the return's own unit; <c>MeasuredKg</c> is required for a piece return that
/// entered stock (never a ratio of the received weight).</summary>
public sealed record RecordCustomerReturnSendBackV1(Guid SendBackId, string Quantity, string Reason, DateTimeOffset OccurredAtUtc,
    int? PieceCount = null, string? MeasuredKg = null);

public sealed record CancelCustomerReturnSendBackV1(string ExpectedVersion, string Reason);

public sealed record CustomerReturnSendBackViewV1(Guid SendBackId, Guid CustomerReturnId, string Quantity, string Unit,
    int? PieceCount, string? MeasuredKg, string Reason, string RecordedBy, DateTimeOffset OccurredAtUtc, string Status, string Version,
    string? CancelledBy, DateTimeOffset? CancelledAtUtc, string? CancellationReason);

/// <summary>Physical departure only: nothing here says anything about the customer's account or the credit note.</summary>
public sealed record CustomerReturnSendBackListViewV1(Guid CustomerReturnId, string ReturnStatus, string ReturnQuantity, string Unit,
    string SentBackQuantity, int? ReturnPieceCount, IReadOnlyList<CustomerReturnSendBackViewV1> Documents);

public sealed record CustomerReturnSendBackResponseV1(CustomerReturnSendBackViewV1 SendBack, bool IsReplay, string OriginalCorrelationId);

public static class LogisticsCustomerReturnSendBackCommandsV1
{
    public const string Record = "logistics.customer-return.send-back";
    public const string Cancel = "logistics.customer-return.send-back-cancel";
}

public sealed record CustomerReturnSendBackRecordV1(CustomerReturnSendBack Document, decimal? MeasuredKg, string CreateKeyHash,
    string CreateRequestHash, string CreateCorrelationId, string? CancelKeyHash, string? CancelRequestHash, string? CancelCorrelationId);

public interface ILogisticsCustomerReturnSendBackStoreV1
{
    Task<CustomerReturnSendBackRecordV1?> FindSendBackAsync(Guid sendBackId, CancellationToken cancellationToken = default);

    Task<CustomerReturnSendBackRecordV1?> FindSendBackByKeyAsync(string command, string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerReturnSendBackRecordV1>> ListSendBacksAsync(Guid customerReturnId,
        CancellationToken cancellationToken = default);

    Task AddSendBackAsync(LogisticsWriteEnvelope envelope, string requestHash, CustomerReturnSendBack document, decimal? measuredKg,
        CancellationToken cancellationToken = default);

    Task CancelSendBackAsync(LogisticsWriteEnvelope envelope, string requestHash, CustomerReturnSendBack document,
        CancellationToken cancellationToken = default);
}

public sealed record LogisticsCustomerReturnSendBackStockRequestV1(Guid CompanyId, Guid SendBackId, Guid CustomerReturnId,
    Guid InventoryMovementId, decimal QuantityKg, DateTimeOffset OccurredAtUtc, int? PieceCount);

/// <summary>Implemented by the same owned-transaction stock object as the approval.</summary>
public interface ILogisticsCustomerReturnSendBackStockV1
{
    Task SendBackAsync(LogisticsCustomerReturnSendBackStockRequestV1 request, LogisticsWriteEnvelope envelope,
        CancellationToken cancellationToken = default);

    Task CancelSendBackAsync(Guid sendBackId, DateTimeOffset occurredAtUtc, LogisticsWriteEnvelope envelope,
        CancellationToken cancellationToken = default);
}

public interface ILogisticsCustomerReturnSendBackServiceV1
{
    Task<CustomerReturnSendBackResponseV1> RecordAsync(Guid customerReturnId, RecordCustomerReturnSendBackV1 request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<CustomerReturnSendBackResponseV1> CancelAsync(Guid sendBackId, CancelCustomerReturnSendBackV1 request,
        LogisticsCommandMetadata metadata, CancellationToken cancellationToken = default);

    Task<CustomerReturnSendBackListViewV1> ListAsync(Guid customerReturnId, CancellationToken cancellationToken = default);
}
