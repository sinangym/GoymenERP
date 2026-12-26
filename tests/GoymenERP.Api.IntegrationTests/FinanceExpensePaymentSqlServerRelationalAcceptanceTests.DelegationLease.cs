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

public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_expense_delegation_locks_both_actors_through_owned_commit_and_replays_original_approval()
    {
        // Native expense workflow has Approve only; no Reject/Record command is introduced.
        await using var run=await Run.StartAsync();var id=await ApprovalSafetyPrepare(run);
        await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ExpensePayment,FinancePermissionNames.ExpensePaymentApprove);
        var commits=0;var probe=new FinanceDelegationLeaseCommitted(async()=>{await proof.AssertNativeLocksAsync();commits++;});
        var request=new WorkDecisionRequestV1("1",true,null,proof.Id);var key="expense-lease-original";
        WorkDecisionResultV1 first;
        await using(var owner=new ExpenseLeaseScope(run, proof,probe))
        {
            first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
            Assert.Equal(("Approved",false),(first.State,first.Replayed));
            Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
        }
        Assert.Equal(1,commits);await ApprovalSafetyDurable(run,id,true,1);
        await using(var owner=new ExpenseLeaseScope(run, proof))
        {
            var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
            Assert.True(replay.Replayed);Assert.Equal(first.State,replay.State);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
        }
        await ApprovalSafetyDurable(run,id,true,1);
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Native_expense_delegation_expiry_after_save_rolls_back_approval_attempt_and_audit_then_same_key_retries()
    {
        await using var run=await Run.StartAsync();var id=await ApprovalSafetyPrepare(run);
        await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ExpensePayment,FinancePermissionNames.ExpensePaymentApprove);
        var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));
        var request=new WorkDecisionRequestV1("1",true,null,proof.Id);var key="expense-lease-save-expiry";
        await using(var owner=new ExpenseLeaseScope(run, proof,probe))
        {
            Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
            Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
        }
        await ApprovalSafetyDurable(run,id,false,0);
        proof.Clock.Now=before;
        await using(var owner=new ExpenseLeaseScope(run, proof))
        {
            var first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
            Assert.False(first.Replayed);Assert.Equal("Approved",first.State);
            var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
            Assert.True(replay.Replayed);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
        }
        await ApprovalSafetyDurable(run,id,true,1);
    }

    [SqlServerFact]
    public async Task Native_expense_delegation_expiry_after_commit_withholds_response_preserves_effect_and_original_replay()
    {
        await using var run=await Run.StartAsync();var id=await ApprovalSafetyPrepare(run);
        await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ExpensePayment,FinancePermissionNames.ExpensePaymentApprove);
        var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
        var request=new WorkDecisionRequestV1("1",true,null,proof.Id);var key="expense-lease-commit-expiry";
        await using(var owner=new ExpenseLeaseScope(run, proof,probe))
            Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
        await ApprovalSafetyDurable(run,id,true,1);
        proof.Clock.Now=before;
        await using(var owner=new ExpenseLeaseScope(run, proof))
        {
            var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
            Assert.True(replay.Replayed);Assert.Equal("Approved",replay.State);
        }
        await ApprovalSafetyDurable(run,id,true,1);
    }

    private sealed class ExpenseLeaseScope:IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database{get;}public IAuditTransactionWriterV1 Writer{get;}public WorkDecisionHostV1 Host{get;}
        public ExpenseLeaseScope(Run run,NativeFinanceDelegationProofV1 proof,params IInterceptor[] extra)
        {
            auditScope=run.Factory.Services.CreateScope();var company=auditScope.ServiceProvider.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
            var user=new FixedCurrentUser(proof.Target.ToString("D"),CompanyA);var execution=new WorkDecisionExecutionFenceV1();
            var authority=new WorkDecisionAuthorityV1(proof.Authority,execution);var permissions=new FinancePermissionPort(authority,company,user);
            var collector=auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();Writer=auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options=new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector,company),LegacyExpensePaymentDraftsInterceptor.Instance);if(extra.Length>0)options.AddInterceptors(extra);
            Database=new(options.Options,company);
            var service=new ExpensePaymentService(Database,company,user,permissions,new SingleExpenseItemCatalog(),new SyntheticBalance(TreasuryBalanceOutcome.Sufficient),
                new SyntheticSettings(CompanyA),new SyntheticOpenPeriod(),collector,new(FinanceMoneyOperations.ExpensePaymentV1),
                new(new(FinancePermissionNames.ExpensePaymentDraftSave,[],"Web"),new(FinancePermissionNames.ExpensePaymentApprove,[],"Web"),new(FinancePermissionNames.ExpensePaymentRecord,[],"Web")),
                TimeProvider.System,Writer,new SyntheticFinanceRecordNumbers(),new SyntheticFinanceBankEvidence(), payeeParties: SyntheticExpensePayees.Instance, payeeEmployees: SyntheticExpensePayees.Instance).WithApprovalSafety();
            var source=new FinanceExpensePaymentWorkInboxSourceV1(Database,new(company,user,authority),service);
            var correlation=new CorrelationContext();correlation.Set(run.Correlation,null,"Web",null,null);
            Host=new(company,user,correlation,authority,[source],proof,execution,null!,null!,expensePayments:service,
                delegationLeases:proof.Factory(company,user,correlation,Database));
        }
        public async ValueTask DisposeAsync(){try{await Database.DisposeAsync();}finally{auditScope.Dispose();}}
    }
}
