using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// ALS-D167: the proposal and its decision. Both take every general line lock of the order first, so there is one open proposal per order and
/// no delivery, allocation or other closure lands between the balances read here and the save.
/// </summary>
public sealed partial class PurchasingStore : IPurchaseJointClosureStoreV1
{
    internal const string JointClosureEntityType = "Purchasing.OrderJointClosure";

    public async Task<PurchaseJointClosureFactsV1?> ReadJointClosureAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (await FindOrderAsync(orderId, cancellationToken) is not { } parent) return null;
        // Before the approval there is nothing to close, and the bound documents may still be moving.
        var services = parent.Order is { Status: PurchaseOrderStatus.Approved, ServiceMemberships.Count: > 0 }
            ? await ReadCurrentMixedChildrenAsync(parent, _ => Task.CompletedTask, cancellationToken, requireDraft: false) : [];
        var steps = await dbContext.JointClosureSteps.AsNoTracking().Where(row => row.OrderId == orderId).ToListAsync(cancellationToken);
        return new(parent, services, [.. steps.GroupBy(row => row.ClosureId).Select(Record).OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.ClosureId)]);
    }

    public async Task<PurchaseJointClosureWriteV1?> FindJointClosureStepAsync(PurchasingWriteEnvelope envelope, string requestHash,
        CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope); RequireHash(requestHash); RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.JointClosureSteps.AsNoTracking().SingleOrDefaultAsync(item => item.IdempotencyKeyHash == keyHash, cancellationToken);
        if (row is null) return null;
        if (row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        return new(row.ClosureId, true, row.CorrelationId);
    }

    public Task<PurchaseJointClosureWriteV1?> RequestJointClosureAsync(Guid orderId, RequestPurchaseJointClosureV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<PurchaseJointClosurePlan, IDbTransaction, CancellationToken, Task> guard,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InJointClosureAsync(orderId, envelope, requestHash, async (facts, transaction) =>
        {
            var expected = PurchaseJointClosureWireV1.Version(request.ExpectedVersion);
            if (facts.Parent.Order.Version != expected) throw new PurchasingVersionConflictException(expected, facts.Parent.Order.Version);
            if (facts.Closures.Any(item => item.Approved is null))
                throw new PurchasingRuleException(PurchaseJointClosure.AlreadyPending, "Bu siparişte karar bekleyen bir kapatma isteği var.");
            var plan = PurchaseJointClosure.Plan(facts.Parent.Order, facts.Services, new(request.GoodsLineId, request.ServiceLineIds, request.NoLinkedLine));
            // The person decided on the balances of these versions; a document they did not name was not looked at.
            foreach (var service in facts.Services.Where(item => plan.Services.Any(line => line.ServiceOrderId == item.OrderId)))
                if (request.ServiceOrders.SingleOrDefault(item => item.ServiceOrderId == service.OrderId) is not { } seen
                    || PurchaseJointClosureWireV1.Version(seen.ExpectedVersion) != service.Version)
                    throw new PurchasingVersionConflictException(expected, facts.Parent.Order.Version);
            if (plan.Goods is not null) await RequireNoWaitingReceiptAsync(orderId, PurchasingRuleCodes.OrderReceiptPending, cancellationToken);
            await guard(plan, transaction, cancellationToken);
            await requireStillAuthorized(cancellationToken);
            var closureId = Guid.NewGuid();
            StageJointClosureStep(orderId, closureId, PurchaseOrderJointClosureStepRow.Requested, plan, request.Reason, null, envelope, requestHash, timeProvider.GetUtcNow());
            await SaveAsync(cancellationToken);
            return closureId;
        }, requireStillAuthorized, cancellationToken);

    public Task<PurchaseJointClosureWriteV1?> DecideJointClosureAsync(Guid orderId, Guid closureId, DecidePurchaseJointClosureV1 request,
        PurchasingWriteEnvelope envelope, string requestHash, Func<PurchaseJointClosurePlan, IDbTransaction, CancellationToken, Task> guard,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InJointClosureAsync(orderId, envelope, requestHash, async (facts, transaction) =>
        {
            if (facts.Closures.SingleOrDefault(item => item.ClosureId == closureId) is not { } closure) return null;
            if (closure.Approved is not null) throw new PurchasingRuleException(PurchaseJointClosure.NotPending, "Kapatma isteği daha önce sonuçlandı.");
            var actor = envelope.ActorId.Trim(); var now = timeProvider.GetUtcNow();
            if (!request.Approved)
            {
                await requireStillAuthorized(cancellationToken);
                StageJointClosureStep(orderId, closureId, PurchaseOrderJointClosureStepRow.Refused, null, request.Reason, closure.RequestedBy, envelope, requestHash, now);
                await SaveAsync(cancellationToken);
                return closureId;
            }

            if (!IndependentPersonV1.MayDecide(actor, [closure.RequestedBy]))
                throw new PurchasingRuleException(PurchaseJointClosure.SamePerson, "Kapatma isteğini kaydeden kişi onaylayamaz.");
            if (!PurchaseJointClosure.StillHolds(closure.Plan, facts.Parent.Order, facts.Services))
                throw new PurchasingRuleException(PurchaseJointClosure.BalanceChanged, "İstekten sonra sipariş revize edildi ya da satırların miktarı değişti.");
            if (closure.Plan.Goods is not { } goods)
            {
                // The order itself does not change, so its version does not move: only the service documents do.
                await StageAsync(transaction, cancellationToken);
                await requireStillAuthorized(cancellationToken);
                await SaveAsync(cancellationToken);
                return closureId;
            }

            var closed = await MutateOrderCoreAsync(envelope, requestHash, PurchasingCommands.OrderJointClosureDecideV1, orderId,
                (order, at) => order.CloseLine(facts.Parent.Order.Version, goods.LineId, actor, closure.Reason, at),
                (_, participant, token) => StageAsync(participant, token),
                new("purchasing.purchase-order.joint-closed.v1", "CloseJointly", "Satınalma siparişinin gelmeyecek malı ve ona bağlı işçiliği birlikte kapatıldı"),
                cancellationToken, requireStillAuthorized: requireStillAuthorized);
            return closed is null ? null : closureId;

            async Task StageAsync(IDbTransaction open, CancellationToken token)
            {
                await guard(closure.Plan, open, token);
                foreach (var group in closure.Plan.Services.GroupBy(line => line.ServiceOrderId!.Value))
                {
                    var before = facts.Services.Single(item => item.OrderId == group.Key);
                    await PurchaseServiceOrderStoreV1.StageJointClosureAsync(dbContext, auditEvents, before,
                        PurchaseServiceOrder.CloseRemainder(before, before.Version, [.. group.Select(line => line.LineId)], actor, now), envelope, closure.Reason, token);
                }

                StageJointClosureStep(orderId, closureId, PurchaseOrderJointClosureStepRow.Approved, null, request.Reason, closure.RequestedBy, envelope, requestHash, now);
            }
        }, requireStillAuthorized, cancellationToken);

    /// <summary>One serializable transaction under the order's line locks; whatever fails inside leaves no line closed.</summary>
    private async Task<PurchaseJointClosureWriteV1?> InJointClosureAsync(Guid orderId, PurchasingWriteEnvelope envelope, string requestHash,
        Func<PurchaseJointClosureFactsV1, IDbTransaction, Task<Guid?>> write, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken)
    {
        RequireInvoiceTransactionOwnership(); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany();
        try
        {
            await using var owned = await LockOrderGeneralLinesAsync(company, orderId, cancellationToken, IsolationLevel.Serializable)
                ?? throw new InvalidOperationException("Ortak kapatma kendi işlemini açar.");
            // The key may have been used while this one waited for the locks.
            if (await FindJointClosureStepAsync(envelope, requestHash, cancellationToken) is { } earlier) return earlier;
            if (await ReadJointClosureAsync(orderId, cancellationToken) is not { } facts) return null;
            if (await write(facts, owned.GetDbTransaction()) is not { } closureId) return null;
            await requireStillAuthorized(cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(closureId, false, envelope.CorrelationId.Trim());
        }
        catch (Exception failure) when (MixedDeadlock(failure))
        { throw Refused(PurchasingStoreCodes.ConcurrentChange, "Kapatma başka bir işlemle yarıştı; aynı anahtarla yeniden deneyin.", failure); }
        finally { dbContext.ChangeTracker.Clear(); decisionAuditWriter?.DiscardPending(); }
    }

    private void StageJointClosureStep(Guid orderId, Guid closureId, int kind, PurchaseJointClosurePlan? plan, string? reason, string? requestedBy,
        PurchasingWriteEnvelope envelope, string requestHash, DateTimeOffset now)
    {
        var company = RequireResolvedCompany(); var step = kind == PurchaseOrderJointClosureStepRow.Requested ? 1 : 2;
        var row = new PurchaseOrderJointClosureStepRow
        {
            CompanyId = company, ClosureId = closureId, StepNo = step, OrderId = orderId, Kind = kind,
            PlanJson = plan is null ? null : JsonSerializer.Serialize(plan, Json), Reason = reason?.Trim(), RequestedBy = requestedBy,
            ActorId = envelope.ActorId.Trim(), RecordedAtUtc = now, CorrelationId = envelope.CorrelationId.Trim(),
            IdempotencyKeyHash = IdempotencyKeyHash(envelope.IdempotencyKey), RequestHash = requestHash,
        };
        dbContext.JointClosureSteps.Add(row);
        var (operation, text) = kind switch
        {
            PurchaseOrderJointClosureStepRow.Requested => ("Request", "Mal ve bağlı işçilik için ortak kapatma istendi"),
            PurchaseOrderJointClosureStepRow.Approved => ("Approve", "Mal ve bağlı işçilik için ortak kapatma onaylandı"),
            _ => ("Refuse", "Mal ve bağlı işçilik için ortak kapatma reddedildi"),
        };
        Audit(envelope, company, JointClosureEntityType, closureId, "purchasing.order-joint-closure." + operation.ToLowerInvariant() + ".v1", operation,
            step == 1 ? null : 1, step, "{}", JsonSerializer.Serialize(new { orderId, plan, reason = row.Reason, requestedBy }, Json), text);
    }

    private static PurchaseJointClosureRecordV1 Record(IGrouping<Guid, PurchaseOrderJointClosureStepRow> steps)
    {
        var request = steps.Single(row => row.StepNo == 1); var decision = steps.SingleOrDefault(row => row.StepNo == 2);
        return new(steps.Key, JsonSerializer.Deserialize<PurchaseJointClosurePlan>(request.PlanJson!, Json) ?? throw new InvalidOperationException("Kapatma isteği okunamadı."),
            request.Reason!, request.ActorId, request.RecordedAtUtc, decision is null ? null : decision.Kind == PurchaseOrderJointClosureStepRow.Approved,
            decision?.Reason, decision?.ActorId, decision?.RecordedAtUtc);
    }
}
