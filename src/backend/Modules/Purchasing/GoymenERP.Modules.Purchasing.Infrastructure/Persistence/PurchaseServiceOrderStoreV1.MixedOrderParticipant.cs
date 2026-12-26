using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

public sealed partial class PurchaseServiceOrderStoreV1
{
    // No standalone command, attempt, transaction or number is created by this parent-owned participant.
    internal static async Task StageMixedApprovalAsync(PurchasingDbContext database, IAuditEventCollector audit,
        IAuditTransactionWriterV1 auditWriter, PurchasingStore.MixedApprovalExecution owner,
        PurchaseServiceOrderState before, PurchaseServiceOrderState after, PurchasingWriteEnvelope envelope, CancellationToken token)
    {
        owner.RequireParticipant(database, audit, auditWriter);
        PurchaseServiceOrder.Validate(before); PurchaseServiceOrder.Validate(after);
        if (before.CompanyId != after.CompanyId || before.OrderId != after.OrderId || after.Version != checked(before.Version + 1)
            || before.Status != PurchaseServiceOrderStatus.Draft || after.Status != PurchaseServiceOrderStatus.Approved
            || after.ApprovedBy != envelope.ActorId.Trim()) throw new InvalidOperationException("Invalid native mixed child transition.");
        // AG-031: the refused lines are named in the document's own record; the refusal's reason is in the order's line history.
        var refused = PurchaseServiceOrder.NewlyRejected(before, after).Count;
        var snapshot = await StageStateAsync(database, before.CompanyId, before.OrderId, before, after, token, owner.Fence);
        owner.RequireParticipant(database, audit, auditWriter);
        audit.Enqueue(new AuditEventDraft(before.CompanyId, PurchaseServiceOrderCommandsV1.Approve.Replace(".v1", ".recorded.v1", StringComparison.Ordinal),
            "Purchasing.ServiceOrder", before.OrderId.ToString("D"), PurchaseServiceOrderCommandsV1.Approve, before.Version,
            after.Version, AuditActorTypes.User, envelope.ActorId.Trim(), envelope.PermissionCode, envelope.RoleCodes,
            JsonSerializer.Serialize(before, Json), snapshot,
            refused == 0 ? "Satınalma siparişi onaylandı" : after.IsDropped ? after.Kind == PurchaseServiceOrderKind.OwnMaterialSubcontract ? "Satınalma siparişi onaylandı; bütün fason belge düştü"
                : "Satınalma siparişi onaylandı; bu belgenin bütün satırları reddedildi"
                : $"Satınalma siparişi onaylandı; bu belgede reddedilen satır: {refused}", null, AuditAiInvolvement.None,
            null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, envelope.CorrelationId.Trim(), envelope.CausationId, envelope.IdempotencyKey));
    }

    internal static async Task StageMixedSupplierRevisionAsync(PurchasingDbContext database, IAuditEventCollector audit,
        IAuditTransactionWriterV1 auditWriter, PurchasingStore.MixedSupplierRevisionExecution owner, PurchaseServiceOrderState before,
        PurchaseServiceOrderState after, PurchasingWriteEnvelope envelope, string reason, CancellationToken token)
    {
        owner.RequireParticipant(database, audit, auditWriter); PurchaseServiceOrder.Validate(before); PurchaseServiceOrder.Validate(after);
        if (before.CompanyId != after.CompanyId || before.OrderId != after.OrderId || after.Version != checked(before.Version + 1)
            || after.Status != PurchaseServiceOrderStatus.Draft || after.ApprovedBy is not null || after.PreparedBy != envelope.ActorId.Trim()
            || after.Lines.Any(x => x.UnitPrice is not null) || after.SupplierRevisionOrigin is null)
            throw new InvalidOperationException("Invalid exact child supplier revision.");
        var snapshot = await StageStateAsync(database, before.CompanyId, before.OrderId, before, after, token, owner.Fence);
        owner.RequireParticipant(database, audit, auditWriter);
        audit.Enqueue(new AuditEventDraft(before.CompanyId, PurchasingStore.MixedChildSupplierRevisionEvent, "Purchasing.ServiceOrder",
            before.OrderId.ToString("D"), PurchasingStore.MixedChildSupplierRevisionCommand, before.Version, after.Version, AuditActorTypes.User,
            envelope.ActorId.Trim(), envelope.PermissionCode, envelope.RoleCodes, JsonSerializer.Serialize(before, Json), snapshot, reason,
            null, AuditAiInvolvement.None, null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            envelope.CorrelationId.Trim(), envelope.CausationId, envelope.IdempotencyKey));
    }

