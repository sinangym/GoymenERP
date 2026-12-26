using System.Text.Json;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Quantities;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed partial class LogisticsCustomerReturnStore : ILogisticsCustomerReturnSendBackStoreV1
{
    private const string SendBackEntityType = "Logistics.CustomerReturnSendBack";

    public async Task<CustomerReturnSendBackRecordV1?> FindSendBackAsync(Guid sendBackId, CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var row = await dbContext.CustomerReturnSendBacks.AsNoTracking()
            .SingleOrDefaultAsync(item => item.SendBackId == sendBackId, cancellationToken);
        return row is null ? null : Record(row);
    }

    public async Task<CustomerReturnSendBackRecordV1?> FindSendBackByKeyAsync(string command, string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var keyHash = LogisticsStore.IdempotencyKeyHash(idempotencyKey);
        var rows = dbContext.CustomerReturnSendBacks.AsNoTracking();
        var row = command == LogisticsCustomerReturnSendBackCommandsV1.Cancel
            ? await rows.SingleOrDefaultAsync(item => item.CancelKeyHash == keyHash, cancellationToken)
            : await rows.SingleOrDefaultAsync(item => item.CreateKeyHash == keyHash, cancellationToken);
        return row is null ? null : Record(row);
    }

    public async Task<IReadOnlyList<CustomerReturnSendBackRecordV1>> ListSendBacksAsync(Guid customerReturnId,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var rows = await dbContext.CustomerReturnSendBacks.AsNoTracking()
            .Where(item => item.CustomerReturnId == customerReturnId)
            .OrderBy(item => item.RecordedAtUtc).ThenBy(item => item.SendBackId)
            .ToListAsync(cancellationToken);
        return rows.Select(Record).ToArray();
    }

    public async Task AddSendBackAsync(LogisticsWriteEnvelope envelope, string requestHash, CustomerReturnSendBack document,
        decimal? measuredKg, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireCompany();
        RequireSerializable();
        if (document.CompanyId != companyId || document.Status != CustomerReturnSendBackStatus.Recorded || document.Version != 1
            || document.RecordedBy != envelope.ActorId.Trim())
            throw Refused(LogisticsStoreCodes.CompanyContextMismatch, "Geri gonderme belgesi aktif sirketin yeni kaydi degil.");
        dbContext.CustomerReturnSendBacks.Add(new()
        {
            CompanyId = companyId,
            SendBackId = document.Id,
            CustomerReturnId = document.CustomerReturnId,
            QuantityUnit = (int)document.Quantity.Unit,
            Quantity = RequireFits(document.Quantity.Value),
            PieceCount = document.PieceCount,
            MeasuredKg = measuredKg is { } kg ? RequireFits(kg) : null,
            Reason = document.Reason,
            RecordedBy = document.RecordedBy,
            OccurredAtUtc = document.OccurredAtUtc,
            RecordedAtUtc = document.RecordedAtUtc,
            InventoryMovementId = document.InventoryMovementId,
            Status = (int)document.Status,
            Version = document.Version,
            CreateKeyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey),
            CreateRequestHash = requestHash,
            CreateCorrelationId = envelope.CorrelationId.Trim(),
        });
        AuditSendBack(envelope, document, "logistics.customer-return.sent-back.v1", "SendBack", null,
            "Reddedilen iade mali musteriye geri gonderildi");
        await SaveAsync(cancellationToken);
    }

    public async Task CancelSendBackAsync(LogisticsWriteEnvelope envelope, string requestHash, CustomerReturnSendBack document,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        RequireEnvelope(envelope);
        RequireHash(requestHash);
        var companyId = RequireCompany();
        RequireSerializable();
        if (document.CompanyId != companyId || document.Status != CustomerReturnSendBackStatus.Cancelled || document.Version != 2
            || document.CancelledBy != envelope.ActorId.Trim())
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Geri gonderme iptali tamamlanmis bir gecis degil.");
        var row = await dbContext.CustomerReturnSendBacks.SingleOrDefaultAsync(item => item.SendBackId == document.Id, cancellationToken);
        if (row is null || row.Status != (int)CustomerReturnSendBackStatus.Recorded || row.Version != 1)
            throw Refused(LogisticsStoreCodes.ConcurrentChange, "Geri gonderme belgesi baska bir islemle degisti.");
        row.Status = (int)document.Status;
        row.Version = document.Version;
        row.CancelledBy = document.CancelledBy;
        row.CancelledAtUtc = document.CancelledAtUtc;
        row.CancellationReason = document.CancellationReason;
        row.CancelKeyHash = LogisticsStore.IdempotencyKeyHash(envelope.IdempotencyKey);
        row.CancelRequestHash = requestHash;
        row.CancelCorrelationId = envelope.CorrelationId.Trim();
        AuditSendBack(envelope, document, "logistics.customer-return.send-back-cancelled.v1", "CancelSendBack", 1,
            "Geri gonderme iptal edildi; mal yeniden reddedilen iade malidir");
        await SaveAsync(cancellationToken);
    }

    private static CustomerReturnSendBackRecordV1 Record(CustomerReturnSendBackRow row)
    {
        var unit = (QuantityUnit)row.QuantityUnit;
        var document = CustomerReturnSendBack.Restore(row.SendBackId, row.CompanyId, row.CustomerReturnId,
            Quantity.Positive(row.Quantity, unit), row.PieceCount, row.Reason, row.RecordedBy, row.OccurredAtUtc, row.RecordedAtUtc,
            row.InventoryMovementId);
        if (row.Status == (int)CustomerReturnSendBackStatus.Cancelled)
            document.Cancel(1, row.CancelledBy!, row.CancellationReason!, row.CancelledAtUtc!.Value);
        if ((int)document.Status != row.Status || document.Version != row.Version)
            throw new InvalidOperationException("Kalici geri gonderme satiri domain gecisiyle yeniden kurulamadi.");
        return new(document, row.MeasuredKg, row.CreateKeyHash, row.CreateRequestHash, row.CreateCorrelationId, row.CancelKeyHash,
            row.CancelRequestHash, row.CancelCorrelationId);
    }

    private void AuditSendBack(LogisticsWriteEnvelope envelope, CustomerReturnSendBack item, string eventType, string operation,
        long? beforeVersion, string reason) => auditEvents.Enqueue(new AuditEventDraft(
        item.CompanyId, eventType, SendBackEntityType, item.Id.ToString("D"), operation, beforeVersion, item.Version,
        AuditActorTypes.User, envelope.ActorId, envelope.PermissionCode, envelope.RoleCodes,
        beforeVersion is null ? "{}" : JsonSerializer.Serialize(new { status = CustomerReturnSendBackStatus.Recorded, version = beforeVersion }),
        JsonSerializer.Serialize(new { status = item.Status, version = item.Version, item.CustomerReturnId, item.Quantity.Value, item.PieceCount }),
        reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel,
        envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey));
}
