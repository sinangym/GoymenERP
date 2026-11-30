using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCashAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Work_cash_decision_reuses_the_real_owner_transaction_receipt_and_audit_without_a_second_money_event()
    {
        await using var run = await Run.StartAsync();
        Guid id;
        await using (var maker = run.Open(CompanyA, Proposer))
            id = (await maker.Accounts.ProposeAsync(maker.Context, Key("wp8-propose"), new("SENTETIK WP8", Currency), default)).Resource!.Id;
        var execution = new WorkDecisionExecutionFenceV1(); var authority = new WorkDecisionAuthorityV1(new WorkAllowedAuthority(), execution);
        var reader = new WorkDelegationStub();
        await using (var owner = run.OpenWithPermissions(CompanyA, Approver, new WorkAuthorityBridge(authority), new SyntheticCandidates()))
        {
            var host = WorkHost(owner, authority, execution, reader);
            var preview = await host.PreviewAsync("finance.cash-account.v1", id, default);
            Assert.Equal((true, "1"), (preview.Pending, preview.SourceVersion));
            var first = await host.DecideAsync(preview.Kind, id, new("1", true, null), "wp8-approve", default);
            Assert.False(first.Replayed); Assert.Equal("Approved", first.State);
        }
        // A fresh request / owner context reaches its durable receipt after the pending item disappeared.
        await using (var owner = run.OpenWithPermissions(CompanyA, Approver, new WorkAuthorityBridge(authority), new SyntheticCandidates()))
        {
            var host = WorkHost(owner, authority, execution, reader);
            Assert.False((await host.PreviewAsync("finance.cash-account.v1", id, default)).Pending);
            var replay = await host.DecideAsync("finance.cash-account.v1", id, new("1", true, null), "wp8-approve", default);
            Assert.True(replay.Replayed); Assert.Equal(run.Correlation, replay.OriginalCorrelationId);
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.cash-account.approved.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        await using var foreign = run.Open(CompanyB, Approver);
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() => WorkHost(foreign, authority, execution, reader)
            .PreviewAsync("finance.cash-account.v1", id, default));
        Assert.Equal(404, error.Status);
    }

    [SqlServerFact]
    public async Task Work_delegation_revoke_waits_for_native_cash_lease_then_commits_and_replays_once_after_release()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeDelegationProof.CreateAsync(run);
        Guid id;
        await using (var maker = run.Open(CompanyA, Proposer))
            id = (await maker.Accounts.ProposeAsync(maker.Context, Key("wp8-propose"), new("SENTETIK WP8", Currency), default)).Resource!.Id;
        var revoke = new WorkRevokeAfterFlush(async () =>
        {
            await using var blocked = await proof.OpenRevokeScopeAsync(boundedLockWait: true, "SENTETIK-revoke-original");
            var error = await Assert.ThrowsAsync<WorkDelegationException>(() => blocked.Service.RevokeAsync(proof.Id,
                new("1", "SENTETIK return"), new("wp8-revoke", "SENTETIK-revoke-original", null)));
            Assert.Equal(409, error.Status); Assert.Equal(WorkDelegationCodesV1.Concurrent, error.Code);
            Assert.True(blocked.Observer.BlockedOnDelegationUpdate); // Actual SQL1222 on this exact native UPDATE, not a boolean reader.
            Assert.False(blocked.Database.ChangeTracker.HasChanges());
            Assert.False(blocked.Audit.HasPendingDrafts);
        });
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates(), revoke))
        {
            var first = await proof.Host(owner).DecideAsync("finance.cash-account.v1", id,
                new("1", true, null, proof.Id), "wp8-approved-before-revoke", default);
            Assert.False(first.Replayed); Assert.Equal("Approved", first.State); Assert.True(revoke.Flushed);
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.CashAccounts WHERE Id=@id", ("@id", id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.cash-account.approved.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.CollaborationAttempts"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'work.delegation.revoked.v1'"));
        // The failed blocked attempt retained no key or audit. The SAME native revoke body/key succeeds only after release.
        await using (var released = await proof.OpenRevokeScopeAsync(boundedLockWait: false, "SENTETIK-revoke-original"))
        {
            var first = await released.Service.RevokeAsync(proof.Id, new("1", "SENTETIK return"),
                new("wp8-revoke", "SENTETIK-revoke-original", null));
            Assert.False(first.Replayed); Assert.Equal("2", first.Delegation.Version);
            Assert.Equal(proof.Sender, first.Delegation.RevokedByUserId);
        }
        await using (var restarted = await proof.OpenRevokeScopeAsync(boundedLockWait: false, "SENTETIK-revoke-retry"))
        {
            var replay = await restarted.Service.RevokeAsync(proof.Id, new("1", "SENTETIK return"),
                new("wp8-revoke", "SENTETIK-revoke-retry", null));
            Assert.True(replay.Replayed); Assert.Equal("SENTETIK-revoke-original", replay.OriginalCorrelationId);
            Assert.Equal(proof.Id, replay.Delegation.Id); Assert.Equal("2", replay.Delegation.Version);
        }
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates()))
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => proof.Host(owner).DecideAsync(
                "finance.cash-account.v1", id, new("1", true, null, proof.Id), "wp8-approved-before-revoke", default))).Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM work.CollaborationAttempts"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'work.delegation.revoked.v1'"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    private static WorkDecisionHostV1 WorkHost(Scope owner, IErpAuthorityRevalidationService authority,
        WorkDecisionExecutionFenceV1 execution, IWorkDelegationReaderV1 reader)
    {
        var company = new CompanyContext(); company.Set(owner.Context.CompanyId);
        var user = new FixedCurrentUser(owner.Context.ActorId, owner.Context.CompanyId);
        var correlation = new CorrelationContext(); correlation.Set(owner.Context.CorrelationId, null, "api", null, null);
        var source = new FinanceCashAccountWorkInboxSourceV1(owner.Database, new FinanceWorkInboxFence(company, user, authority));
        return new(company, user, correlation, authority, [source], reader, execution, owner.Accounts, new WorkUnusedInventory());
    }
    /// <summary>SENTETIK authority and delegation seams; not actual user/role or WP3 persistence acceptance.</summary>
    private sealed class WorkAllowedAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
            => Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }
    private sealed class WorkAuthorityBridge(IErpAuthorityRevalidationService authority) : IFinancePermissionPort
    {
        public async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken)
            => (await authority.RevalidatePermissionScopeAsync(ErpPermissions.FinanceCashAccountApprove, context.CompanyId, cancellationToken)).IsGranted
                ? PermissionDecision.Allowed : PermissionDecision.Denied;
    }
    private sealed class WorkDelegationStub : IWorkDelegationReaderV1
    {
        public bool Allowed = true;
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken cancellationToken = default)
            => Task.FromResult<WorkDelegationViewV1?>(Allowed ? new(id, CompanyA, item.Kind, ErpPermissions.FinanceCashAccountApprove,
                Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), "1", Guid.NewGuid(),
                DateTimeOffset.UtcNow, "SENTETIK", null, null, null) : null);
    }
    private sealed class WorkRevokeAfterFlush(Func<Task> revoke) : SaveChangesInterceptor
    {
        public bool Flushed;
        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        { Flushed = true; await revoke(); return result; }
    }
    private sealed class WorkUnusedInventory : IInventoryOpeningCostCommandV1
    {
        public Task<InventoryOpeningCostResultV1> SubmitAsync(SubmitInventoryOpeningCostV1 request, InventoryCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<InventoryOpeningCostResultV1> DecideAsync(Guid id, DecideInventoryOpeningCostV1 request, InventoryCommandMetadata metadata, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
