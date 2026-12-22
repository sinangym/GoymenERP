using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Application.Outbox;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence;

public sealed record StoredShipmentCancellation(ShipmentCancellation Cancellation, IReadOnlyList<string> EDispatchNumbers);

// AG-081. Every write goes through the instruction mutation: one transaction, one idempotency attempt, one audit event.
public sealed partial class LogisticsStore
{
    public async Task<bool> HasRecordedAttemptAsync(string commandName, string idempotencyKey, CancellationToken token = default) =>
        await FindAttemptAsync(commandName, IdempotencyKeyHash(idempotencyKey), token) is not null;

    public async Task<StoredShipmentCancellation?> FindShipmentCancellationAsync(Guid cancellationId, CancellationToken token = default)
    {
        var row = await dbContext.ShipmentCancellations.AsNoTracking().SingleOrDefaultAsync(x => x.CancellationId == cancellationId, token);
        return row is null ? null : await StoredAsync(row, token);
    }

    public async Task<IReadOnlyList<StoredShipmentCancellation>> ListShipmentCancellationsAsync(Guid instructionId, CancellationToken token = default)
    {
        var rows = await dbContext.ShipmentCancellations.AsNoTracking().Where(x => x.InstructionId == instructionId)
            .OrderBy(x => x.RequestedAtUtc).ThenBy(x => x.CancellationId).ToListAsync(token);
        var answer = new List<StoredShipmentCancellation>(rows.Count);
        foreach (var row in rows) answer.Add(await StoredAsync(row, token));
        return answer;
    }

    private async Task<StoredShipmentCancellation> StoredAsync(ShipmentCancellationRow row, CancellationToken token) =>
        new(Restore(row), await EDispatchNumbersOfAsync(row.InstructionId, row.ShipmentId, token));

    /// <summary>Every e-dispatch number ever recorded for the shipment, on a cancelled note too.</summary>
    private async Task<IReadOnlyList<string>> EDispatchNumbersOfAsync(Guid instructionId, Guid shipmentId, CancellationToken token) =>
        await (from line in dbContext.DispatchNoteLines.AsNoTracking()
               join note in dbContext.DispatchNotes.AsNoTracking()
                   on new { line.InstructionId, line.DispatchNoteId } equals new { note.InstructionId, note.DispatchNoteId }
               where line.InstructionId == instructionId && line.ShipmentId == shipmentId && note.EDispatchNumber != null
               orderby note.NoteNo
               select note.EDispatchNumber!).ToListAsync(token);

    /// <summary>The records outside the aggregate that make a cancellation out of scope.</summary>
    private async Task RequireNothingBuiltOnShipmentAsync(Guid instructionId, Guid shipmentId, CancellationToken token)
    {
        var noteIds = dbContext.DispatchNoteLines.Where(line => line.InstructionId == instructionId && line.ShipmentId == shipmentId)
            .Select(line => line.DispatchNoteId);
        if (await dbContext.PlanExcessUsages.AsNoTracking().AnyAsync(use => use.ShareId == shipmentId, token))
            throw new LogisticsRuleException(LogisticsRuleCodes.ShipmentCancelNotSupported, "Plan üstü onaylı sevk iptali desteklenmiyor.");
        if (await dbContext.WeighingDifferences.AsNoTracking()
                .AnyAsync(record => record.InstructionId == instructionId && noteIds.Contains(record.DispatchNoteId), token))
            throw new LogisticsRuleException(LogisticsShipmentCancellationV1.CostRecorded, "Kantar farkı kaydedilmiş sevk iptal edilemez.");
    }

    public async Task<LogisticsStoreResult?> RequestShipmentCancellationAsync(LogisticsWriteEnvelope envelope, string requestHash,
        ShipmentCancellation request, long expectedInstructionVersion, CancellationToken token = default)
    {
        if (!await HasRecordedAttemptAsync(LogisticsShipmentCancellationV1.RequestCommand, envelope.IdempotencyKey, token))
        {
            if (await dbContext.ShipmentCancellations.AsNoTracking()
                    .AnyAsync(x => x.ShipmentId == request.ShipmentId && x.Status != (int)ShipmentCancellationStatus.Rejected
                        || x.CancellationId == request.Id, token))
                throw new LogisticsRuleException(LogisticsShipmentCancellationV1.AlreadyRequested, "Bu sevk için iptal talebi zaten kayıtlı.");
            await RequireNothingBuiltOnShipmentAsync(request.LoadingInstructionId, request.ShipmentId, token);
        }

        return await MutateInstructionAsync(envelope, requestHash, LogisticsShipmentCancellationV1.RequestCommand, request.LoadingInstructionId,
            (instruction, _) =>
            {
                if (instruction.Version != expectedInstructionVersion)
                    throw new LogisticsVersionConflictException(expectedInstructionVersion, instruction.Version);
                instruction.RequireShipmentCancellable(request.ShipmentId);
                var row = new ShipmentCancellationRow
                {
                    CompanyId = request.CompanyId, CancellationId = request.Id, InstructionId = request.LoadingInstructionId,
                    ShipmentId = request.ShipmentId, Reason = request.Reason, RequestedBy = request.RequestedBy,
                    RequestedAtUtc = request.RequestedAtUtc,
                };
                Apply(row, request);
                dbContext.ShipmentCancellations.Add(row);
            }, new("logistics.shipment-cancellation.requested.v1", "RequestShipmentCancellation", request.Reason), token);
    }

