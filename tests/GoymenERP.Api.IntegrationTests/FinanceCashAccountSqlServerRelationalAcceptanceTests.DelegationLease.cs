using System.Data.Common;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Work.Infrastructure.ApprovalFollowUp;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Identity.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCashAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_delegation_read_lease_blocks_revoke_and_both_actors_grant_writes_through_cash_commit_then_releases_for_original_replay()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeDelegationProof.CreateAsync(run);
        Guid id;
        await using (var maker = run.Open(CompanyA, Proposer))
            id = (await maker.Accounts.ProposeAsync(maker.Context, Key("lease-propose"), new("SENTETIK lease", Currency), default)).Resource!.Id;
        var checkedLocks = 0;
        var callback = new NativeLeaseCommitted(async () =>
        {
            foreach (var sql in new[]
            {
                "UPDATE work.ApprovalDelegations SET Reason=Reason WHERE Id=@delegation",
                "UPDATE [identity].Users SET IsActive=IsActive WHERE Id=@sender",
                "UPDATE [identity].Users SET IsActive=IsActive WHERE Id=@target",
                "UPDATE [identity].Roles SET IsActive=IsActive WHERE Id=@senderRole",
                "UPDATE [identity].Roles SET IsActive=IsActive WHERE Id=@targetRole",
                "DELETE FROM [identity].RolePermissions WHERE RoleId=@senderRole",
                "DELETE FROM [identity].RolePermissions WHERE RoleId=@targetRole",
                "INSERT [identity].RolePermissions(RoleId,PermissionCode) VALUES(@senderRole,@extraPermission)",
                "INSERT [identity].RolePermissions(RoleId,PermissionCode) VALUES(@targetRole,@extraPermission)",
                "UPDATE [identity].RoleAssignments SET Version=Version WHERE UserId=@sender",
                "UPDATE [identity].RoleAssignments SET Version=Version WHERE UserId=@target",
                "DELETE FROM [identity].RoleAssignmentScopes WHERE RoleAssignmentId IN (SELECT Id FROM [identity].RoleAssignments WHERE UserId=@sender)",
                "DELETE FROM [identity].RoleAssignmentScopes WHERE RoleAssignmentId IN (SELECT Id FROM [identity].RoleAssignments WHERE UserId=@target)"
            })
            {
                await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SET LOCK_TIMEOUT 100; " + sql;
                command.Parameters.AddWithValue("@delegation", proof.Id);
                command.Parameters.AddWithValue("@sender", proof.Sender);
                command.Parameters.AddWithValue("@target", proof.Target);
                command.Parameters.AddWithValue("@senderRole", proof.SenderRole);
                command.Parameters.AddWithValue("@targetRole", proof.TargetRole);
                command.Parameters.AddWithValue("@extraPermission", ErpPermissions.OrganizationContextRead);
                Assert.Equal(1222, (await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number);
                checkedLocks++;
            }
        });
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates(), callback))
        {
            var first = await proof.Host(owner).DecideAsync("finance.cash-account.v1", id, new("1", true, null, proof.Id), "lease-approve", default);
            Assert.False(first.Replayed); Assert.Equal("Approved", first.State);
        }
        Assert.Equal(13, checkedLocks);
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates()))
        {
            var replay = await proof.Host(owner).DecideAsync("finance.cash-account.v1", id, new("1", true, null, proof.Id), "lease-approve", default);
            Assert.True(replay.Replayed); Assert.Equal(run.Correlation, replay.OriginalCorrelationId);
        }
        // After high-level cleanup those exact authority rows are writable, not held by a leaked lease.
        await using (var connection = new SqlConnection(run.Factory.DatabaseConnectionString))
        {
            await connection.OpenAsync(); await using var command = connection.CreateCommand();
            command.CommandText = "SET LOCK_TIMEOUT 1000; UPDATE [identity].Users SET IsActive=0 WHERE Id=@sender";
            command.Parameters.AddWithValue("@sender", proof.Sender);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates()))
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => proof.Host(owner).DecideAsync(
                "finance.cash-account.v1", id, new("1", true, null, proof.Id), "lease-approve", default))).Status);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.cash-account.approved.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Native_delegation_expiry_after_cash_commit_withholds_result_keeps_receipt_and_restored_same_key_replays_once()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeDelegationProof.CreateAsync(run);
        Guid id;
        await using (var maker = run.Open(CompanyA, Proposer))
            id = (await maker.Accounts.ProposeAsync(maker.Context, Key("lease-expire-propose"), new("SENTETIK expiry", Currency), default)).Resource!.Id;
        var before = proof.Clock.Now;
        var expire = new NativeLeaseCommitted(() => { proof.Clock.Now = before.AddHours(2); return Task.CompletedTask; });
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates(), expire))
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => proof.Host(owner).DecideAsync(
                "finance.cash-account.v1", id, new("1", true, null, proof.Id), "lease-expire", default))).Status);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        proof.Clock.Now = before; // Controlled clock only; no historical row or native receipt is changed.
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates()))
            Assert.True((await proof.Host(owner).DecideAsync("finance.cash-account.v1", id,
                new("1", true, null, proof.Id), "lease-expire", default)).Replayed);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.cash-account.approved.v1'"));
    }

    [SqlServerFact]
    public async Task Native_delegation_expiry_after_cash_save_rolls_back_state_attempt_and_audit_and_same_key_can_retry()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeDelegationProof.CreateAsync(run);
        Guid id;
        await using (var maker = run.Open(CompanyA, Proposer))
            id = (await maker.Accounts.ProposeAsync(maker.Context, Key("lease-rollback-propose"), new("SENTETIK rollback", Currency), default)).Resource!.Id;
        var before = proof.Clock.Now;
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates(), new NativeLeaseSaved(() => proof.Clock.Now = before.AddHours(2))))
            Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => proof.Host(owner).DecideAsync(
                "finance.cash-account.v1", id, new("1", true, null, proof.Id), "lease-rollback", default))).Status);
        Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM finance.CashAccounts WHERE Id=@id", ("@id", id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.cash-account.approved.v1'"));
        proof.Clock.Now = before;
        await using (var owner = run.OpenWithPermissions(CompanyA, proof.Target.ToString("D"),
            new WorkAuthorityBridge(proof.Authority), new SyntheticCandidates()))
            Assert.False((await proof.Host(owner).DecideAsync("finance.cash-account.v1", id,
                new("1", true, null, proof.Id), "lease-rollback", default)).Replayed);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashAccountCommands"));
    }

    private sealed class NativeLeaseSaved(Action action) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        { action(); return ValueTask.FromResult(result); }
    }
    private sealed class NativeLeaseCommitted(Func<Task> action) : DbTransactionInterceptor
    {
        public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) => await action();
    }
    private sealed class NativeLeaseClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class NativeDelegationProof : IAsyncDisposable
    {
        private readonly Run run;
        private readonly CompanyContext company = new();
        private readonly CorrelationContext correlation = new();
        private readonly WorkDecisionExecutionFenceV1 execution = new();
        private IdentityDbContext identity = null!;
        public readonly Guid Id = Guid.NewGuid(), Sender = Guid.NewGuid(), Target = Guid.NewGuid();
        public readonly Guid SenderRole = Guid.NewGuid(), TargetRole = Guid.NewGuid();
        public readonly NativeLeaseClock Clock = new();
        public WorkDecisionAuthorityV1 Authority = null!;
        private NativeDelegationProof(Run run)
        { this.run = run; company.Set(CompanyA); correlation.Set(run.Correlation, null, "api", null, null); }
        public static async Task<NativeDelegationProof> CreateAsync(Run run)
        {
            var value = new NativeDelegationProof(run);
            value.identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString).Options, value.company);
            foreach (var pair in new[] { (value.Sender, value.SenderRole), (value.Target, value.TargetRole) })
            {
                value.identity.Users.Add(new UserAccount(pair.Item1, "SENTETIK lease " + pair.Item1.ToString("N"), null));
                var role = new RoleDefinition(pair.Item2, "LEASE-" + pair.Item2.ToString("N"), "SENTETIK lease", false);
                role.AddPermission(ErpPermissions.FinanceCashAccountApprove);
                var assignment = new RoleAssignment(Guid.NewGuid(), pair.Item1, role.Id, CompanyA, value.Clock.Now.AddDays(-1), null, null);
                assignment.AddScope(AccessScopeType.Company, CompanyA);
                value.identity.Roles.Add(role); value.identity.RoleAssignments.Add(assignment);
            }
            await value.identity.SaveChangesAsync(); value.identity.ChangeTracker.Clear();
            await using var work = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(
                run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)).Options, value.company);
            await work.Database.MigrateAsync();
            // Only immutable fixture setup; decision execution reads the actual SQL row and native Identity owner.
            work.Delegations.Add(new WorkDelegationRow { CompanyId = CompanyA, Id = value.Id,
                Kind = "finance.cash-account.v1", ApproverPermission = ErpPermissions.FinanceCashAccountApprove,
                DelegatorUserId = value.Sender, DelegateUserId = value.Target, StartsAtUtc = value.Clock.Now.AddMinutes(-1),
                EndsAtUtc = value.Clock.Now.AddHours(1), Version = 1, RecordedByUserId = value.Sender,
                RecordedAtUtc = value.Clock.Now.AddMinutes(-1), Reason = "SENTETIK lease" });
            await work.SaveChangesAsync();
            value.Authority = new WorkDecisionAuthorityV1(new ErpAuthorizationService(value.identity,
                new FixedCurrentUser(value.Target.ToString("D"), CompanyA)), value.execution);
            return value;
        }
        public WorkDecisionHostV1 Host(Scope owner)
        {
            var user = new FixedCurrentUser(Target.ToString("D"), CompanyA);
            var source = new FinanceCashAccountWorkInboxSourceV1(owner.Database, new FinanceWorkInboxFence(company, user, Authority));
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["DB_PROVIDER"] = "SqlServer", ["DB_CONNECTION_STRING"] = run.Factory.DatabaseConnectionString }).Build();
            return new WorkDecisionHostV1(company, user, correlation, Authority, [source], new WorkDelegationStub(), execution,
                owner.Accounts, new WorkUnusedInventory(), delegationLeases: new WorkDecisionDelegationLeaseFactoryV1(configuration,
                    company, user, correlation, Options.Create(new WorkDelegationOptionsV1 { Enabled = true }), Clock, owner.Database));
        }
        public async Task<NativeRevokeScope> OpenRevokeScopeAsync(bool boundedLockWait, string correlationId)
        {
            var scope = run.Factory.Services.CreateAsyncScope();
            var scopedCompany = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); scopedCompany.Set(CompanyA);
            var user = new FixedCurrentUser(Sender.ToString("D"), CompanyA);
            var scopedIdentity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString).Options, scopedCompany);
            var observer = new NativeRevokeLockObserver();
            // LOCK_TIMEOUT is confined to this nonpooled test session. No global pool/session setting leaks.
            var isolatedConnection = new SqlConnectionStringBuilder(run.Factory.DatabaseConnectionString) { Pooling = false }.ConnectionString;
            // One statement per save command, so a lock timeout is attributable to the exact native statement. The
            // revoke still runs in the service's single Serializable transaction; batching is only transport.
            var work = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(isolatedConnection,
                sql => sql.MaxBatchSize(1)).AddInterceptors(observer).Options, scopedCompany);
            try
            {
                await work.Database.OpenConnectionAsync();
                await work.Database.ExecuteSqlRawAsync(boundedLockWait ? "SET LOCK_TIMEOUT 100;" : "SET LOCK_TIMEOUT 1000;");
                var authority = new ErpAuthorizationService(scopedIdentity, user);
                var source = new FinanceCashAccountWorkInboxSourceV1(scope.ServiceProvider.GetRequiredService<FinanceDbContext>(),
                    new FinanceWorkInboxFence(scopedCompany, user, authority));
                var audit = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                var nativeCorrelation = new CorrelationContext(); nativeCorrelation.Set(correlationId, null, SourceChannels.Web, null, null);
                var service = new WorkDelegationServiceV1(work, scopedCompany, user, authority,
                    new NativeLeaseHolders(scopedIdentity, scopedCompany, Clock), [source],
                    scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(), audit, nativeCorrelation,
                    Options.Create(new WorkDelegationOptionsV1 { Enabled = true }), Clock);
                return new NativeRevokeScope(scope, work, scopedIdentity, service, audit, observer);
            }
            catch { await work.DisposeAsync(); await scopedIdentity.DisposeAsync(); await scope.DisposeAsync(); throw; }
        }
        public async ValueTask DisposeAsync() => await identity.DisposeAsync();
    }
    private sealed class NativeRevokeScope(AsyncServiceScope scope, WorkDbContext database, IdentityDbContext identity,
        WorkDelegationServiceV1 service, IAuditTransactionWriterV1 audit, NativeRevokeLockObserver observer) : IAsyncDisposable
    {
        public WorkDbContext Database => database;
        public WorkDelegationServiceV1 Service => service;
        public IAuditTransactionWriterV1 Audit => audit;
        public NativeRevokeLockObserver Observer => observer;
        public async ValueTask DisposeAsync()
        { await database.DisposeAsync(); await identity.DisposeAsync(); await scope.DisposeAsync(); }
    }
    private sealed class NativeRevokeLockObserver : DbCommandInterceptor, ISaveChangesInterceptor
    {
        public bool BlockedOnDelegationUpdate;
        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            if (eventData.Exception is SqlException { Number: 1222 }
                && command.CommandText.Contains("UPDATE [work].[ApprovalDelegations]", StringComparison.Ordinal))
                BlockedOnDelegationUpdate = true;
            return Task.CompletedTask;
        }
        // EF can report the lock timeout while it consumes save results, after the command executed, so CommandFailed
        // is not always raised; the non-retrying strategy may also wrap the save failure. This scope saves one statement
        // per command, so the failing command's entries are exactly the one modified delegation row only when the
        // SQL1222 was on its native UPDATE, not on the attempt INSERT or Audit.
        public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            var failed = eventData.Exception as DbUpdateException
                ?? (eventData.Exception as InvalidOperationException)?.InnerException as DbUpdateException;
            if (failed is { InnerException: SqlException { Number: 1222 } }
                && failed.Entries is [{ Entity: WorkDelegationRow, State: EntityState.Modified }])
                BlockedOnDelegationUpdate = true;
            return Task.CompletedTask;
        }
    }
    private sealed class NativeLeaseHolders(IdentityDbContext identity, ICompanyContext company, TimeProvider clock)
        : IWorkPermissionHolderDirectoryV1
    {
        public async Task<WorkPermissionHoldersV1> ListHoldersAsync(Guid companyId, string permission, CancellationToken cancellationToken = default)
        {
            var answer = await new PermissionHolderListPortV1(identity, company, clock).ListAsync(new(companyId, permission), cancellationToken);
            return answer.Outcome != UserDirectoryOutcomeV1.Found ? WorkPermissionHoldersV1.Unavailable
                : new WorkPermissionHoldersV1(true, answer.Holders.Select(holder => new WorkPermissionHolderV1(holder.UserId,
                    holder.IsCompanyWide, holder.SiteIds.ToHashSet(), holder.LocationIds.ToHashSet(), holder.WorkCenterIds.ToHashSet(),
                    holder.IsGeneralManager, holder.ModuleManagerScope is { } manager ? new WorkPermissionHolderScopeV1(manager.IsCompanyWide,
                        manager.SiteIds.ToHashSet(), manager.LocationIds.ToHashSet(), manager.WorkCenterIds.ToHashSet()) : null)).ToArray());
        }
    }

}
