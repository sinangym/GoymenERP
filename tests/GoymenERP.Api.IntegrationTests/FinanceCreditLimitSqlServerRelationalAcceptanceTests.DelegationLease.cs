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

public sealed partial class FinanceCreditLimitSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_party_limit_delegation_locks_both_actors_through_owned_commit_and_replays_original_decisions()
    {
        foreach(var approve in new[]{true,false})
        foreach(var remove in new[]{false,true})
        {
            await using var run=await Run.StartAsync();var id=remove?await LimitWorkRemoveProposal(run):await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.PartyCreditLimit,ErpPermissions.FinanceCreditLimitsApprove);
            var commits=0;var probe=new FinanceDelegationLeaseCommitted(async()=>{await proof.AssertNativeLocksAsync();commits++;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-original";
            WorkDecisionResultV1 first;
            await using(var owner=new LimitWorkScope(run, proof,probe))
            {
                first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.Equal((approve?"Approved":"Rejected",false),(first.State,first.Replayed));
                Assert.Null(owner.Database.Database.CurrentTransaction);Assert.False(owner.Writer.HasPendingDrafts);
            }
            Assert.Equal(1,commits);await LimitSafetyDurable(run,id,2,approve?2:3,1,1);
            await using(var owner=new LimitWorkScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.State,replay.State);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await LimitSafetyDurable(run,id,2,approve?2:3,1,1);
            Assert.Equal(0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
        }
    }

    [SqlServerFact]
    public async Task Native_party_limit_delegation_expiry_after_save_rolls_back_decision_attempt_and_audit_then_same_key_retries()
    {
        foreach(var approve in new[]{true,false})
        {
            await using var run=await Run.StartAsync();var id=await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.PartyCreditLimit,ErpPermissions.FinanceCreditLimitsApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseSaved(()=>proof.Clock.Now=before.AddHours(2));
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-save-expiry";
            await using(var owner=new LimitWorkScope(run, proof,probe))
            {
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
                Assert.True(probe.Saved);Assert.Empty(owner.Database.ChangeTracker.Entries());Assert.False(owner.Writer.HasPendingDrafts);
            }
            await LimitSafetyDurable(run,id,1,1,0,0);
            proof.Clock.Now=before;
            await using(var owner=new LimitWorkScope(run, proof))
            {
                var first=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.False(first.Replayed);Assert.Equal(approve?"Approved":"Rejected",first.State);
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(first.OriginalCorrelationId,replay.OriginalCorrelationId);
            }
            await LimitSafetyDurable(run,id,2,approve?2:3,1,1);
        }
    }

    [SqlServerFact]
    public async Task Native_party_limit_delegation_expiry_after_commit_withholds_response_preserves_effect_and_original_replay()
    {
        foreach(var approve in new[]{true,false})
        {
            await using var run=await Run.StartAsync();var id=await LimitSafetyPrepare(run);
            await using var proof=await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,CompanyA,WorkDecisionHostV1.PartyCreditLimit,ErpPermissions.FinanceCreditLimitsApprove);
            var before=proof.Clock.Now;var probe=new FinanceDelegationLeaseCommitted(()=>{proof.Clock.Now=before.AddHours(2);return Task.CompletedTask;});
            var request=new WorkDecisionRequestV1("1",approve,approve?null:"SENTETIK literal ret",proof.Id);var key="limit-lease-commit-expiry";
            await using(var owner=new LimitWorkScope(run, proof,probe))
                Assert.Equal(403,(await Assert.ThrowsAsync<WorkDecisionException>(()=>owner.Host.DecideAsync(proof.Kind,id,request,key,default))).Status);
            await LimitSafetyDurable(run,id,2,approve?2:3,1,1);
            proof.Clock.Now=before;
            await using(var owner=new LimitWorkScope(run, proof))
            {
                var replay=await owner.Host.DecideAsync(proof.Kind,id,request,key,default);
                Assert.True(replay.Replayed);Assert.Equal(approve?"Approved":"Rejected",replay.State);
            }
            await LimitSafetyDurable(run,id,2,approve?2:3,1,1);
        }
    }
}
