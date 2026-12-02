using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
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

    [SqlServerFact]
    public async Task Request_owned_entry_refuses_dirty_audit_borrowed_and_ambient_caller_work_before_normal_and_replay_callbacks()
    {
        await RequestOwnedEntryCasesAsync(afterAuthority: false);
    }

    [SqlServerFact]
    public async Task Request_first_authority_await_cannot_adopt_or_clear_new_caller_work_before_normal_or_replay()
    {
        await RequestOwnedEntryCasesAsync(afterAuthority: true);
    }

    private static async Task RequestOwnedEntryCasesAsync(bool afterAuthority)
    {
        await using var run = await Run.StartAsync();
        foreach (var command in new[] { PurchasingCommands.RequestApproveV1, PurchasingCommands.RequestRejectV1, PurchasingCommands.RequestWithdrawV1 })
        {
            var id = await SubmittedRequestAsync(run, Owners.For(CompanyA), 100m, command);
            var actor = command == PurchasingCommands.RequestWithdrawV1 ? run.Actor : Manager;
            var recordedKey = "owned-recorded-" + command;
            var audit = command == PurchasingCommands.RequestApproveV1 ? RequestApproved
                : command == PurchasingCommands.RequestRejectV1 ? RequestRejected : RequestWithdrawn;
            await using (var seed = run.Store(CompanyA))
                await seed.Store.MutateRequestGuardedAsync(run.Envelope(recordedKey, actor: actor), Hash(recordedKey), command, id,
                    (request, facts, now) =>
                    {
                        if (command == PurchasingCommands.RequestApproveV1) request.Approve(3, actor, now);
                        else if (command == PurchasingCommands.RequestRejectV1) request.Reject(3, actor, "SENTETIK", facts.HasApprovedOrder, now);
                        else request.Withdraw(3, actor, "SENTETIK", facts.HasApprovedOrder, now);
                    }, audit, _ => Task.CompletedTask);
            var before = await run.RequestCountsAsync(id);
            foreach (var mode in afterAuthority ? new[] { "dirty", "audit", "borrowed" } : new[] { "dirty", "audit", "borrowed", "ambient" })
            foreach (var key in new[] { "owned-new-" + command, recordedKey })
            {
                await using var caller = run.Store(CompanyA);
                var tracked = await caller.Context.Requests.SingleAsync(row => row.Id == id);
                var original = tracked.UpdatedAtUtc;
                await using var auditScope = run.Factory.Services.CreateAsyncScope();
                var company = auditScope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
                var collector = auditScope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
                var writer = auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                var store = new PurchasingStore(caller.Context, company, collector, TimeProvider.System, decisionAuditWriter: writer);
                IDbContextTransaction? borrowed = null;
                using var ambient = mode == "ambient" ? new System.Transactions.TransactionScope(System.Transactions.TransactionScopeAsyncFlowOption.Enabled) : null;
                var ambientTransaction = System.Transactions.Transaction.Current;
                async Task StageCallerWork()
                {
                    if (mode == "dirty") tracked.UpdatedAtUtc = original.AddMinutes(1);
                    if (mode == "audit") collector.Enqueue(OrderFencePendingAudit(run, id));
                    if (mode == "borrowed") borrowed = await caller.Context.Database.BeginTransactionAsync();
                }
                try
                {
                    if (!afterAuthority) await StageCallerWork();
                    var fences = 0; var mutations = 0;
                    var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => store.MutateRequestGuardedAsync(
                        run.Envelope(key, actor: actor), Hash(key), command, id, (_, _, _) => mutations++, audit,
                        async _ => { fences++; if (afterAuthority) await StageCallerWork(); }));
                    Assert.Equal((503, "service_unavailable"), (denied.Status, denied.Code));
                    Assert.Equal(afterAuthority ? 1 : 0, fences); Assert.Equal(0, mutations);
                    Assert.Same(tracked, Assert.Single(caller.Context.ChangeTracker.Entries()).Entity);
                    Assert.Equal(mode == "dirty" ? EntityState.Modified : EntityState.Unchanged, caller.Context.Entry(tracked).State);
                    Assert.Equal(mode == "dirty" ? original.AddMinutes(1) : original, tracked.UpdatedAtUtc);
                    Assert.Equal(original, caller.Context.Entry(tracked).Property(row => row.UpdatedAtUtc).OriginalValue);
                    Assert.Equal(mode == "audit", writer.HasPendingDrafts);
                    Assert.Same(borrowed, caller.Context.Database.CurrentTransaction);
                    if (mode == "ambient") Assert.Same(ambientTransaction, System.Transactions.Transaction.Current);
                }
                finally
                {
                    if (borrowed is not null) { await borrowed.RollbackAsync(); await borrowed.DisposeAsync(); }
                    writer.DiscardPending(); // Only this caller disposes its own pending audit.
                }
            }
            await using (var clean = run.Store(CompanyA))
            {
                var replay = await clean.Store.MutateRequestGuardedAsync(run.Envelope(recordedKey, actor: actor) with { CorrelationId = "SENTETIK-later" },
                    Hash(recordedKey), command, id, (_, _, _) => throw new InvalidOperationException("Replay must not mutate"), audit, _ => Task.CompletedTask);
                Assert.Equal((PurchasingWriteOutcome.Replayed, run.Correlation), (replay!.Outcome, replay.OriginalCorrelationId));
            }
            Assert.Equal(before, await run.RequestCountsAsync(id));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=N'purchasing.synthetic-caller.v1'", ("@id", id.ToString("D"))));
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
