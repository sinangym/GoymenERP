using System.Data;
using System.Data.Common;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Identity.Infrastructure.Services;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_credit_delegation_approve_and_reject_hold_Work_and_both_Identity_actor_locks_through_owned_commit_and_original_replay()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeCreditDelegationProof.CreateAsync(run);
        foreach (var approve in new[] { true, false })
        {
            Guid id;
            await using (var maker = run.Open(CompanyA, Maker))
                id = (await maker.Credits.ProposeAsync(maker.Context, Key("lease-propose-" + approve),
                    Request() with { ContractReference = "SENTETIK lease " + approve }, default)).Resource!.Id;
            var lockChecks = 0;
            var callback = new CreditLeaseCommitted(async () =>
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
                    await connection.OpenAsync(); await using var command = connection.CreateCommand();
                    command.CommandText = "SET LOCK_TIMEOUT 100; " + sql;
                    command.Parameters.AddWithValue("@delegation", proof.Id);
                    command.Parameters.AddWithValue("@sender", proof.Sender);
                    command.Parameters.AddWithValue("@target", proof.Target);
                    command.Parameters.AddWithValue("@senderRole", proof.SenderRole);
                    command.Parameters.AddWithValue("@targetRole", proof.TargetRole);
                    command.Parameters.AddWithValue("@extraPermission", ErpPermissions.OrganizationContextRead);
                    Assert.Equal(1222, (await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync())).Number);
                    lockChecks++;
                }
            });
            var key = "lease-decision-" + approve;
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority,
                flush: callback, nativeProof: proof))
            {
                var result = await owner.Host.DecideAsync(WorkDecisionHostV1.CreditAccount, id,
                    new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default);
                Assert.False(result.Replayed); Assert.Equal(approve ? "Approved" : "Rejected", result.State);
                Assert.Null(owner.Database.Database.CurrentTransaction); Assert.False(owner.Database.ChangeTracker.HasChanges());
            }
            Assert.Equal(13, lockChecks);
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority,
                correlationId: "SENTETIK lease retry", nativeProof: proof))
            {
                var replay = await owner.Host.DecideAsync(WorkDecisionHostV1.CreditAccount, id,
                    new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default);
                Assert.True(replay.Replayed); Assert.Equal(run.Correlation, replay.OriginalCorrelationId);
                Assert.Equal(approve ? "Approved" : "Rejected", replay.State);
            }
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CreditAccountId=@id", ("@id", id)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType IN (N'finance.credit-account.approved.v1',N'finance.credit-account.rejected.v1')", ("@id", id.ToString("D"))));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Native_credit_delegation_expiry_after_save_rolls_back_both_decisions_and_same_key_retries_once()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeCreditDelegationProof.CreateAsync(run);
        foreach (var approve in new[] { true, false })
        {
            Guid id;
            await using (var maker = run.Open(CompanyA, Maker))
                id = (await maker.Credits.ProposeAsync(maker.Context, Key("lease-rollback-propose-" + approve),
                    Request() with { ContractReference = "SENTETIK rollback " + approve }, default)).Resource!.Id;
            var before = proof.Clock.Now; var key = "lease-rollback-" + approve;
            var expiry = new CreditWorkAfterFlush(() => proof.Clock.Now = before.AddHours(2));
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority,
                flush: expiry, nativeProof: proof))
            {
                Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(
                    WorkDecisionHostV1.CreditAccount, id, new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default))).Status);
                Assert.True(expiry.Flushed); Assert.False(owner.Database.ChangeTracker.HasChanges());
            }
            Assert.Equal(1L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditAccounts WHERE Id=@id", ("@id", id)));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CreditAccountId=@id", ("@id", id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType IN (N'finance.credit-account.approved.v1',N'finance.credit-account.rejected.v1')", ("@id", id.ToString("D"))));
            proof.Clock.Now = before;
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority, nativeProof: proof))
                Assert.False((await owner.Host.DecideAsync(WorkDecisionHostV1.CreditAccount, id,
                    new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default)).Replayed);
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CreditAccountId=@id", ("@id", id)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Native_credit_delegation_expiry_after_commit_withholds_response_without_undoing_receipt_then_original_replays()
    {
        await using var run = await Run.StartAsync();
        await using var proof = await NativeCreditDelegationProof.CreateAsync(run);
        foreach (var approve in new[] { true, false })
        {
            Guid id;
            await using (var maker = run.Open(CompanyA, Maker))
                id = (await maker.Credits.ProposeAsync(maker.Context, Key("lease-committed-propose-" + approve),
                    Request() with { ContractReference = "SENTETIK committed " + approve }, default)).Resource!.Id;
            var before = proof.Clock.Now; var key = "lease-committed-" + approve;
            var expiry = new CreditLeaseCommitted(() => { proof.Clock.Now = before.AddHours(2); return Task.CompletedTask; });
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority,
                flush: expiry, nativeProof: proof))
                Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => owner.Host.DecideAsync(
                    WorkDecisionHostV1.CreditAccount, id, new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default))).Status);
            Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM finance.CreditAccounts WHERE Id=@id", ("@id", id)));
            Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditAccountCommands WHERE CreditAccountId=@id", ("@id", id)));
            proof.Clock.Now = before;
            await using (var owner = OpenCreditDecision(run, CompanyA, proof.Target.ToString("D"), proof.Authority, nativeProof: proof))
                Assert.True((await owner.Host.DecideAsync(WorkDecisionHostV1.CreditAccount, id,
                    new("1", approve, approve ? null : "SENTETIK reject", proof.Id), key, default)).Replayed);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType IN (N'finance.credit-account.approved.v1',N'finance.credit-account.rejected.v1')", ("@id", id.ToString("D"))));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    private sealed class CreditLeaseCommitted(Func<Task> action) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Assert.Equal(IsolationLevel.Serializable, transaction.IsolationLevel);
            return ValueTask.FromResult(result);
        }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) => action();
    }
    private sealed class CreditLeaseClock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class NativeCreditDelegationProof : IAsyncDisposable
    {
        private readonly Run run;
        private readonly CompanyContext company = new();
        private IdentityDbContext identity = null!;
        public readonly Guid Id = Guid.NewGuid(), Sender = Guid.NewGuid(), Target = Guid.NewGuid();
        public readonly Guid SenderRole = Guid.NewGuid(), TargetRole = Guid.NewGuid();
        public readonly CreditLeaseClock Clock = new();
        public IErpAuthorityRevalidationService Authority = null!;
        private NativeCreditDelegationProof(Run run) { this.run = run; company.Set(CompanyA); }
        public static async Task<NativeCreditDelegationProof> CreateAsync(Run run)
        {
            var value = new NativeCreditDelegationProof(run);
            value.identity = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString).Options, value.company);
            foreach (var pair in new[] { (value.Sender, value.SenderRole), (value.Target, value.TargetRole) })
            {
                value.identity.Users.Add(new UserAccount(pair.Item1, "SENTETIK credit lease " + pair.Item1.ToString("N"), null));
                var role = new RoleDefinition(pair.Item2, "CREDIT-LEASE-" + pair.Item2.ToString("N"), "SENTETIK credit lease", false);
                role.AddPermission(ErpPermissions.FinanceCreditsApprove);
                var assignment = new RoleAssignment(Guid.NewGuid(), pair.Item1, role.Id, CompanyA, value.Clock.Now.AddDays(-1), null, null);
                assignment.AddScope(AccessScopeType.Company, CompanyA);
                value.identity.Roles.Add(role); value.identity.RoleAssignments.Add(assignment);
            }
            await value.identity.SaveChangesAsync(); value.identity.ChangeTracker.Clear();
            await using var work = new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(
                run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", WorkDbContext.Schema)).Options, value.company);
            await work.Database.MigrateAsync();
            work.Delegations.Add(new WorkDelegationRow { CompanyId = CompanyA, Id = value.Id,
                Kind = WorkDecisionHostV1.CreditAccount, ApproverPermission = ErpPermissions.FinanceCreditsApprove,
                DelegatorUserId = value.Sender, DelegateUserId = value.Target, StartsAtUtc = value.Clock.Now.AddMinutes(-1),
                EndsAtUtc = value.Clock.Now.AddHours(1), Version = 1, RecordedByUserId = value.Sender,
                RecordedAtUtc = value.Clock.Now.AddMinutes(-1), Reason = "SENTETIK credit lease" });
            await work.SaveChangesAsync();
            value.Authority = new ErpAuthorizationService(value.identity, new FixedCurrentUser(value.Target.ToString("D"), CompanyA));
            return value;
        }
        public IWorkDecisionDelegationLeaseFactoryV1 Factory(ICompanyContext currentCompany, ICurrentUser currentUser,
            ICorrelationContext correlation, FinanceDbContext nativeOwner)
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["DB_PROVIDER"] = "SqlServer", ["DB_CONNECTION_STRING"] = run.Factory.DatabaseConnectionString }).Build();
            return new WorkDecisionDelegationLeaseFactoryV1(configuration, currentCompany, currentUser, correlation,
                Options.Create(new WorkDelegationOptionsV1 { Enabled = true }), Clock, nativeOwner);
        }
        public ValueTask DisposeAsync() => identity.DisposeAsync();
    }
}
