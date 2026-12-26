using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryPurchaseInvoiceCancellationParticipant
{
    /// <summary>
    /// The invoice still waits for goods on the way: the stock took nothing, so nothing goes back, and the arrival will not apply it any more.
    /// </summary>
    private async Task<InventoryPurchaseInvoiceCancellationResultV1> CloseWaitingAsync(InventoryPurchaseInvoiceCancellationRequestV1 request,
        string requestHash, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var waiting = await context.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(row => row.AggregateId == request.InvoiceId
                && row.EventType == InventoryArrivingInvoiceCostOutboxV1.WaitingEventType, token)
            ?? throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.CostNotApplied);
        var kept = InventoryStore.ReadArrivingInvoiceCost(waiting.PayloadJson);
        if (kept.Invoice.EventId != request.FinalizedEventId || waiting.AggregateVersion != request.FinalizedInvoiceVersion
            || kept.AdmissionId != request.AdmissionId)
        {
            throw Refused(400, InventoryPurchaseInvoiceCancellationCodesV1.InvalidRequest);
        }

        var closed = await context.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(row => row.AggregateId == request.InvoiceId
            && row.EventType == InventoryArrivingInvoiceCostOutboxV1.ClosedEventType, token);
        if (closed is not null)
        {
            var before = Read<InventoryArrivingInvoiceCostClosedV1>(closed.PayloadJson);
            return before.RequestSha256 == requestHash && before.CancelledBy == metadata.ActorId ? before.Result with { IsReplay = true }
                : throw Refused(409, InventoryPurchaseInvoiceCancellationCodesV1.AlreadyCancelled);
        }

        var now = clock.GetUtcNow();
        var result = new InventoryPurchaseInvoiceCancellationResultV1(company.CompanyId, request.CancellationId, request.InvoiceId,
            request.FinalizedEventId, [], IsReplay: false, metadata.CorrelationId);
        var payload = JsonSerializer.Serialize(new InventoryArrivingInvoiceCostClosedV1(result, requestHash, metadata.ActorId), Json);
        context.OutboxMessages.Add(new InventoryOutboxRow
        {
            CompanyId = company.CompanyId, Id = Guid.NewGuid(), EventType = InventoryArrivingInvoiceCostOutboxV1.ClosedEventType,
            SchemaVersion = InventoryArrivingInvoiceCostOutboxV1.SchemaVersion, SourceOperation = InventoryArrivingInvoiceCostOutboxV1.SourceOperation,
            AggregateType = waiting.AggregateType, AggregateId = waiting.AggregateId, AggregateVersion = waiting.AggregateVersion, Sequence = 1,
            PayloadJson = payload, OccurredAtUtc = now, RecordedAtUtc = now, CorrelationId = metadata.CorrelationId, CausationId = waiting.Id.ToString("D"),
        });
        audit.Enqueue(new AuditEventDraft(company.CompanyId, InventoryArrivingInvoiceCostOutboxV1.ClosedEventType, waiting.AggregateType,
            request.InvoiceId.ToString("D"), "Closed", request.FinalizedInvoiceVersion, request.FinalizedInvoiceVersion,
            AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes, waiting.PayloadJson, payload,
            request.Reason, ApprovalContextJson: null, AuditAiInvolvement.None, AiContextJson: null, metadata.SourceChannel,
            metadata.ClientIpAddress, metadata.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        await context.SaveChangesAsync(token);
        return result;
    }
}
