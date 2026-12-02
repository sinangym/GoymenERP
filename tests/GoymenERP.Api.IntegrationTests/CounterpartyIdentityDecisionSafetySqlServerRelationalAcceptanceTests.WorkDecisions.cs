using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyIdentityDecisionSafetySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Work_tax_identity_approval_refuses_an_unbound_delegation_then_decides_directly_and_replays_after_later_change() => WorkIdentityDecisionAsync(true, true);
    [SqlServerFact]
    public Task Work_tax_identity_rejection_refuses_an_unbound_delegation_then_decides_directly_and_replays_after_later_change() => WorkIdentityDecisionAsync(true, false);
    [SqlServerFact]
    public Task Work_legal_name_approval_refuses_an_unbound_delegation_then_decides_directly_and_replays_after_later_change() => WorkIdentityDecisionAsync(false, true);
    [SqlServerFact]
    public Task Work_legal_name_rejection_refuses_an_unbound_delegation_then_decides_directly_and_replays_after_later_change() => WorkIdentityDecisionAsync(false, false);

    private async Task WorkIdentityDecisionAsync(bool tax, bool approve)
    {
        await using var data = await Case.CreateAsync(tax);
        var probe = new SaveProbe(); var delegation = new WorkIdentityDelegation(data);
        await using var harness = new Harness(data, probe, workFence: true, workDelegations: delegation);
        var kind = tax ? WorkDecisionHostV1.CounterpartyTaxIdentity : WorkDecisionHostV1.CounterpartyLegalName;
        var version = data.Version.ToString(CultureInfo.InvariantCulture); var delegationId = Guid.NewGuid();
        // YOL-D46 (2026-12-02): Counterparty identity changes have no native delegation lease yet, so the production
        // deferred factory refuses a delegated decision before the owner command, its save or its audit runs.
        var refused = await Assert.ThrowsAsync<WorkDecisionException>(() => Decide("SENTETIK-work-abort", delegationId));
        Assert.Equal((503, 0), (refused.Status, probe.SaveAttempts)); Assert.Equal(0, await data.CommandCountAsync());
        Assert.Equal(0, await data.DecisionAuditCountAsync()); Assert.Equal("Pending", await data.StatusAsync());
        Assert.Equal(data.Version, await data.VersionAsync());
        // The refusal retained no key: the same key decides once directly under the approver's own grant.
        var success = await Decide("SENTETIK-work-first", null);
        Assert.Equal((approve ? "Approved" : "Rejected", false, "SENTETIK-work-first"), (success.State, success.Replayed, success.OriginalCorrelationId));
        Assert.Equal(approve ? data.Version + 1 : data.Version, await data.VersionAsync());
        Assert.Equal(1, await data.CommandCountAsync()); Assert.Equal(1, await data.DecisionAuditCountAsync());
        using (var maker = data.MakerClient())
        {
            var laterId = await data.LaterProposalAsync(maker, approve ? data.Version + 1 : data.Version);
            await using var native = harness.Scope();
            Assert.Equal(204, (await native.DecideAsync(true, "later-native", "SENTETIK-later-native", requestId: laterId,
                expectedVersion: approve ? data.Version + 1 : data.Version)).Response.StatusCode);
        }
        var replay = await Decide("SENTETIK-work-replay", null);
        Assert.Equal((success.State, true, "SENTETIK-work-first"), (replay.State, replay.Replayed, replay.OriginalCorrelationId));
        Assert.Equal(2, await data.CommandCountAsync()); Assert.Equal(2, await data.DecisionAuditCountAsync());
        // A delegated retry of the decided key stays refused; it never reaches the original receipt.
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => Decide("SENTETIK-delegated-replay", delegationId))).Status);
        Assert.Equal(2, await data.CommandCountAsync()); Assert.Equal(2, await data.DecisionAuditCountAsync());

        async Task<WorkDecisionResultV1> Decide(string correlation, Guid? delegated)
        {
            await using var scope = harness.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            services.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
            services.GetRequiredService<ICorrelationContext>().Set(correlation, null, "Web", null, null);
            var host = services.GetRequiredService<WorkDecisionHostV1>();
            var preview = await host.PreviewAsync(kind, data.RequestId, default);
            Assert.Equal(data.RequestId, preview.ItemId); Assert.False(preview.ApprovalReasonRequired); Assert.True(preview.RejectionSupported);
            Assert.Equal(data.PartyId, Assert.Single(preview.References).RecordId);
            // Even after a later request/decision the old request's exact proof is retained, not the native GET's latest proposal.
            if (tax)
            {
                var proof = Assert.IsType<WorkCounterpartyTaxIdentityChangePreviewV1>(preview.CounterpartyTaxIdentityChange);
                Assert.Equal((data.PartyId, data.RequestId, "10000000146", "1234567890", "vkn", "Test talebi"),
                    (proof.PartyId, proof.ChangeRequestId, proof.CurrentTaxIdentityNumber, proof.ProposedTaxIdentityNumber, proof.ProposedKind, proof.Reason));
            }
            else
            {
                var proof = Assert.IsType<WorkCounterpartyLegalNameChangePreviewV1>(preview.CounterpartyLegalNameChange);
                Assert.Equal((data.PartyId, data.RequestId, "SENTETIK legal decision boundary", "SENTETIK approved legal name", "Test talebi"),
                    (proof.PartyId, proof.ChangeRequestId, proof.CurrentLegalName, proof.ProposedLegalName, proof.Reason));
            }
            var metadataWire = JsonSerializer.Serialize(new { preview.References, preview.Rules });
            Assert.DoesNotContain("1234567890", metadataWire); Assert.DoesNotContain("10000000146", metadataWire); Assert.DoesNotContain("4567890128", metadataWire);
            return await host.DecideAsync(kind, data.RequestId, new(version, approve, new string('n', 1000), delegated), "work-original-key", default);
        }
    }

    [SqlServerFact]
    public Task Work_tax_identity_preserves_foreign_account_maker_and_native_permission_gates() => WorkIdentityPurposeRefusalsAsync(true);
    [SqlServerFact]
    public Task Work_legal_name_preserves_foreign_account_maker_and_native_permission_gates() => WorkIdentityPurposeRefusalsAsync(false);

    private async Task WorkIdentityPurposeRefusalsAsync(bool tax)
    {
        await using var data = await Case.CreateAsync(tax); await using var harness = new Harness(data, new(), workFence: true);
        var kind = tax ? WorkDecisionHostV1.CounterpartyTaxIdentity : WorkDecisionHostV1.CounterpartyLegalName;
        await using (var foreign = harness.Factory.Services.CreateAsyncScope())
        {
            foreign.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyB);
            foreign.ServiceProvider.GetRequiredService<ICorrelationContext>().Set("SENTETIK-foreign-work", null, "Web", null, null);
            Assert.Equal(404, (await Assert.ThrowsAsync<WorkDecisionException>(() => foreign.ServiceProvider.GetRequiredService<WorkDecisionHostV1>()
                .PreviewAsync(kind, data.RequestId, default))).Status);
        }
        harness.User.UserId = data.RequestedBy;
        await AssertRefusal(403); harness.Restore();
        harness.Authority.Granted = false; await AssertRefusal(403); harness.Restore();
        Assert.Equal(0, await data.CommandCountAsync()); Assert.Equal("Pending", await data.StatusAsync());
        Assert.True(ErpPermissions.IsCritical(CounterpartyTaxIdentityPermissionsV1.Approve));
        async Task AssertRefusal(int status)
        {
            await using var scope = harness.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
            scope.ServiceProvider.GetRequiredService<ICorrelationContext>().Set("SENTETIK-refused-work", null, "Web", null, null);
            Assert.Equal(status, (await Assert.ThrowsAsync<WorkDecisionException>(() => scope.ServiceProvider.GetRequiredService<WorkDecisionHostV1>()
                .DecideAsync(kind, data.RequestId, new(data.Version.ToString(CultureInfo.InvariantCulture), false, null), "refused-key", default))).Status);
        }
    }

    private sealed class WorkIdentityDelegation(Case data) : IWorkDelegationReaderV1
    {
        public bool Allowed = true;
        public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken token = default) =>
            Task.FromResult<WorkDelegationViewV1?>(Allowed ? new(id, TestCompanyIds.CompanyA, item.Kind,
                data.Tax ? CounterpartyTaxIdentityPermissionsV1.Approve : CounterpartyLegalNamePermissionsV1.Approve,
                Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), "1",
                Guid.NewGuid(), DateTimeOffset.UtcNow, "SENTETIK", null, null, null) : null);
    }
}
