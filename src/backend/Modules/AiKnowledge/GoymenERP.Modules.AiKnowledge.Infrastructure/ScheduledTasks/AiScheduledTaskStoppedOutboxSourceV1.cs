using System.Buffers.Binary;
using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;

/// <summary>The existing immutable task event is the outbox record. Reuses Accounting's committed-rowversion horizon;
/// an uncommitted earlier stop cannot be skipped when a later stop commits. No new queue or independent scheduler.</summary>
public sealed class AiScheduledTaskStoppedOutboxSourceV1(AiKnowledgeDbContext database, ICompanyContext company)
    : IWorkOutboxEventSourceV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public async Task<IReadOnlyList<WorkOutboxEventV1>> ReadAfterAsync(string? afterPosition, int maxCount, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!company.IsResolved || company.CompanyId == Guid.Empty || maxCount < 1) return [];
        var companyId = company.CompanyId;
        var after = afterPosition is null ? 0UL : afterPosition.Length == 20
            && ulong.TryParse(afterPosition, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed.ToString("D20", CultureInfo.InvariantCulture) == afterPosition
                ? parsed : throw new InvalidOperationException("Scheduled-task outbox cursor is invalid.");
        if (!database.Database.IsSqlServer() || System.Transactions.Transaction.Current is not null)
            throw new InvalidOperationException("Scheduled-task outbox requires its native SQL owner without an ambient transaction.");
        var borrowed = database.Database.CurrentTransaction;
        if (borrowed is not null && borrowed.GetDbTransaction().IsolationLevel != IsolationLevel.ReadCommitted)
            throw new InvalidOperationException("Scheduled-task outbox requires READ COMMITTED.");
        await using var owned = borrowed is null ? await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, token) : null;
        var horizons = await database.Database.SqlQueryRaw<byte[]>("SELECT MIN_ACTIVE_ROWVERSION() AS [Value]").ToListAsync(token);
        var horizon = horizons.Count == 1 && horizons[0] is { Length: sizeof(ulong) } bytes
            ? BinaryPrimitives.ReadUInt64BigEndian(bytes) : throw new InvalidOperationException("Scheduled-task commit horizon is unavailable.");
        Fence();
        var events = await database.ScheduledTaskEvents.AsNoTracking().Where(row => row.CompanyId == companyId
            && row.Kind == "stopped-authority" && row.OutboxPosition > after && row.OutboxPosition < horizon)
            .OrderBy(row => row.OutboxPosition).Take(maxCount).ToArrayAsync(token);
        Fence();
        var ids = events.Select(row => row.TaskId).Distinct().ToArray();
        var tasks = await database.ScheduledTasks.AsNoTracking().Where(row => row.CompanyId == companyId && ids.Contains(row.TaskId)).ToArrayAsync(token);
        Fence();
        var owners = tasks.ToDictionary(row => row.TaskId);
        var result = events.Select(row => ToEvent(row, owners.GetValueOrDefault(row.TaskId))).ToArray();
        if (owned is not null) await owned.CommitAsync(token);
        Fence();
        return result;
        void Fence()
        { token.ThrowIfCancellationRequested(); if (!company.IsResolved || company.CompanyId != companyId) throw new InvalidOperationException("Scheduled-task outbox company changed."); }
    }

    internal static WorkOutboxEventV1 ToEvent(AiScheduledTaskEventRow row, AiScheduledTaskRow? owner)
    {
        if (row.CompanyId == Guid.Empty || row.TaskId == Guid.Empty || row.EventId == Guid.Empty || row.Kind != "stopped-authority"
            || row.Version is not >= 2 || row.OutboxPosition == 0 || row.RecordedAtUtc == default || row.RecordedAtUtc.Offset != TimeSpan.Zero
            || string.IsNullOrWhiteSpace(row.CorrelationId) || row.CorrelationId.Length > 128 || owner is null
            || owner.CompanyId != row.CompanyId || owner.TaskId != row.TaskId || owner.Version < row.Version
            || owner.Purpose != AiScheduledTaskPurposesV1.MorningSummary
            || (owner.Effect != (int)AiScheduledTaskEffectV1.Read
                && owner.Effect != (int)AiScheduledTaskEffectV1.ProduceSummaryDraftOrNotification)
            || !Guid.TryParse(owner.OwnerActorId, out var ownerId) || ownerId == Guid.Empty)
            throw new InvalidOperationException("Scheduled-task stopped event owner evidence is unavailable.");
        var payload = new AiScheduledTaskStoppedPayloadV1(row.CompanyId, row.TaskId, row.Version.Value, ownerId,
            AiScheduledTaskStoppedEventV1.ReasonCode, AiScheduledTaskStoppedEventV1.ReasonText, row.RecordedAtUtc);
        return new(row.EventId, row.CompanyId, AiScheduledTaskStoppedEventV1.EventType, 1, JsonSerializer.Serialize(payload, Json),
            row.RecordedAtUtc, row.CorrelationId, null, row.OutboxPosition.ToString("D20", CultureInfo.InvariantCulture));
    }
}
