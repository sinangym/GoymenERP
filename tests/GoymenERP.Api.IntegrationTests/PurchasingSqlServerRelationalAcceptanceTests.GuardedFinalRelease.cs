using System.Data.Common;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    // Actual native SQL command/audit/transaction; the current owner authority refusal is controlled.
    [SqlServerFact]
    public async Task Request_decision_final_commit_and_dispose_fences_withhold_success_and_preserve_original_receipt_once()
    {
        foreach (var phase in new[] { "commit", "dispose" })
        {
            await using var run = await Run.StartAsync();
            var id = await SubmittedRequestAsync(run, Owners.For(CompanyA), 100m);
            var before = await run.RequestCountsAsync(id);
            var probe = new PurchasingGuardedFinalReleaseProbe(phase);
            await using var writer = run.Store(CompanyA, probe);
            var envelope = run.Envelope("request-final-release-" + phase, actor: Manager);
            var hash = Hash("request-final-release-" + phase);
            Task Fence(CancellationToken _)
            {
                if (probe.Lost)
                {
                    Assert.Null(writer.Context.Database.CurrentTransaction);
                    throw new PurchasingServiceException(403, "forbidden");
                }
                return Task.CompletedTask;
            }
            probe.Armed = true;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                writer.Store.MutateRequestGuardedAsync(envelope, hash, PurchasingCommands.RequestApproveV1, id,
                    (request, _, now) => request.Approve(3, Manager, now), RequestApproved, Fence))).Status);
            Assert.True(probe.Lost); Assert.Null(writer.Context.Database.CurrentTransaction);
            var committed = await run.RequestCountsAsync(id);
            Assert.Equal((before.Requests, before.Lines, before.Attempts + 1, before.AuditEvents + 1, 4L), committed);
            probe.Lost = false;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                writer.Store.MutateRequestGuardedAsync(envelope, hash, PurchasingCommands.RequestApproveV1, id,
                    (_, _, _) => throw new InvalidOperationException("Replay must not mutate"), RequestApproved, Fence))).Status);
            Assert.Equal(committed, await run.RequestCountsAsync(id));
            probe.Armed = false; probe.Lost = false;
            var replay = await writer.Store.MutateRequestGuardedAsync(envelope with { CorrelationId = "SENTETIK-later" }, hash,
                PurchasingCommands.RequestApproveV1, id, (_, _, _) => throw new InvalidOperationException("Replay must not mutate"), RequestApproved, Fence);
            Assert.Equal((PurchasingWriteOutcome.Replayed, run.Correlation), (replay!.Outcome, replay.OriginalCorrelationId));
            Assert.Equal(committed, await run.RequestCountsAsync(id));
        }
    }

    [SqlServerFact]
    public async Task Normal_order_approval_final_commit_and_dispose_fences_preserve_one_source_share_and_original_receipt()
    {
        foreach (var phase in new[] { "commit", "dispose" })
        {
            await using var run = await Run.StartAsync();
            var (id, requestId) = await DraftOrderForDecisionFenceAsync(run);
            var before = await run.OrderCountsAsync(id);
            var sourcingBefore = await OrderFenceSourcingVersionAsync(run, requestId);
            var probe = new PurchasingGuardedFinalReleaseProbe(phase);
            await using var writer = run.Store(CompanyA, probe);
            var envelope = run.Envelope("order-final-release-" + phase, actor: OrderApprover);
            var hash = Hash("order-final-release-" + phase);
            Task Fence(CancellationToken _)
            {
                if (probe.Lost)
                {
                    Assert.Null(writer.Context.Database.CurrentTransaction);
                    throw new PurchasingServiceException(403, "forbidden");
                }
                return Task.CompletedTask;
            }
            probe.Armed = true;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                writer.Store.MutateOrderGuardedAsync(envelope, hash, PurchasingCommands.OrderApproveV1, id,
                    (order, now) => order.Approve(2, OrderApprover, now), Approved, Fence))).Status);
            Assert.True(probe.Lost); Assert.Null(writer.Context.Database.CurrentTransaction);
            var committed = await run.OrderCountsAsync(id);
            Assert.Equal((before.Orders, before.Lines, before.Attempts + 1, before.AuditEvents + 1, 3L), committed);
            Assert.Equal(sourcingBefore + 1, await OrderFenceSourcingVersionAsync(run, requestId));
            probe.Lost = false;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                writer.Store.MutateOrderGuardedAsync(envelope, hash, PurchasingCommands.OrderApproveV1, id,
                    (_, _) => throw new InvalidOperationException("Replay must not mutate"), Approved, Fence))).Status);
            Assert.Equal(committed, await run.OrderCountsAsync(id));
            probe.Armed = false; probe.Lost = false;
            var replay = await writer.Store.MutateOrderGuardedAsync(envelope with { CorrelationId = "SENTETIK-later" }, hash,
                PurchasingCommands.OrderApproveV1, id, (_, _) => throw new InvalidOperationException("Replay must not mutate"), Approved, Fence);
            Assert.Equal((PurchasingWriteOutcome.Replayed, run.Correlation), (replay!.Outcome, replay.OriginalCorrelationId));
            Assert.Equal(committed, await run.OrderCountsAsync(id));
            Assert.Equal(sourcingBefore + 1, await OrderFenceSourcingVersionAsync(run, requestId));
        }
    }

    private sealed class PurchasingGuardedFinalReleaseProbe(string phase) : DbTransactionInterceptor
    {
        public bool Armed, Lost;
        public void Disposed() { if (Armed && phase == "dispose") Lost = true; }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Armed && phase == "commit") Lost = true;
            return Task.CompletedTask;
        }
    }
}
