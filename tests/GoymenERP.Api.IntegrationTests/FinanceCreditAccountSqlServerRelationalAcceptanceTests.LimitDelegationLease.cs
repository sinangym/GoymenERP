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

public sealed partial class FinanceCreditAccountSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_bank_limit_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions()
    {
        foreach(var approve in new[]{true,false})
        {
            await using var run=await Run.StartAsync();var id=await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.BankCreditLimit,ErpPermissions.FinanceCreditsApprove);
            var commits=0;var probe=new FinanceDelegationLeaseCommitted(async()=>{await proof.AssertNativeLocksAsync();commits++;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-original";
            WorkDecisionResultV1 first;
            await using(var owner=new BankLimitLeaseScope(run, proof,probe))
            {
                first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.Equal((approve?"Approved":"Rejected",false),(first.State,first.Replayed));
                Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
            }
            Assert.Equal(1,commits);await LimitSafetyDurable(run,id,approve);
            await using(var owner=new BankLimitLeaseScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.State,replay.State);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await LimitSafetyDurable(run,id,approve);
            Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        }
    }

    [SqlServerFact]
    public async Task Native_bank_limit_delegation_expiry_after_save_rolls_back_decision_attempt_and_audit_then_same_key_retries()
    {
        foreach(var approve in new[]{true,false})
        {
            await using var run=await Run.StartAsync();var id=await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.BankCreditLimit,ErpPermissions.FinanceCreditsApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-save-expiry";
            await using(var owner=new BankLimitLeaseScope(run, proof,probe))
            {
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
                Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
            }
            await LimitSafetyDurable(run,id,null);
            proof.Clock.Now=before;
            await using(var owner=new BankLimitLeaseScope(run, proof))
            {
                var first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.False(first.Replayed);Assert.Equal(approve?"Approved":"Rejected",first.State);
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await LimitSafetyDurable(run,id,approve);
        }
    }

    [SqlServerFact]
    public async Task Native_bank_limit_delegation_expiry_after_commit_withholds_response_preserves_effect_and_original_replay()
    {
        foreach(var approve in new[]{true,false})
        {
            await using var run=await Run.StartAsync();var id=await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.BankCreditLimit,ErpPermissions.FinanceCreditsApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-commit-expiry";
            await using(var owner=new BankLimitLeaseScope(run, proof,probe))
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
            await LimitSafetyDurable(run,id,approve);
            proof.Clock.Now=before;
            await using(var owner=new BankLimitLeaseScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(approve?"Approved":"Rejected",replay.State);
            }
            await LimitSafetyDurable(run,id,approve);
        }
    }

    private sealed class BankLimitLeaseScope:IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database{get;}public IAuditTransactionWriterV1 Writer{get;}public WorkDecisionHostV1 Host{get;}
        public BankLimitLeaseScope(Run run,NativeFinanceDelegationProofV1 proof,params IInterceptor[] extra)
        {
            auditScope=run.Factory.Services.CreateScope();var company=auditScope.ServiceProvider.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
            var user=new FixedCurrentUser(proof.Target.ToString("D"),CompanyA);var execution=new WorkDecisionExecutionFenceV1();
            var authority=new WorkDecisionAuthorityV1(proof.Authority,execution);var permissions=new FinancePermissionPort(authority,company,user);
            var collector=auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();Writer=auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options=new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector,company));if(extra.Length>0)options.AddInterceptors(extra);
            Database=new(options.Options,company);
            var service=new FinanceCreditLimitServiceV1(Database,company,user,permissions,new SyntheticCreditSources(CompanyA),collector,
                new(new(ErpPermissions.FinanceCreditsPropose,["SENTETIK"],"Web"),new(ErpPermissions.FinanceCreditsApprove,["SENTETIK"],"Web")),TimeProvider.System,Writer).WithApprovalSafety();
            var source=new FinanceBankCreditLimitWorkInboxSourceV1(Database,new(company,user,authority),service);
            var correlation=new CorrelationContext();correlation.Set(run.Correlation,null,"Web",null,null);
            Host=new(company,user,correlation,authority,[source],proof,execution,null!,null!,bankCreditLimits:service,
                delegationLeases:proof.Factory(company,user,correlation,Database));
        }
        public async ValueTask DisposeAsync(){try{await Database.DisposeAsync();}finally{auditScope.Dispose();}}
    }
}
