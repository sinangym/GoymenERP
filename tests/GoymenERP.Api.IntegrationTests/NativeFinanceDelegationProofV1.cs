using System.Data;
using System.Data.Common;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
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

// Native disposable SQL seed shared by Finance owner delegation-lease fixtures.
internal sealed class NativeFinanceDelegationProofV1:IWorkDelegationReaderV1,IAsyncDisposable
{
    private readonly string connectionString;private readonly CompanyContext company=new();private IdentityDbContext identity=null!;
    public readonly Guid Id=Guid.NewGuid(),Sender=Guid.NewGuid(),Target=Guid.NewGuid(),SenderRole=Guid.NewGuid(),TargetRole=Guid.NewGuid();
    public readonly FinanceDelegationLeaseClock Clock=new();public string Kind{get;}
    public IErpAuthorityRevalidationService Authority=null!;
    private NativeFinanceDelegationProofV1(string connectionString,Guid companyId,string kind)
    {this.connectionString=connectionString;Kind=kind;company.Set(companyId);}
    // supportingPermissions: reads the owner's native command itself performs as the acting user (ROL-D4: a delegation
    // grants no authority). They are on both SENTETIK roles and never the delegated approver permission.
    public static async Task<NativeFinanceDelegationProofV1> CreateAsync(string connectionString,Guid companyId,string kind,string permission,
        params string[] supportingPermissions)
    {
        var phase="CI_SAFE_DIAGNOSTIC:native_delegation_seed";
        try
        {
        var value=new NativeFinanceDelegationProofV1(connectionString,companyId,kind);
        value.identity=new(new DbContextOptionsBuilder<IdentityDbContext>().UseSqlServer(connectionString).Options,value.company);
        foreach(var pair in new[]{(value.Sender,value.SenderRole),(value.Target,value.TargetRole)})
        {
            value.identity.Users.Add(new UserAccount(pair.Item1,"SENTETIK limit lease "+pair.Item1.ToString("N"),null));
            var role=new RoleDefinition(pair.Item2,"LIMIT-LEASE-"+pair.Item2.ToString("N"),"SENTETIK limit lease",false);role.AddPermission(permission);
            foreach(var supporting in supportingPermissions)role.AddPermission(supporting);
            var assignment=new RoleAssignment(Guid.NewGuid(),pair.Item1,role.Id,companyId,value.Clock.Now.AddDays(-1),null,null);
            assignment.AddScope(AccessScopeType.Company,companyId);value.identity.Roles.Add(role);value.identity.RoleAssignments.Add(assignment);
        }
        await value.identity.SaveChangesAsync();value.identity.ChangeTracker.Clear();
        phase="CI_SAFE_DIAGNOSTIC:native_delegation_work_migrate";
        await using var work=new WorkDbContext(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer(connectionString,
            sql=>sql.MigrationsHistoryTable("__EFMigrationsHistory",WorkDbContext.Schema)).Options,value.company);await work.Database.MigrateAsync();
        phase="CI_SAFE_DIAGNOSTIC:native_delegation_seed";
        work.Delegations.Add(new WorkDelegationRow{CompanyId=companyId,Id=value.Id,Kind=value.Kind,ApproverPermission=permission,
            DelegatorUserId=value.Sender,DelegateUserId=value.Target,StartsAtUtc=value.Clock.Now.AddMinutes(-1),EndsAtUtc=value.Clock.Now.AddHours(1),Version=1,
            RecordedByUserId=value.Sender,RecordedAtUtc=value.Clock.Now.AddMinutes(-1),Reason="SENTETIK limit lease"});await work.SaveChangesAsync();
        value.Authority=new ErpAuthorizationService(value.identity,new LeaseUser(value.Target.ToString("D"),companyId));return value;
        }
        catch(Exception error) { throw new InvalidOperationException(phase + "\n" + NativeSqlExceptionDiagnostic.Marker(error),error); }
    }
    public IWorkDecisionDelegationLeaseFactoryV1 Factory(ICompanyContext currentCompany,ICurrentUser user,ICorrelationContext correlation,DbContext nativeOwner)
    {
        var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["DB_PROVIDER"]="SqlServer",["DB_CONNECTION_STRING"]=connectionString }).Build();
        return new WorkDecisionDelegationLeaseFactoryV1(configuration,currentCompany,user,correlation,Options.Create(new WorkDelegationOptionsV1{Enabled=true}),Clock,nativeOwner);
    }
    public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id,WorkInboxItemV1 item,CancellationToken token=default)=>
        throw new InvalidOperationException("The native lease must never fall back to a reader callback.");

    public async Task AssertNativeLocksAsync()
    {
        var checkedLocks=0;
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
                try
                {
                await using var connection=new SqlConnection(connectionString);await connection.OpenAsync();
                await using var command=connection.CreateCommand();command.CommandText="SET LOCK_TIMEOUT 100; "+sql;
                command.Parameters.AddWithValue("@delegation",Id);command.Parameters.AddWithValue("@sender",Sender);
                command.Parameters.AddWithValue("@target",Target);command.Parameters.AddWithValue("@senderRole",SenderRole);
                command.Parameters.AddWithValue("@targetRole",TargetRole);command.Parameters.AddWithValue("@extraPermission",ErpPermissions.OrganizationContextRead);
                Assert.Equal(1222,(await Assert.ThrowsAsync<SqlException>(()=>command.ExecuteNonQueryAsync())).Number);checkedLocks++;
                }
                catch(Exception error)
                {
                    // The loop is the fixed thirteen-probe source list above. Never include SQL, parameters or messages.
                    throw new InvalidOperationException("CI_SAFE_DIAGNOSTIC:native_delegation_lock_probe_"
                        +(checkedLocks+1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                        +"\n"+NativeSqlExceptionDiagnostic.Marker(error),error);
                }
            }
        Assert.Equal(13,checkedLocks);
    }
    private sealed class LeaseUser(string actor,Guid companyId):ICurrentUser
    {
        public bool IsAuthenticated=>true;public string? UserId=>actor;
        public IReadOnlySet<Guid> AllowedCompanyIds{get;}=new HashSet<Guid>{companyId};
        public bool CanAccessCompany(Guid id)=>id==companyId;
    }
    public ValueTask DisposeAsync()=>identity.DisposeAsync();
}

internal sealed class FinanceDelegationLeaseSaved(Action expire):SaveChangesInterceptor
    {
        public bool Saved;public bool Enabled=true;
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data,int result,CancellationToken token=default)
        {Saved=true;if(Enabled)expire();return ValueTask.FromResult(result);}
    }
internal sealed class FinanceDelegationLeaseCommitted(Func<Task> afterCommit):DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,TransactionEventData data,InterceptionResult result,CancellationToken token=default)
        {Assert.Equal(IsolationLevel.Serializable,transaction.IsolationLevel);return ValueTask.FromResult(result);}
        public override Task TransactionCommittedAsync(DbTransaction transaction,TransactionEndEventData data,CancellationToken token=default)=>afterCommit();
    }
internal sealed class FinanceDelegationLeaseClock:TimeProvider
    {public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
