using System.Transactions;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Loss_and_overage_approval_commit_and_dispose_revocation_withhold_response_preserve_one_effect_and_original_replay()
    {
        await using var run = await Run.StartAsync();
        foreach (var overage in new[] { false, true })
        foreach (var phase in new[] { "commit", "dispose" })
        {
            var code = "SYN-RECEIPT-RELEASE-" + Guid.NewGuid().ToString("N");
            Guid transfer; Guid line; string version;
            if (overage)
            {
                var source = await ReceivedWithOverageAsync(run, code);
                transfer = source.TransferId; line = source.LineId; version = source.Received.Transfer.Version;
            }
            else
            {
                var source = await DispatchedLossTransferAsync(run, code);
                transfer = source.Plan.TransferId; line = source.LineId; version = "2";
                await LossRequestAsync(run, transfer, line, new(version, At.AddHours(2), LossRenewalExplanation), Metadata(run));
            }
            var beforeMovements = await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@p", ("@p", CompanyA));
            var metadata = LossChecker(run);
            var probe = new InventoryCountLossFinalReleaseProbe(phase) { Armed = true };
            await using var scope = run.Store(CompanyA, probe);
            Task Fence(CancellationToken _)
            {
                if (probe.Lost)
                {
                    Assert.Null(scope.DbContext.Database.CurrentTransaction);
                    throw new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden);
                }
                return Task.CompletedTask;
            }
            Task<InventoryTransferReceiptResultV1> Invoke(InventoryCommandMetadata input) => overage
                ? scope.Store.DecideOverageAsync(transfer, line, new(version, InventoryTransferDecisionKindV1.Approve, At.AddHours(3), OverageDecisionReason, 1), input, Fence)
                : scope.Store.DecideLossAsync(transfer, line, new(version, InventoryTransferDecisionKindV1.Approve, At.AddHours(3), "SENTETIK kayıp kararı", 1), input, Fence);
            Assert.Equal(403, (await Assert.ThrowsAsync<InventoryTransferException>(() => Invoke(metadata))).Status);
            Assert.True(probe.Lost); Assert.Null(scope.DbContext.Database.CurrentTransaction); Assert.False(scope.AuditWriter.HasPendingDrafts);
            var command = overage ? InventoryStore.DecideTransferOverageCommand : InventoryStore.DecideTransferLossCommand;
            var eventType = overage ? "inventory.transfer.overage-decided.v1" : "inventory.transfer.loss-decided.v1";
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE CommandName=@c AND TargetId=@p", ("@c", command), ("@p", transfer)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@e AND EntityId=@p", ("@e", eventType), ("@p", transfer.ToString("D"))));
            Assert.Equal(beforeMovements + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@p", ("@p", CompanyA)));
            probe.Lost = false;
            Assert.Equal(403, (await Assert.ThrowsAsync<InventoryTransferException>(() => Invoke(metadata))).Status);
            probe.Armed = false; probe.Lost = false;
            var replay = await Invoke(metadata with { CorrelationId = "SENTETIK-later" });
            Assert.True(replay.IsReplay); Assert.True(replay.CommandReceiptProven);
            Assert.Equal(metadata.CorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Commands WHERE CommandName=@c AND TargetId=@p", ("@c", command), ("@p", transfer)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@e AND EntityId=@p", ("@e", eventType), ("@p", transfer.ToString("D"))));
            Assert.Equal(beforeMovements + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE CompanyId=@p", ("@p", CompanyA)));
        }
    }

    // Real native loss requests, decisions, stock movement and audit; authority refusal is controlled.
    [SqlServerFact]
    public Task Loss_approval_post_save_revocation_rolls_back_the_actual_writeoff_receipt_and_audit() => AssertLossSafetyRollback(true);
    [SqlServerFact]
    public Task Loss_rejection_post_save_revocation_rolls_back_the_actual_decision_receipt_and_audit() => AssertLossSafetyRollback(false);

    private static async Task AssertLossSafetyRollback(bool approve)
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-FINAL-FENCE");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        var metadata = LossChecker(run);
        var body = LossSafetyBody(approve);
        var probe = new LossSafetySaveProbe(plan.TransferId);
        await using (var scope = run.Store(CompanyA, probe))
        {
            var refusal = await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.DecideLossAsync(plan.TransferId, line, body, metadata,
                _ => probe.Saved ? Task.FromException(new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden)) : Task.CompletedTask));
            Assert.Equal(403, refusal.Status); Assert.True(probe.Saved);
            Assert.Empty(scope.DbContext.ChangeTracker.Entries()); Assert.False(scope.AuditWriter.HasPendingDrafts);
            Assert.Null(scope.DbContext.Database.CurrentTransaction);
        }
        await AssertLossSafetyAbsent(run, plan.TransferId);
        var decided = await LossDecisionAsync(run, plan.TransferId, line, body, metadata);
        Assert.Equal(approve ? "Approved" : "Rejected", Assert.Single(decided.Facts.Losses).Status);
        Assert.Equal(approve ? "3" : "2", decided.Transfer.Version);
        var replay = await LossDecisionAsync(run, plan.TransferId, line, body, metadata);
        Assert.True(replay.IsReplay);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(decided),
            System.Text.Json.JsonSerializer.Serialize(replay with { IsReplay = false }));
    }

    [SqlServerFact]
    public async Task Loss_pre_save_revocation_discards_real_audit_drafts_and_same_context_retry_has_no_audit_ghost()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-STAGED-FENCE");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        await using var scope = run.Store(CompanyA); var metadata = LossChecker(run); var body = LossSafetyBody(true);
        await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.DecideLossAsync(plan.TransferId, line, body, metadata,
            _ => scope.AuditWriter.HasPendingDrafts ? Task.FromException(new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden)) : Task.CompletedTask));
        Assert.False(scope.AuditWriter.HasPendingDrafts); Assert.Empty(scope.DbContext.ChangeTracker.Entries());
        await AssertLossSafetyAbsent(run, plan.TransferId);
        var retry = await scope.Store.DecideLossAsync(plan.TransferId, line, body, metadata, Authorized);
        Assert.False(retry.IsReplay); Assert.False(scope.AuditWriter.HasPendingDrafts);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'inventory.transfer.loss-decided.v1' AND EntityId=@p", ("@p", plan.TransferId.ToString("D"))));
    }

    [SqlServerFact]
    public async Task Loss_save_concurrency_without_a_winner_uses_two_clean_boundaries_and_never_retries_the_mutation_or_writes_a_conflict_receipt()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-SAVE-RACE");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        var probe = new LossSafetySaveProbe(plan.TransferId) { Concurrency = true };
        await using var scope = run.Store(CompanyA, probe); var scopes = new HashSet<Guid>();
        Task Fence(CancellationToken _)
        {
            if (scope.DbContext.Database.CurrentTransaction is { } active) scopes.Add(active.TransactionId);
            return Task.CompletedTask;
        }
        var refusal = await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.DecideLossAsync(plan.TransferId, line,
            LossSafetyBody(true), LossChecker(run), Fence));
        Assert.Equal((409, InventoryTransferCodesV1.ConcurrentChange), (refusal.Status, refusal.Code));
        Assert.Equal(1, probe.SaveAttempts); Assert.Equal(2, scopes.Count);
        Assert.False(scope.AuditWriter.HasPendingDrafts); Assert.Empty(scope.DbContext.ChangeTracker.Entries());
        await AssertLossSafetyAbsent(run, plan.TransferId);
    }

    [SqlServerFact]
    public async Task Loss_save_race_reads_a_real_winning_native_receipt_only_after_the_failed_owner_has_rolled_back()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-NATIVE-WINNER");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        var probe = new LossSafetySaveProbe(plan.TransferId) { Concurrency = true };
        await using var scope = run.Store(CompanyA, probe);
        var metadata = LossChecker(run); var body = LossSafetyBody(true);
        Guid? firstTransaction = null; var winnerRecorded = false;
        async Task Fence(CancellationToken _)
        {
            if (scope.DbContext.Database.CurrentTransaction is not { } active) return; // Final response fence is outside the completed transaction.
            var current = active.TransactionId;
            firstTransaction ??= current;
            if (current != firstTransaction && !winnerRecorded)
            {
                // Controlled scheduling at the new read-only scope's first fence, after loser cleanup.
                // The winner is a real native command on another real context, not a seeded command row.
                Assert.Empty(scope.DbContext.ChangeTracker.Entries()); Assert.False(scope.AuditWriter.HasPendingDrafts);
                winnerRecorded = true;
                var winner = await LossDecisionAsync(run, plan.TransferId, line, body, metadata);
                Assert.False(winner.IsReplay);
            }
        }
        var answer = await scope.Store.DecideLossAsync(plan.TransferId, line, body, metadata, Fence);
        Assert.True(winnerRecorded); Assert.True(answer.IsReplay); Assert.Equal(1, probe.SaveAttempts);
        Assert.Equal("Approved", Assert.Single(answer.Facts.Losses).Status);
        Assert.False(scope.AuditWriter.HasPendingDrafts);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferLossDecisions WHERE TransferId=@p", ("@p", plan.TransferId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'inventory.transfer.loss-decided.v1' AND EntityId=@p", ("@p", plan.TransferId.ToString("D"))));
    }

    [SqlServerFact]
    public async Task Loss_matching_native_key_replay_is_refused_after_read_when_the_fresh_authority_is_lost()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-REPLAY-FENCE");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        var metadata = LossChecker(run); var body = LossSafetyBody(true);
        await LossDecisionAsync(run, plan.TransferId, line, body, metadata);
        await using var scope = run.Store(CompanyA); var fences = 0;
        await Assert.ThrowsAsync<InventoryTransferException>(() => scope.Store.ReplayDecideLossAsync(plan.TransferId, line, body, metadata,
            _ => ++fences == 3 ? Task.FromException(new InventoryTransferException(403, InventoryTransferCodesV1.Forbidden)) : Task.CompletedTask));
        Assert.Equal(3, fences); Assert.False(scope.AuditWriter.HasPendingDrafts);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferLossDecisions WHERE TransferId=@p", ("@p", plan.TransferId)));
    }

    [SqlServerFact]
    public async Task Loss_decision_and_replay_entry_refusals_preserve_actual_caller_transactions_changes_and_pending_audit()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-ENTRY-FENCE");
        foreach (var replay in new[] { false, true })
        foreach (var boundary in new[] { "missing-writer", "borrowed", "dirty", "audit", "ambient" })
        {
            await using var scope = run.Store(CompanyA);
            var owner = boundary == "missing-writer"
                ? new InventoryStore(scope.DbContext, scope.CompanyContext, scope.AuditCollector, new InventoryKilogramScale(null!), TimeProvider.System)
                : scope.Store;
            await using var borrowed = boundary == "borrowed" ? await scope.DbContext.Database.BeginTransactionAsync() : null;
            var row = boundary == "dirty" ? await scope.DbContext.Transfers.SingleAsync(x => x.Id == plan.TransferId) : null;
            if (row is not null) row.UpdatedAtUtc = At.AddDays(1);
            if (boundary is "audit" or "missing-writer") scope.AuditCollector.Enqueue(LossSafetyCallerDraft(run));
            using var ambient = boundary == "ambient" ? new TransactionScope(TransactionScopeAsyncFlowOption.Enabled) : null;
            var callerAmbient = Transaction.Current; var called = false;
            Task Fence(CancellationToken _) { called = true; return Task.CompletedTask; }
            async Task Invoke()
            {
                if (replay) await owner.ReplayDecideLossAsync(plan.TransferId, line, LossSafetyBody(true), LossChecker(run), Fence);
                else await owner.DecideLossAsync(plan.TransferId, line, LossSafetyBody(true), LossChecker(run), Fence);
            }
            if (boundary == "missing-writer") Assert.Equal(503, (await Assert.ThrowsAsync<InventoryTransferException>(Invoke)).Status);
            else await Assert.ThrowsAsync<InvalidOperationException>(Invoke);
            Assert.False(called);
            if (borrowed is not null) Assert.Same(borrowed, scope.DbContext.Database.CurrentTransaction);
            if (row is not null) Assert.Equal(EntityState.Modified, scope.DbContext.Entry(row).State);
            if (boundary is "audit" or "missing-writer") { Assert.True(scope.AuditWriter.HasPendingDrafts); scope.AuditWriter.DiscardPending(); }
            if (boundary == "ambient") Assert.Same(callerAmbient, Transaction.Current);
        }
    }

    [SqlServerFact]
    public async Task Loss_existing_real_audit_writer_flushes_unattached_drafts_in_the_owned_transaction_before_commit()
    {
        await using var run = await Run.StartAsync();
        var (plan, line) = await DispatchedLossTransferAsync(run, "SYN-LOSS-AUDIT-FALLBACK");
        await LossRequestAsync(run, plan.TransferId, line, new("2", At.AddHours(2), LossRenewalExplanation), Metadata(run));
        await using var scope = run.Store(CompanyA); await using var raw = run.Context(CompanyA);
        var owner = new InventoryStore(raw, scope.CompanyContext, scope.AuditCollector, new InventoryKilogramScale(null!), TimeProvider.System,
            lossDecisionAuditWriter: scope.AuditWriter);
        var result = await owner.DecideLossAsync(plan.TransferId, line, LossSafetyBody(false), LossChecker(run), Authorized);
        Assert.Equal("Rejected", Assert.Single(result.Facts.Losses).Status); Assert.False(scope.AuditWriter.HasPendingDrafts);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'inventory.transfer.loss-decided.v1' AND EntityId=@p", ("@p", plan.TransferId.ToString("D"))));
    }

    private static DecideInventoryTransferLossV1 LossSafetyBody(bool approve) => new("2",
        approve ? InventoryTransferDecisionKindV1.Approve : InventoryTransferDecisionKindV1.Reject,
        At.AddHours(3), "SYNTHETIC native loss decision", 1);
    private static async Task AssertLossSafetyAbsent(Run run, Guid transferId)
    {
        await using var db = run.Context(CompanyA);
        Assert.Equal(2L, (await db.Transfers.SingleAsync(x => x.Id == transferId)).Version);
        Assert.Empty(await db.TransferLossDecisions.Where(x => x.TransferId == transferId).ToListAsync());
        Assert.Empty(await db.Commands.Where(x => x.CommandName == InventoryStore.DecideTransferLossCommand).ToListAsync());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'inventory.transfer.loss-decided.v1' AND EntityId=@p", ("@p", transferId.ToString("D"))));
    }
    private static AuditEventDraft LossSafetyCallerDraft(Run run) => new(CompanyA, "inventory.transfer.loss-decided.v1",
        "Inventory.Transfer", Guid.NewGuid().ToString("D"), "DecideLoss", 2, 3, AuditActorTypes.User, run.Actor.ToString("D"),
        "synthetic.inventory.test-write", ["SYNTHETIC-INVENTORY-TEST"], "{}", "{}", "Caller-owned draft", null,
        AuditAiInvolvement.None, null, "Web", null, null, run.Correlation, null, "caller-owned");
    private sealed class LossSafetySaveProbe(Guid transferId) : SaveChangesInterceptor
    {
        public bool Saved; public bool Concurrency; public int SaveAttempts;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken token = default)
        {
            if (data.Context is InventoryDbContext db && db.ChangeTracker.Entries<InventoryTransferLossDecisionRow>().Any(x => x.Entity.TransferId == transferId))
            { SaveAttempts++; if (Concurrency) throw new DbUpdateConcurrencyException("Synthetic first-save concurrency."); }
            return ValueTask.FromResult(result);
        }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data, int result, CancellationToken token = default)
        { if (data.Context is InventoryDbContext db && db.ChangeTracker.Entries<InventoryTransferLossDecisionRow>().Any(x => x.Entity.TransferId == transferId)) Saved = true;
          return ValueTask.FromResult(result); }
    }
}
