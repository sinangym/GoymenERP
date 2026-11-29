using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore
{
    public Task<InventoryTransferResultV2?> ReplayBaseCancelDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 request,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        BaseReplayAsync(BaseCancelCommand, id, request, metadata, fence, token);

    public Task<InventoryTransferResultV2?> RecordBaseCancelClosureAsync(Guid id, CancelInventoryTransferDispatchV1 request,
        InventoryTransferCancelClosureBasis basis, DateTimeOffset closedAtUtc, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata); _ = CancelDispatchPayload(id, request);
        if (!Enum.IsDefined(basis) || closedAtUtc.Offset != TimeSpan.Zero) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        if (await ReplayBaseCancelDispatchAsync(id, request, metadata, fence, token) is { } replay) return replay;
        await LockTransferPhysicalValidationAsync(token);
        var header = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token);
        var dispatched = await dbContext.TransferDispatches.AsNoTracking().AnyAsync(x => x.TransferId == id, token);
        var existing = await dbContext.TransferDispatchCancelClosures.AsNoTracking().SingleOrDefaultAsync(x => x.TransferId == id, token);
        await RequireFreshAuthorityAsync(fence, token);
        if (header is null) throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        if (header.QuantityKind != 2) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        if (!dispatched) throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
        // Native first-closure rule is permanent. A later owner reading never changes its basis or instant.
        if (existing is null) dbContext.TransferDispatchCancelClosures.Add(new() { CompanyId = header.CompanyId, TransferId = id,
            Basis = (int)basis, ClosedAtUtc = closedAtUtc, RecordedAtUtc = timeProvider.GetUtcNow(),
            RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId });
        await SaveBaseRefusalAsync(header, BaseCancelCommand, request, InventoryTransferCodesV1.CancelWindowClosed, metadata, fence, token);
        return (InventoryTransferResultV2?)null;
    }, token);

    public async Task<InventoryTransferResultV2> CancelBaseDispatchAsync(Guid id, CancelInventoryTransferDispatchV1 request,
        long? logisticsConfirmationVersion, long? eDispatchConfirmationVersion, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        RequireResolvedCompany();
        var companyId = companyContext.CompanyId;
        var completed = await RunCoreAsync();
        // Physical commit, rollback handlers and async transaction disposal have all finished.
        // A release refusal must not clear or rewrite the already committed native receipt/effect.
        RequireReleaseContext();
        await fence(token);
        token.ThrowIfCancellationRequested();
        RequireReleaseContext();
        return completed;

        void RequireReleaseContext()
        {
            if (!companyContext.IsResolved || companyContext.CompanyId != companyId)
                throw TransferError(403, InventoryTransferCodesV1.Forbidden);
        }

        Task<InventoryTransferResultV2> RunCoreAsync() => WithinPhysicalValidationTransactionAsync(async () =>
        {
            RequireTransferCall(metadata); var (expected, reason, _) = CancelDispatchPayload(id, request);
            if (logisticsConfirmationVersion is < 1 || eDispatchConfirmationVersion is < 1) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            if (await ReplayBaseCancelDispatchAsync(id, request, metadata, fence, token) is { } replay) return replay;
            await LockTransferPhysicalValidationAsync(token);
            var header = await BaseTransferHeaderAsync(id, expected, fence, token);
            if (await dbContext.TransferDispatchCancelClosures.AsNoTracking().AnyAsync(x => x.TransferId == id, token))
                throw TransferError(409, InventoryTransferCodesV1.CancelWindowClosed);
            if (await HasPendingLossRequestAsync(id, token)) throw TransferError(409, InventoryTransferCodesV1.CancelLossRequestPending);
            if (await dbContext.TransferLossDecisions.AsNoTracking().AnyAsync(x => x.TransferId == id && x.Decision == ApproveDecision, token))
                throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
            var frame = await BaseTransferFrameAsync(header, token);
            if (frame.Dispatch is null || header.Status != (int)InventoryTransferStatus.InTransit || frame.Accepted.Length != 0)
                throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
            foreach (var line in frame.Lines)
                if (frame.Labels[line.LabelId].Version != frame.Actual.Single(x => x.LineId == line.LineId).LabelVersionAfterDispatch)
                    throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
            await RequireFreshAuthorityAsync(fence, token);
            InventoryTransferDispatchCancellationEffect effect;
            try { effect = frame.Aggregate.CancelDispatch(expected, request.CancelledAtUtc); }
            catch (InventoryRuleException error) { throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict, error); }
            var movement = effect.Movement(Guid.NewGuid(), header.CompanyId);
            await StageTransferMovementAsync(movement, metadata, fence, token);
            dbContext.TransferDispatchCancellations.Add(new() { CompanyId = header.CompanyId, TransferId = id, MovementId = movement.Id,
                CancelledAtUtc = request.CancelledAtUtc, Reason = reason, LogisticsConfirmationVersion = logisticsConfirmationVersion,
                EDispatchConfirmationVersion = eDispatchConfirmationVersion, PayloadHash = BaseTransferHash(id, request),
                RecordedAtUtc = timeProvider.GetUtcNow(), RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId });
            header.Version = effect.TransferVersion; header.Status = (int)frame.Aggregate.Status; header.UpdatedAtUtc = timeProvider.GetUtcNow();
            await RequireFreshAuthorityAsync(fence, token); await dbContext.SaveChangesAsync(token);
            return await SaveBaseTransferAsync(await BaseTransferFrameAsync(header, token), BaseCancelCommand, request, metadata, fence, token);
        }, token);
    }
}