    /// <summary>ALS-D167: the service lines given up together with the goods of their order; the caller owns the transaction, the save and the locks.</summary>
    internal static async Task StageJointClosureAsync(PurchasingDbContext database, IAuditEventCollector audit, PurchaseServiceOrderState before,
        PurchaseServiceOrderState after, PurchasingWriteEnvelope envelope, string reason, CancellationToken token)
    {
        if (database.Database.CurrentTransaction is null || before.OrderId != after.OrderId || after.Version != checked(before.Version + 1)
            || after.Status != PurchaseServiceOrderStatus.Approved) throw new InvalidOperationException("Invalid joint closure of a service order.");
        var snapshot = await StageStateAsync(database, before.CompanyId, before.OrderId, before, after, token, null);
        audit.Enqueue(new AuditEventDraft(before.CompanyId, "purchasing.service-order.remainder-closed.recorded.v1", "Purchasing.ServiceOrder",
            before.OrderId.ToString("D"), PurchasingCommands.OrderJointClosureDecideV1, before.Version, after.Version, AuditActorTypes.User,
            envelope.ActorId.Trim(), envelope.PermissionCode, envelope.RoleCodes, JsonSerializer.Serialize(before, Json), snapshot, reason,
            null, AuditAiInvolvement.None, null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent,
            envelope.CorrelationId.Trim(), envelope.CausationId, envelope.IdempotencyKey));
    }

    private static async Task<string> StageStateAsync(PurchasingDbContext database, Guid scope, Guid orderId,
        PurchaseServiceOrderState? before, PurchaseServiceOrderState after, CancellationToken token,
        Func<CancellationToken, Task>? fence)
    {
        string snapshot;
        var parent = await PurchasingStore.ReadMixedOwnerAsync(() => database.ServiceOrders.SingleOrDefaultAsync(x => x.OrderId == orderId, token), fence, token);
        if (parent is null) database.ServiceOrders.Add(new PurchaseServiceOrderRow() { CompanyId = scope, OrderId = orderId, Version = after.Version });
        else { if (parent.Version != before!.Version) throw new DbUpdateConcurrencyException(); parent.Version = after.Version; }
        snapshot = JsonSerializer.Serialize(after, Json);
        database.ServiceOrderRevisions.Add(new PurchaseServiceOrderRevisionRow() { CompanyId = scope, OrderId = orderId, Version = after.Version, SnapshotJson = snapshot });
        foreach (var acceptance in after.Acceptances.Where(x => before is null || before.Acceptances.All(old => old.AcceptanceId != x.AcceptanceId)))
        {
            var acceptedLine = after.Lines.Single(x => x.LineId == acceptance.LineId);
            database.ServiceAcceptances.Add(new PurchaseServiceAcceptanceRow() { CompanyId = scope, OrderId = orderId, LineId = acceptance.LineId,
                AcceptanceId = acceptance.AcceptanceId, Quantity = acceptance.Quantity, OrderVersionAfter = acceptance.OrderVersionAfter,
                SupplierPartyId = after.SupplierPartyId, CompanyAccountId = after.CompanyAccountId, CurrencyId = after.Money.CurrencyId,
                ServiceTypeId = acceptedLine.ServiceTypeId, UnitId = acceptedLine.UnitId });
        }
        return snapshot;
    }
}