    /// <summary>The decision; on approval the host has already staged the stock reversal in the same transaction.</summary>
    public async Task<LogisticsStoreResult?> DecideShipmentCancellationAsync(LogisticsWriteEnvelope envelope, string requestHash,
        string commandName, Guid cancellationId, Action<ShipmentCancellation, LoadingInstruction, DateTimeOffset> decide,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(decide);
        var row = await dbContext.ShipmentCancellations.SingleOrDefaultAsync(x => x.CancellationId == cancellationId, token);
        if (row is null) return null;
        var approving = commandName == LogisticsShipmentCancellationV1.ApproveCommand;
        LogisticsOutboxMessageRow? recorded = null;
        if (approving && !await HasRecordedAttemptAsync(commandName, envelope.IdempotencyKey, token))
        {
            await RequireNothingBuiltOnShipmentAsync(row.InstructionId, row.ShipmentId, token);
            recorded = await dbContext.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(message => message.SubjectId == row.ShipmentId
                && message.EventType == LogisticsDefiniteShipmentOutboxV1.RecordedEventType, token);
        }

        return await MutateInstructionAsync(envelope, requestHash, commandName, row.InstructionId, (instruction, now) =>
        {
            var cancellation = Restore(row);
            decide(cancellation, instruction, now);
            Apply(row, cancellation);
            if (recorded is not null)
            {
                // LOJ-D19: the cancel event carries the recorded shipment's payload, its exception reference unchanged.
                dbContext.OutboxMessages.Add(new LogisticsOutboxMessageRow
                {
                    EventId = Guid.NewGuid(), CompanyId = row.CompanyId, EventType = LogisticsDefiniteShipmentOutboxV1.CancelledEventType,
                    SchemaVersion = LogisticsDefiniteShipmentOutboxV1.Version, SubjectId = row.ShipmentId, PayloadJson = recorded.PayloadJson,
                    OccurredAtUtc = now, CorrelationId = envelope.CorrelationId.Trim(), CausationId = envelope.CausationId,
                });
            }
        }, new($"logistics.shipment-cancellation.{(approving ? "approved" : "rejected")}.v1",
            approving ? "ApproveShipmentCancellation" : "RejectShipmentCancellation", row.Reason), token);
    }

    private static void Apply(ShipmentCancellationRow row, ShipmentCancellation value)
    {
        row.Status = (int)value.Status;
        row.Version = value.Version;
        row.DecidedBy = value.DecidedBy;
        row.DecidedAtUtc = value.DecidedAtUtc;
        row.DecisionNote = value.DecisionNote;
        row.ReturnVerifiedOn = value.Return?.VerifiedOn;
        row.ReturnReference = value.Return?.Reference;
        row.OfficialDocumentNumber = value.OfficialDocument?.Number;
        row.OfficialDocumentIssuedOn = value.OfficialDocument?.IssuedOn;
        row.InventoryMovementId = value.InventoryMovementId;
    }

    private static ShipmentCancellation Restore(ShipmentCancellationRow row) => ShipmentCancellation.Restore(row.CancellationId,
        row.CompanyId, row.InstructionId, row.ShipmentId, row.Reason, row.RequestedBy, row.RequestedAtUtc,
        (ShipmentCancellationStatus)row.Status, row.Version, row.DecidedBy, row.DecidedAtUtc, row.DecisionNote,
        row.ReturnVerifiedOn is { } on && row.ReturnReference is { } reference ? new(on, reference) : null,
        row.OfficialDocumentNumber is { } number && row.OfficialDocumentIssuedOn is { } issued ? new(number, issued) : null,
        row.InventoryMovementId);
}
