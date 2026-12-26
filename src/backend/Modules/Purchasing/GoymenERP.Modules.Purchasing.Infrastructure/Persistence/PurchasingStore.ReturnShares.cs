using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// ALS-D170: the claim and its decision, both under every general line lock of the order. A return, an invoice match and a return invoice take the
/// same locks, so the figures the approval is measured with cannot move under it.
/// </summary>
public sealed partial class PurchasingStore : IPurchaseReturnShareStoreV1
{
    internal const string ReturnShareEntityType = "Purchasing.SupplierReturnShare";

    /// <summary>The newest approved claim of each return, in the order of approval.</summary>
    internal static async Task<IReadOnlyList<PurchaseReturnShareClaim>> ApprovedReturnSharesAsync(PurchasingDbContext database, IReadOnlyCollection<Guid> returnIds,
        CancellationToken cancellationToken)
    {
        var approved = await (from decision in database.ReturnShareSteps.AsNoTracking()
                              join request in database.ReturnShareSteps.AsNoTracking() on decision.ClaimId equals request.ClaimId
                              where returnIds.Contains(decision.SupplierReturnId) && decision.Kind == PurchaseReturnShareStepRow.Approved
                                  && request.Kind == PurchaseReturnShareStepRow.Requested
                              select new { decision.SupplierReturnId, decision.RecordedAtUtc, decision.ClaimId, request.ClaimJson }).ToListAsync(cancellationToken);
        return [.. approved.GroupBy(row => row.SupplierReturnId).Select(group => group.OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.ClaimId).Last())
            .OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.ClaimId).Select(row => ReadClaim(row.ClaimJson))];
    }

    private static PurchaseReturnShareClaim ReadClaim(string? json) =>
        JsonSerializer.Deserialize<PurchaseReturnShareClaim>(json!, Json) ?? throw new InvalidOperationException("İade payı kaydı okunamadı.");

    public async Task<PurchaseReturnShareFactsV1?> ReadReturnSharesAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (await FindOrderAsync(orderId, cancellationToken) is not { } parent) return null;
        var receipts = await dbContext.Acceptances.AsNoTracking().Where(row => row.OrderId == orderId).Select(row => row.AcceptanceId).ToArrayAsync(cancellationToken);
        var goods = await PurchaseReturnedGoodsSource.ReadAsync(dbContext, receipts, cancellationToken);
        var ids = goods.Select(item => item.ReturnId).ToArray();
        var billed = await dbContext.SupplierReturnInvoiceShares.AsNoTracking().Where(row => ids.Contains(row.SupplierReturnId) && !row.Released)
            .GroupBy(row => row.SupplierReturnId).Select(group => new { group.Key, Quantity = group.Sum(row => row.Quantity) })
            .ToDictionaryAsync(row => row.Key, row => row.Quantity, cancellationToken);
        var steps = await dbContext.ReturnShareSteps.AsNoTracking().Where(row => row.OrderId == orderId).ToListAsync(cancellationToken);
        return new(parent, [.. goods.Select(item => new PurchaseReturnShareSourceV1(item.ReturnId, item.AcceptanceId, item.OrderLineId, item.Quantity, item.Uninvoiced,
                item.Declared, item.Room, billed.GetValueOrDefault(item.ReturnId), item.RecordedAtUtc))],
            [.. steps.GroupBy(row => row.ClaimId).Select(Record).OrderBy(item => item.RequestedAtUtc).ThenBy(item => item.ClaimId)]);

        static PurchaseReturnShareRecordV1 Record(IGrouping<Guid, PurchaseReturnShareStepRow> steps)
        {
            var request = steps.Single(row => row.StepNo == 1); var decision = steps.SingleOrDefault(row => row.StepNo == 2);
            return new(steps.Key, ReadClaim(request.ClaimJson), request.Reason!, request.ActorId, request.RecordedAtUtc,
                decision is null ? null : decision.Kind == PurchaseReturnShareStepRow.Approved, decision?.Reason, decision?.ActorId, decision?.RecordedAtUtc);
        }
    }

    public async Task<PurchaseReturnShareWriteV1?> FindReturnShareStepAsync(PurchasingWriteEnvelope envelope, string requestHash, CancellationToken cancellationToken = default)
    {
        RequireEnvelope(envelope); RequireHash(requestHash); RequireResolvedCompany();
        var keyHash = IdempotencyKeyHash(envelope.IdempotencyKey);
        var row = await dbContext.ReturnShareSteps.AsNoTracking().SingleOrDefaultAsync(item => item.IdempotencyKeyHash == keyHash, cancellationToken);
        if (row is null) return null;
        if (row.ActorId != envelope.ActorId.Trim() || row.RequestHash != requestHash)
            throw Refused(PurchasingStoreCodes.SameKeyPayloadMismatch, "Aynı Idempotency-Key başka bir istekle geldi; ilk cevap bu isteğe verilmez.");
        return new(row.ClaimId, true, row.CorrelationId);
    }

    public Task<PurchaseReturnShareWriteV1?> RequestReturnShareAsync(Guid orderId, long expectedVersion, Guid supplierReturnId,
        Func<PurchaseReturnShareSourceV1?, PurchaseReturnShareClaim> claim, string reason, PurchasingWriteEnvelope envelope, string requestHash,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InReturnShareAsync(orderId, envelope, requestHash, facts =>
        {
            if (facts.Parent.Order.Version != expectedVersion) throw new PurchasingVersionConflictException(expectedVersion, facts.Parent.Order.Version);
            var written = claim(facts.Returns.SingleOrDefault(item => item.SupplierReturnId == supplierReturnId));
            if (facts.Claims.Any(item => item.Approved is null && item.Claim.SupplierReturnId == supplierReturnId))
                throw new PurchasingRuleException(PurchaseReturnShares.Pending, "Bu iadenin karar bekleyen bir payı var.");
            var claimId = Guid.NewGuid();
            StageReturnShareStep(orderId, claimId, PurchaseReturnShareStepRow.Requested, written, reason, null, envelope, requestHash);
            return claimId;
        }, requireStillAuthorized, cancellationToken);

    public Task<PurchaseReturnShareWriteV1?> DecideReturnShareAsync(Guid orderId, Guid claimId, DecidePurchaseReturnShareV1 request, PurchasingWriteEnvelope envelope,
        string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) =>
        InReturnShareAsync(orderId, envelope, requestHash, facts =>
        {
            if (facts.Claims.SingleOrDefault(item => item.ClaimId == claimId) is not { } stored) return null;
            if (stored.Approved is not null) throw new PurchasingRuleException(PurchaseReturnShares.NotPending, "İade payı daha önce sonuçlandı.");
            if (request.Approved)
            {
                if (!IndependentPersonV1.MayDecide(envelope.ActorId.Trim(), [stored.RequestedBy]))
                    throw new PurchasingRuleException(PurchaseReturnShares.SamePerson, "Payı yazan kişi onaylayamaz.");
                var source = facts.Returns.SingleOrDefault(item => item.SupplierReturnId == stored.Claim.SupplierReturnId);
                if (source?.Room is not { } room) throw new PurchasingRuleException(PurchaseReturnShares.Changed, "İadenin kaynağı artık belgelerden biliniyor.");
                PurchaseReturnShares.RequireStill(stored.Claim, room, source.BilledAgain);
            }

            StageReturnShareStep(orderId, claimId, request.Approved ? PurchaseReturnShareStepRow.Approved : PurchaseReturnShareStepRow.Refused, stored.Claim, request.Reason,
                stored.RequestedBy, envelope, requestHash);
            return claimId;
        }, requireStillAuthorized, cancellationToken);

    private async Task<PurchaseReturnShareWriteV1?> InReturnShareAsync(Guid orderId, PurchasingWriteEnvelope envelope, string requestHash,
        Func<PurchaseReturnShareFactsV1, Guid?> write, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken)
    {
        RequireInvoiceTransactionOwnership(); RequireEnvelope(envelope); RequireHash(requestHash);
        var company = RequireResolvedCompany();
        try
        {
            await using var owned = await LockOrderGeneralLinesAsync(company, orderId, cancellationToken, IsolationLevel.Serializable)
                ?? throw new InvalidOperationException("İade payı kendi işlemini açar.");
            // The key may have been used while this one waited for the locks.
            if (await FindReturnShareStepAsync(envelope, requestHash, cancellationToken) is { } earlier) return earlier;
            if (await ReadReturnSharesAsync(orderId, cancellationToken) is not { } facts) return null;
            if (write(facts) is not { } claimId) return null;
            await requireStillAuthorized(cancellationToken);
            await SaveAsync(cancellationToken);
            await requireStillAuthorized(cancellationToken);
            await owned.CommitAsync(cancellationToken);
            return new(claimId, false, envelope.CorrelationId.Trim());
        }
        catch (Exception failure) when (MixedDeadlock(failure))
        { throw Refused(PurchasingStoreCodes.ConcurrentChange, "İade payı başka bir işlemle yarıştı; aynı anahtarla yeniden deneyin.", failure); }
        finally { dbContext.ChangeTracker.Clear(); decisionAuditWriter?.DiscardPending(); }
    }

    private void StageReturnShareStep(Guid orderId, Guid claimId, int kind, PurchaseReturnShareClaim claim, string? reason, string? requestedBy,
        PurchasingWriteEnvelope envelope, string requestHash)
    {
        var company = RequireResolvedCompany(); var step = kind == PurchaseReturnShareStepRow.Requested ? 1 : 2;
        dbContext.ReturnShareSteps.Add(new()
        {
            CompanyId = company, ClaimId = claimId, StepNo = step, OrderId = orderId, SupplierReturnId = claim.SupplierReturnId, Kind = kind,
            ClaimJson = step == 1 ? JsonSerializer.Serialize(claim, Json) : null, Reason = reason?.Trim(), RequestedBy = requestedBy, ActorId = envelope.ActorId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(), CorrelationId = envelope.CorrelationId.Trim(), IdempotencyKeyHash = IdempotencyKeyHash(envelope.IdempotencyKey), RequestHash = requestHash,
        });
        var (operation, text) = kind switch
        {
            PurchaseReturnShareStepRow.Requested => ("Request", "Tedarikçi iadesinin faturalı ve faturasız payı yazıldı"),
            PurchaseReturnShareStepRow.Approved => ("Approve", "Tedarikçi iadesinin payı onaylandı"),
            _ => ("Refuse", "Tedarikçi iadesinin payı reddedildi"),
        };
        Audit(envelope, company, ReturnShareEntityType, claimId, "purchasing.supplier-return-share." + operation.ToLowerInvariant() + ".v1", operation,
            step == 1 ? null : 1, step, "{}", JsonSerializer.Serialize(new { orderId, claim, reason = reason?.Trim(), requestedBy }, Json), text);
    }
}
