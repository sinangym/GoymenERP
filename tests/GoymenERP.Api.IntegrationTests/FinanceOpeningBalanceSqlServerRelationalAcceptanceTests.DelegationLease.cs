using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceOpeningBalanceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_opening_and_reversal_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions()
    {
        foreach(var operation in Enumerable.Range(0,4))
        {
            await using var run=await Run.StartAsync();var id=await OpeningSafetyPrepare(run,operation);
            var approve=operation is 0 or 2;var reversal=operation>=2;
            var decisionId=reversal?await OpeningPendingReversalId(run,id):id;
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,reversal?WorkDecisionHostV1.OpeningBalanceReversal:WorkDecisionHostV1.OpeningBalance,ErpPermissions.FinanceOpeningBalancesApprove);
            var commits=0;var probe=new FinanceDelegationLeaseCommitted(async()=>{await proof.AssertNativeLocksAsync();commits++;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="opening-lease-original";
            WorkDecisionResultV1 first;
            await using(var owner=new OpeningLeaseScope(run, proof,probe))
            {
                first=await owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default);
                Assert.Equal((approve?"Approved":"Rejected",false),(first.State,first.Replayed));
                Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
            }
            Assert.Equal(1,commits);await OpeningSafetyDurable(run,id,operation,decided:true);
            await using(var owner=new OpeningLeaseScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.State,replay.State);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await OpeningSafetyDurable(run,id,operation,decided:true);
            Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        }
    }

    [SqlServerFact]
    public async Task Native_opening_and_reversal_delegation_expiry_after_save_rolls_back_movements_attempt_and_audit_then_same_key_retries()
    {
        foreach(var operation in Enumerable.Range(0,4))
        {
            await using var run=await Run.StartAsync();var id=await OpeningSafetyPrepare(run,operation);
            var approve=operation is 0 or 2;var reversal=operation>=2;
            var decisionId=reversal?await OpeningPendingReversalId(run,id):id;
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,reversal?WorkDecisionHostV1.OpeningBalanceReversal:WorkDecisionHostV1.OpeningBalance,ErpPermissions.FinanceOpeningBalancesApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="opening-lease-save-expiry";
            await using(var owner=new OpeningLeaseScope(run, proof,probe))
            {
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default))).Status);
                Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
            }
            await OpeningSafetyDurable(run,id,operation,decided:false);
            proof.Clock.Now=before;
            await using(var owner=new OpeningLeaseScope(run, proof))
            {
                var first=await owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default);
                Assert.False(first.Replayed);Assert.Equal(approve?"Approved":"Rejected",first.State);
                var replay=await owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await OpeningSafetyDurable(run,id,operation,decided:true);
        }
    }

    [SqlServerFact]
    public async Task Native_opening_and_reversal_delegation_expiry_after_commit_withholds_response_preserves_movements_and_original_replay()
    {
        foreach(var operation in Enumerable.Range(0,4))
        {
            await using var run=await Run.StartAsync();var id=await OpeningSafetyPrepare(run,operation);
            var approve=operation is 0 or 2;var reversal=operation>=2;
            var decisionId=reversal?await OpeningPendingReversalId(run,id):id;
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,reversal?WorkDecisionHostV1.OpeningBalanceReversal:WorkDecisionHostV1.OpeningBalance,ErpPermissions.FinanceOpeningBalancesApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="opening-lease-commit-expiry";
            await using(var owner=new OpeningLeaseScope(run, proof,probe))
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default))).Status);
            await OpeningSafetyDurable(run,id,operation,decided:true);
            proof.Clock.Now=before;
            await using(var owner=new OpeningLeaseScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,decisionId,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(approve?"Approved":"Rejected",replay.State);
            }
            await OpeningSafetyDurable(run,id,operation,decided:true);
        }
    }

    private sealed class OpeningLeaseScope:IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database{get;}public IAuditTransactionWriterV1 Writer{get;}public WorkDecisionHostV1 Host{get;}
        public OpeningLeaseScope(Run run,NativeFinanceDelegationProofV1 proof,params IInterceptor[] extra)
        {
            auditScope=run.Factory.Services.CreateScope();var company=auditScope.ServiceProvider.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
            var user=new FixedCurrentUser(proof.Target.ToString("D"),CompanyA);var execution=new WorkDecisionExecutionFenceV1();
            var authority=new WorkDecisionAuthorityV1(proof.Authority,execution);var permissions=new FinancePermissionPort(authority,company,user);
            var collector=auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();Writer=auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options=new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector,company));if(extra.Length>0)options.AddInterceptors(extra);
            Database=new(options.Options,company);
            var envelopes=new FinanceOpeningBalanceEnvelopes(new(ErpPermissions.FinanceOpeningBalancesPropose,[],"Web"),new(ErpPermissions.FinanceOpeningBalancesApprove,[],"Web"));
            var service=new FinanceOpeningBalanceService(Database,company,user,permissions,new SyntheticCandidates(),new OpeningSafetyParty(),new OpeningSafetyPeriod(),collector,
                envelopes,TimeProvider.System,new InternalLedgerTreasuryBalanceGuard(Database,company),Writer).WithApprovalSafety();
            IWorkInboxSourceV1 source=proof.Kind==WorkDecisionHostV1.OpeningBalanceReversal
                ?new FinanceOpeningBalanceReversalWorkInboxSourceV1(Database,new(company,user,authority),service)
                :new FinanceOpeningBalanceWorkInboxSourceV1(Database,new(company,user,authority),service);
            var correlation=new CorrelationContext();correlation.Set("opening-lease-"+Guid.NewGuid().ToString("N"),null,"Web",null,null);
            Host=new(company,user,correlation,authority,[source],proof,execution,null!,null!,openingBalances:service,
                delegationLeases:proof.Factory(company,user,correlation,Database));
        }
        public async ValueTask DisposeAsync(){try{await Database.DisposeAsync();}finally{auditScope.Dispose();}}
    }
}
