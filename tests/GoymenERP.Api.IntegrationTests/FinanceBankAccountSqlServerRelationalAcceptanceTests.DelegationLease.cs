using System.Data;
using System.Data.Common;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure;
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
using Xunit.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceBankAccountSqlServerRelationalAcceptanceTests
{
    private readonly ITestOutputHelper bankDelegationOutput;
    public FinanceBankAccountSqlServerRelationalAcceptanceTests(ITestOutputHelper output) => bankDelegationOutput = output;
    private static readonly string[] BankDelegationLockProbeStages =
    [
        "bank_delegation_lock_probe_01", "bank_delegation_lock_probe_02", "bank_delegation_lock_probe_03",
        "bank_delegation_lock_probe_04", "bank_delegation_lock_probe_05", "bank_delegation_lock_probe_06",
        "bank_delegation_lock_probe_07", "bank_delegation_lock_probe_08", "bank_delegation_lock_probe_09",
        "bank_delegation_lock_probe_10", "bank_delegation_lock_probe_11", "bank_delegation_lock_probe_12",
        "bank_delegation_lock_probe_13",
    ];
    [SqlServerFact]
    public async Task Native_bank_and_iban_delegation_lease_holds_Work_and_both_Identity_actor_locks_through_commit_and_original_replay()
    {
        var stage="bank_delegation_startup";
        var failureCaptured=false;
        try
        {
            await using var run=await Run.StartAsync();
            foreach(var iban in new[]{false,true})
            {
                stage=iban?"bank_delegation_iban_pending":"bank_delegation_bank_pending";
                var id=iban?await IbanSafetyPending(run):await BankSafetyProposal(run);
                stage=iban?"bank_delegation_iban_proof":"bank_delegation_bank_proof";
                await using var proof=await NativeBankDelegationProof.CreateAsync(run,iban);var checkedLocks=0;
                var probe=new BankLeaseCommitted(async()=>
                {
                    var probeIndex=0;
                    foreach(var sql in new[]{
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
                        "DELETE FROM [identity].RoleAssignmentScopes WHERE RoleAssignmentId IN (SELECT Id FROM [identity].RoleAssignments WHERE UserId=@target)"})
                    {
                        stage=BankDelegationLockProbeStages[probeIndex++];
                        await using var connection=new SqlConnection(run.Factory.DatabaseConnectionString);await connection.OpenAsync();
                        await using var command=connection.CreateCommand();command.CommandText="SET LOCK_TIMEOUT 100; "+sql;
                        command.Parameters.AddWithValue("@delegation",proof.Id);command.Parameters.AddWithValue("@sender",proof.Sender);
                        command.Parameters.AddWithValue("@target",proof.Target);command.Parameters.AddWithValue("@senderRole",proof.SenderRole);
                        command.Parameters.AddWithValue("@targetRole",proof.TargetRole);command.Parameters.AddWithValue("@extraPermission",ErpPermissions.OrganizationContextRead);
                        SqlException? actualSql=null;
                        try
                        {
                            actualSql=await Assert.ThrowsAsync<SqlException>(()=>command.ExecuteNonQueryAsync());
                            Assert.Equal(1222,actualSql.Number);checkedLocks++;
                        }
                        catch(Exception error)
                        {
                            // Capture before the owner's post-commit cleanup can mask this probe's failure.
                            // Expected lock timeouts produce no diagnostic SQL evidence.
                            if(!failureCaptured)
                            {
                                failureCaptured=true;
                                NativeSqlExceptionDiagnostic.WriteFailure(bankDelegationOutput.WriteLine,actualSql??error);
                            }
                            throw;
                        }
                    }
                });
                var request=new WorkDecisionRequestV1(iban?"3":"1",true,null,proof.Id);var key="bank-lease-"+iban;
                stage=iban?"bank_delegation_iban_first":"bank_delegation_bank_first";
                await using(var owner=proof.Open(probe))
                {
                    var first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                    Assert.Equal(("Approved",false),(first.State,first.Replayed));Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
                }
                Assert.Equal(13,checkedLocks);
                stage=iban?"bank_delegation_iban_replay":"bank_delegation_bank_replay";
                await using(var owner=proof.Open())
                {
                    var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                    Assert.True(replay.Replayed);Assert.Equal(run.Correlation,replay.OriginalCorrelationId);
                }
                stage=iban?"bank_delegation_iban_effect":"bank_delegation_bank_effect";
                await AssertBankLeaseEffectAsync(run,id,iban,iban?4L:2L,1);
            }
            stage="bank_delegation_money_effect";
            Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        }
        catch(Exception error)
        {
            bankDelegationOutput.WriteLine("CI_SAFE_DIAGNOSTIC:"+stage);
            if(!failureCaptured) NativeSqlExceptionDiagnostic.WriteFailure(bankDelegationOutput.WriteLine,error);
            throw;
        }
    }

    [SqlServerFact]
    public async Task Native_iban_delegation_expiry_after_save_rolls_back_value_command_and_audit_then_original_key_retries_once()
    {
        await using var run=await Run.StartAsync();var id=await IbanSafetyPending(run);
        await using var proof=await NativeBankDelegationProof.CreateAsync(run,true);var before=proof.Clock.Now;
        var probe=new BankLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));var request=new WorkDecisionRequestV1("3",true,null,proof.Id);
        await using(var owner=proof.Open(probe))
        {
            Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,"iban-lease-expiry",default))).Status);
            Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
        }
        await AssertIbanSafetyDurable(run,id,3,0,0);
        Assert.Equal(1,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankAccounts WHERE Id=@id AND Iban IS NULL AND PendingIban=@iban",("@id",id),("@iban",IbanSafetyValue)));
        proof.Clock.Now=before;
        await using(var owner=proof.Open())
        {
            Assert.False((await owner.Host.DecideAsync(proof.Kind,id,request,"iban-lease-expiry",default)).Replayed);
            Assert.True((await owner.Host.DecideAsync(proof.Kind,id,request,"iban-lease-expiry",default)).Replayed);
        }
        await AssertIbanSafetyDurable(run,id,4,1,1);
    }

    [SqlServerFact]
    public async Task Native_bank_and_iban_delegation_expiry_after_commit_withholds_response_keeps_effect_and_original_receipt()
    {
        await using var run=await Run.StartAsync();
        foreach(var iban in new[]{false,true})
        {
            var id=iban?await IbanSafetyPending(run):await BankSafetyProposal(run);
            await using var proof=await NativeBankDelegationProof.CreateAsync(run,iban);var before=proof.Clock.Now;
            var probe=new BankLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
            var request=new WorkDecisionRequestV1(iban?"3":"1",true,null,proof.Id);var key="bank-lease-committed-"+iban;
            await using(var owner=proof.Open(probe))
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
            await AssertBankLeaseEffectAsync(run,id,iban,iban?4L:2L,1);
            proof.Clock.Now=before;
            await using(var owner=proof.Open())
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(run.Correlation,replay.OriginalCorrelationId);
            }
            await AssertBankLeaseEffectAsync(run,id,iban,iban?4L:2L,1);
        }
        Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    private static async Task AssertBankLeaseEffectAsync(Run run,Guid id,bool iban,long version,int count)
    {
        var command=iban?FinanceBankAccountService.ApproveIbanChangeCommand:FinanceBankAccountService.ApproveCommand;
        var eventType=iban?IbanSafetyApprovedEvent:"finance.bank-account.approved.v1";
        Assert.Equal(version,await run.ScalarAsync<long>("SELECT Version FROM finance.BankAccounts WHERE Id=@id",("@id",id)));
        Assert.Equal(count,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.Commands WHERE BankAccountId=@id AND CommandName=@command",("@id",id),("@command",command)));
        Assert.Equal(count,await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id AND EventType=@event",("@id",id.ToString("D")),("@event",eventType)));
    }
    private sealed class BankLeaseSaved(Action expire):SaveChangesInterceptor
    {
        public bool Saved;public bool Enabled=true;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data,int result,CancellationToken token=default)
        {Saved=true;if(Enabled)expire();return ValueTask.FromResult(result);}
    }
    private sealed class BankLeaseCommitted(Func<Task> afterCommit):DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,TransactionEventData data,InterceptionResult result,CancellationToken token=default)
        {Assert.Equal(IsolationLevel.Serializable,transaction.IsolationLevel);return ValueTask.FromResult(result);}
        public override Task TransactionCommittedAsync(DbTransaction transaction,TransactionEndEventData data,CancellationToken token=default)=>afterCommit();
    }
    private sealed class BankLeaseClock:TimeProvider
    {public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
    private sealed class NativeBankDelegationProof:IWorkDelegationReaderV1,IAsyncDisposable
    {
        private readonly Run run;private readonly CompanyContext company=new();private IdentityDbContext identity=null!;
        public readonly Guid Id=Guid.NewGuid(),Sender=Guid.NewGuid(),Target=Guid.NewGuid(),SenderRole=Guid.NewGuid(),TargetRole=Guid.NewGuid();
        public readonly BankLeaseClock Clock=new();public bool IsIban{get;}public string Kind=>IsIban?WorkDecisionHostV1.BankAccountIbanChange:WorkDecisionHostV1.BankAccount;
        public IErpAuthorityRevalidationService Authority=null!;
        private NativeBankDelegationProof(Run run,bool iban){this.run=run;IsIban=iban;company.Set(CompanyA);}
        public static async Task<NativeBankDelegationProof> CreateAsync(Run run,bool iban)
        {
            var value=new NativeBankDelegationProof(run,iban);
            value.identity=new(new DbContextOptionsBuilder<IdentityDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString).Options,value.company);
            foreach(var pair in new[]{(value.Sender,value.SenderRole),(value.Target,value.TargetRole)})
            {
                value.identity.Users.Add(new UserAccount(pair.Item1,"SENTETIK bank lease "+pair.Item1.ToString("N"),null));
                var role=new RoleDefinition(pair.Item2,"BANK-LEASE-"+pair.Item2.ToString("N"),"SENTETIK bank lease",false);role.AddPermission(ErpPermissions.FinanceBankAccountApprove);
                var assignment=new RoleAssignment(Guid.NewGuid(),pair.Item1,role.Id,CompanyA,value.Clock.Now.AddDays(-1),null,null);
                assignment.AddScope(AccessScopeType.Company,CompanyA);value.identity.Roles.Add(role);value.identity.RoleAssignments.Add(assignment);
            }
            await value.identity.SaveChangesAsync();value.identity.ChangeTracker.Clear();
            await using var work=new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",WorkDbContext.Schema)).Options,value.company);await work.Database.MigrateAsync();
            work.Delegations.Add(new WorkDelegationRow{CompanyId=CompanyA,Id=value.Id,Kind=value.Kind,ApproverPermission=ErpPermissions.FinanceBankAccountApprove,
                DelegatorUserId=value.Sender,DelegateUserId=value.Target,StartsAtUtc=value.Clock.Now.AddMinutes(-1),EndsAtUtc=value.Clock.Now.AddHours(1),Version=1,
                RecordedByUserId=value.Sender,RecordedAtUtc=value.Clock.Now.AddMinutes(-1),Reason="SENTETIK bank lease"});await work.SaveChangesAsync();
            value.Authority=new ErpAuthorizationService(value.identity,new FixedCurrentUser(value.Target.ToString("D"),CompanyA));return value;
        }
        public BankWorkScope Open(params IInterceptor[] extra)
        {
            var execution=new WorkDecisionExecutionFenceV1();var authority=new WorkDecisionAuthorityV1(Authority,execution);
            return new BankWorkScope(run,Target.ToString("D"),authority,execution,this,extra);
        }
        public IWorkDecisionDelegationLeaseFactoryV1 Factory(ICompanyContext currentCompany,ICurrentUser user,ICorrelationContext correlation,FinanceDbContext nativeOwner)
        {
            var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                { ["DB_PROVIDER"]="SqlServer",["DB_CONNECTION_STRING"]=run.Factory.DatabaseConnectionString }).Build();
            return new WorkDecisionDelegationLeaseFactoryV1(configuration,currentCompany,user,correlation,Options.Create(new WorkDelegationOptionsV1{Enabled=true}),Clock,nativeOwner);
        }
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id,WorkInboxItemV1 item,CancellationToken token=default)=>
            throw new InvalidOperationException("The native lease must never fall back to a reader callback.");
        public ValueTask DisposeAsync()=>identity.DisposeAsync();
    }
}
