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

public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_manual_bank_payment_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions()
    {
        foreach(var approve in new[]{true})
        {
            await using var run=await ManualApprovalRun();var id=await ManualApprovalDraft(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ManualBankPayment,FinancePermissionNames.ManualBankPaymentApprove);
            var commits=0;var probe=new FinanceDelegationLeaseCommitted(async()=>{await proof.AssertNativeLocksAsync();commits++;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="manual_bank_payment-lease-original";
            WorkDecisionResultV1 first;
            await using(var owner=new NativeManualLeaseScope(run,proof,probe))
            {
                first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.Equal((approve?"Approved":"Rejected",false),(first.State,first.Replayed));
                Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
            }
            Assert.Equal(1,commits);await Durable(true);
            await using(var owner=new NativeManualLeaseScope(run,proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.State,replay.State);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await Durable(true);
            async Task Durable(bool decided){Assert.Equal(decided?2L:1L,await run.ScalarAsync<long>("SELECT Version FROM finance.ManualBankPayments WHERE Id=@id",("@id",id)));
        Assert.Equal(decided?1:0,await ManualApprovalCommands(run,id));Assert.Equal(decided?1:0,await ManualApprovalAudits(run,id));
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id",("@id",id)));}
        }
    }

    [SqlServerFact]
    public async Task Native_manual_bank_payment_delegation_expiry_after_save_rolls_back_decision_attempt_and_audit_then_same_key_retries()
    {
        foreach(var approve in new[]{true})
        {
            await using var run=await ManualApprovalRun();var id=await ManualApprovalDraft(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ManualBankPayment,FinancePermissionNames.ManualBankPaymentApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="manual_bank_payment-lease-save-expiry";
            await using(var owner=new NativeManualLeaseScope(run,proof,probe))
            {
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
                Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
                Assert.Null(owner.Database.Database.CurrentTransaction);
            }
            await Durable(false);proof.Clock.Now=before;
            await using(var owner=new NativeManualLeaseScope(run,proof))
            {
                var first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.False(first.Replayed);Assert.Equal(approve?"Approved":"Rejected",first.State);
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await Durable(true);
            async Task Durable(bool decided){Assert.Equal(decided?2L:1L,await run.ScalarAsync<long>("SELECT Version FROM finance.ManualBankPayments WHERE Id=@id",("@id",id)));
        Assert.Equal(decided?1:0,await ManualApprovalCommands(run,id));Assert.Equal(decided?1:0,await ManualApprovalAudits(run,id));
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id",("@id",id)));}
        }
    }

    [SqlServerFact]
    public async Task Native_manual_bank_payment_delegation_expiry_after_commit_withholds_response_preserves_effect_and_original_replay()
    {
        foreach(var approve in new[]{true})
        {
            await using var run=await ManualApprovalRun();var id=await ManualApprovalDraft(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.ManualBankPayment,FinancePermissionNames.ManualBankPaymentApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="manual_bank_payment-lease-commit-expiry";
            string original;
            await using(var owner=new NativeManualLeaseScope(run,proof,probe))
            {
                original=owner.Correlation;
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
                Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
            }
            await Durable(true);proof.Clock.Now=before;
            await using(var owner=new NativeManualLeaseScope(run,proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(approve?"Approved":"Rejected",replay.State);Assert.Equal(original,replay.OriginalCorrelationId);
            }
            await Durable(true);
            async Task Durable(bool decided){Assert.Equal(decided?2L:1L,await run.ScalarAsync<long>("SELECT Version FROM finance.ManualBankPayments WHERE Id=@id",("@id",id)));
        Assert.Equal(decided?1:0,await ManualApprovalCommands(run,id));Assert.Equal(decided?1:0,await ManualApprovalAudits(run,id));
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id",("@id",id)));}
        }
    }

    private sealed class NativeManualLeaseScope:IAsyncDisposable
    {
        private readonly IServiceScope auditScope;
        public FinanceDbContext Database{get;}public IAuditTransactionWriterV1 Writer{get;}public WorkDecisionHostV1 Host{get;}
        public string Correlation{get;}="manual_bank_payment-lease-"+Guid.NewGuid().ToString("N");
        public NativeManualLeaseScope(Run run,NativeFinanceDelegationProofV1 proof,params IInterceptor[] extra)
        {
            auditScope=run.Factory.Services.CreateScope();var company=auditScope.ServiceProvider.GetRequiredService<ICompanyContext>();company.Set(CompanyA);
            var user=new NativeManualLeaseUser(proof.Target.ToString("D"));var execution=new WorkDecisionExecutionFenceV1();
            var authority=new WorkDecisionAuthorityV1(proof.Authority,execution);var permissions=new FinancePermissionPort(authority,company,user);
            var collector=auditScope.ServiceProvider.GetRequiredService<AuditEventCollector>();Writer=auditScope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var options=new DbContextOptionsBuilder<FinanceDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",FinanceDbContext.Schema));
            options.AddInterceptors(new AuditSaveChangesInterceptor(collector,company));if(extra.Length>0)options.AddInterceptors(extra);
            Database=new(options.Options,company);
            var core=new ManualBankPaymentService(Database,company,user,permissions,new SyntheticParties(new SyntheticGate()),
                new UnavailableManualBankPaymentDocumentValidationPort(),auditScope.ServiceProvider.GetRequiredService<GoymenERP.Modules.Settings.Application.Contracts.V1.ISettingsPrerequisiteProvider>(),
                new SyntheticOpenPeriodRule(),collector,new(FinanceMoneyOperations.ManualBankPaymentV1),
                new(new(FinancePermissionNames.ManualBankPaymentDraftSave,[],"Web"),new(FinancePermissionNames.ManualBankPaymentApprove,[],"Web"),
                    new(FinancePermissionNames.ManualBankPaymentRecord,[],"Web")),TimeProvider.System,new SyntheticSufficientBankBalance(),Writer,
                bankEvidence:new SyntheticFinanceBankEvidence());
            var service=new GuardedManualBankPaymentService(core,Database,Writer);
            var source=new FinanceManualBankPaymentWorkInboxSourceV1(Database,new(company,user,authority));
            var correlation=new CorrelationContext();correlation.Set(Correlation,null,"Web",null,null);
            Host=new(company,user,correlation,authority,[source],proof,execution,null!,null!,manualBankPayments:service,
                delegationLeases:proof.Factory(company,user,correlation,Database));
        }
        public async ValueTask DisposeAsync(){try{await Database.DisposeAsync();}finally{auditScope.Dispose();}}
    }
    private sealed class NativeManualLeaseUser(string actor):ICurrentUser
    {
        public bool IsAuthenticated=>true;public string UserId=>actor;
        public IReadOnlySet<Guid> AllowedCompanyIds{get;}=new HashSet<Guid>{CompanyA};
        public bool CanAccessCompany(Guid id)=>id==CompanyA;
    }
}
