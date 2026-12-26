using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// ALS-D9: the proposal and its decision, both under every general line lock of the order. An invoice match takes the same locks, so either
/// the price is approved first and the match reads it, or the match is saved first and the approval is refused.
/// </summary>
public sealed partial class PurchasingStore : IPurchaseOrderRevisionStoreV1
{
    internal const string OrderRevisionEntityType = "Purchasing.OrderRevision";

    public async Task<PurchaseOrderRevisionFactsV1?> ReadOrderRevisionsAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        // With the lines of its bound service documents: the request, the decision and the screen judge the rate on this one answer.
        if (await FindOrderWithServiceLinesAsync(orderId, cancellationToken) is not { } parent) return null;
        var bound = await dbContext.InvoiceOrderBindings.AsNoTracking().Where(row => row.OrderId == orderId).Select(row => row.OrderLineId).Distinct().ToListAsync(cancellationToken);
        var invoiced = parent.Order.Lines.Where(line => bound.Contains(line.Id)).Select(line => line.ParentLineId ?? line.Id).ToHashSet();
        // The lines of a bound service document: no price of this order is theirs, but its exchange rate is.
        var members = parent.Order.ServiceMemberships.Select(item => item.ServiceOrderId).ToArray();
        if (members.Length > 0)
            invoiced.UnionWith(await dbContext.ServiceInvoiceBindings.AsNoTracking().Where(row => members.Contains(row.OrderId)).Select(row => row.LineId).ToListAsync(cancellationToken));
        var steps = await dbContext.OrderRevisionSteps.AsNoTracking().Where(row => row.OrderId == orderId).ToListAsync(cancellationToken);
        return new(parent, invoiced, [.. steps.GroupBy(row => row.RevisionId).Select(RevisionRecord).OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.RevisionId)]);
    }

    public async Task<PurchaseOrderRevisionWriteV1?> FindOrderRevisionStepAsync(PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope); RequireHash(requestHash); RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.OrderRevisionSteps.AsNoTracking().SingleOrDefaultAsync(item => item.IdempotencyKeyHash == keyHash, cancellationToken);
        if (row is null) return null;
        if (row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        return new(row.RevisionId, true, row.CorrelationId);
    }

    public Task<PurchaseOrderRevisionWriteV1?> RequestOrderRevisionAsync(Guid orderId, long expectedVersion,
        Func<PurchaseOrderRevisionFactsV1, PurchaseOrderRevisionPlan> plan, string reason, PurchasingWriteEnvelope envelope, string requestHash,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InOrderRevisionAsync(orderId, envelope, requestHash, async facts =>
        {
            if (facts.Parent.Order.Version != expectedVersion) throw new PurchasingVersionConflictException(expectedVersion, facts.Parent.Order.Version);
            if (facts.Revisions.Any(item => item.Approved is null))
                throw new PurchasingRuleException(PurchaseOrder.RevisionPending, "Bu siparişte karar bekleyen bir revizyon var.");
            var proposed = plan(facts);
            await requireStillAuthorized(cancellationToken);
            var revisionId = Guid.NewGuid();
            StageOrderRevisionStep(orderId, revisionId, PurchaseOrderRevisionStepRow.Requested, proposed, reason, null, envelope, requestHash, timeProvider.GetUtcNow());
            await SaveAsync(cancellationToken);
            return revisionId;
        }, requireStillAuthorized, cancellationToken);

    public Task<PurchaseOrderRevisionWriteV1?> DecideOrderRevisionAsync(Guid orderId, Guid revisionId, DecidePurchaseOrderRevisionV1 request,
        PurchasingWriteEnvelope envelope, string requestHash, Func<PurchaseOrder, PurchaseOrderRevisionPlan, CancellationToken, Task> guard,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InOrderRevisionAsync(orderId, envelope, requestHash, async facts =>
        {
            if (facts.Revisions.SingleOrDefault(item => item.RevisionId == revisionId) is not { } revision) return null;
            if (revision.Approved is not null) throw new PurchasingRuleException(PurchaseOrder.RevisionNotPending, "Revizyon daha önce sonuçlandı.");
            var actor = envelope.ActorId.Trim(); var now = timeProvider.GetUtcNow();
            if (!request.Approved)
            {
                await requireStillAuthorized(cancellationToken);
                StageOrderRevisionStep(orderId, revisionId, PurchaseOrderRevisionStepRow.Refused, null, request.Reason, revision.RequestedBy, envelope, requestHash, now);
                await SaveAsync(cancellationToken);
                return revisionId;
            }

            var applied = await MutateOrderCoreAsync(envelope, requestHash, PurchasingCommands.OrderRevisionDecideV1, orderId,
                (order, at) => order.ApplyRevision(facts.Parent.Order.Version, revisionId, revision.Plan, revision.Reason, revision.RequestedBy, revision.RequestedAtUtc,
                    facts.InvoicedLineIds, actor, at),
                (_, _, _) =>
                {
                    StageOrderRevisionStep(orderId, revisionId, PurchaseOrderRevisionStepRow.Approved, null, request.Reason, revision.RequestedBy, envelope, requestHash, now);
                    return Task.CompletedTask;
                },
                new("purchasing.purchase-order.revised.v1", "ApproveRevision", "Satınalma siparişinin revizyonu onaylandı"), cancellationToken,
                beforeMutation: (_, token) => guard(facts.Parent.Order, revision.Plan, token), requireStillAuthorized: requireStillAuthorized);
            return applied is null ? null : revisionId;
        }, requireStillAuthorized, cancellationToken);

    private async Task<PurchaseOrderRevisionWriteV1?> InOrderRevisionAsync(Guid orderId, PurchasingWriteEnvelope envelope, string requestHash,
        Func<PurchaseOrderRevisionFactsV1, Task<Guid?>> write, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken)
    {
        RequireInvoiceTransactionOwnership(); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany();
        try
        {
            await using var owned = await LockOrderGeneralLinesAsync(company, orderId, cancellationToken, IsolationLevel.Serializable)
                ?? throw new InvalidOperationException("Sipariş revizyonu kendi işlemini açar.");
            // The key may have been used while this one waited for the locks.
            if (await FindOrderRevisionStepAsync(envelope, requestHash, cancellationToken) is { } earlier) return earlier;
            if (await ReadOrderRevisionsAsync(orderId, cancellationToken) is not { } facts) return null;
            if (await write(facts) is not { } revisionId) return null;
            await requireStillAuthorized(cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(revisionId, false, envelope.CorrelationId.Trim());
        }
        catch (Exception failure) when (MixedDeadlock(failure))
        { throw Refused(PurchasingStoreCodes.ConcurrentChange, "Revizyon başka bir işlemle yarıştı; aynı anahtarla yeniden deneyin.", failure); }
        finally { dbContext.ChangeTracker.Clear(); decisionAuditWriter?.DiscardPending(); }
    }

    private void StageOrderRevisionStep(Guid orderId, Guid revisionId, int kind, PurchaseOrderRevisionPlan? plan, string? reason, string? requestedBy,
        PurchasingWriteEnvelope envelope, string requestHash, DateTimeOffset now)
    {
        var company = RequireResolvedCompany(); var step = kind == PurchaseOrderRevisionStepRow.Requested ? 1 : 2;
        var row = new PurchaseOrderRevisionStepRow
        {
            CompanyId = company, RevisionId = revisionId, StepNo = step, OrderId = orderId, Kind = kind,
            PlanJson = plan is null ? null : JsonSerializer.Serialize(plan, Json), Reason = reason?.Trim(), RequestedBy = requestedBy,
            ActorId = envelope.ActorId.Trim(), RecordedAtUtc = now, CorrelationId = envelope.CorrelationId.Trim(),
            IdempotencyKeyHash = IdempotencyKeyHash(envelope.IdempotencyKey), RequestHash = requestHash,
        };
        dbContext.OrderRevisionSteps.Add(row);
        var (operation, text) = kind switch
        {
            PurchaseOrderRevisionStepRow.Requested => ("Request", "Onaylı satınalma siparişi için revizyon istendi"),
            PurchaseOrderRevisionStepRow.Approved => ("Approve", "Satınalma siparişi revizyonu onaylandı"),
            _ => ("Refuse", "Satınalma siparişi revizyonu reddedildi"),
        };
        Audit(envelope, company, OrderRevisionEntityType, revisionId, "purchasing.order-revision." + operation.ToLowerInvariant() + ".v1", operation,
            step == 1 ? null : 1, step, "{}", JsonSerializer.Serialize(new { orderId, plan, reason = row.Reason, requestedBy }, Json), text);
    }

    private static PurchaseOrderRevisionRecordV1 RevisionRecord(IGrouping<Guid, PurchaseOrderRevisionStepRow> steps)
    {
        var request = steps.Single(row => row.StepNo == 1); var decision = steps.SingleOrDefault(row => row.StepNo == 2);
        return new(steps.Key, JsonSerializer.Deserialize<PurchaseOrderRevisionPlan>(request.PlanJson!, Json) ?? throw new InvalidOperationException("Revizyon isteği okunamadı."),
            request.Reason!, request.ActorId, request.RecordedAtUtc, decision is null ? null : decision.Kind == PurchaseOrderRevisionStepRow.Approved,
            decision?.Reason, decision?.ActorId, decision?.RecordedAtUtc);
    }
}
