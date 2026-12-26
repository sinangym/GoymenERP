using System.Data.Common;
using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Modules.Logistics.Domain.Returns;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class LogisticsCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Customer_return_request_and_rejection_commit_and_dispose_authority_loss_withhold_receipts_without_changing_committed_history()
    {
        await using var run = await Run.StartAsync();
        var source = await run.CreateDeliveredSourceAsync(100);
        foreach (var phase in new[] { "commit", "dispose" })
        foreach (var fault in new[] { "permission", "company", "actor" })
        foreach (var rejecting in new[] { false, true })
        {
            var probe = new ReturnReleaseProbe(phase);
            await using var frame = run.DecisionFrame(probe, injectCompanyDrift: true);
            var id = Guid.NewGuid();
            var request = new RequestCustomerReturnV1(id, source.DeliveryId, "6", "1", "SYNTHETIC final release", T0);
            if (rejecting)
            {
                await frame.Service.RequestAsync(source.InstructionId, source.LineId, request, ReturnMetadata("release-prepare-" + id));
                frame.User.Actor = "SYNTHETIC-other-checker";
            }
            var originalActor = frame.User.Actor;
            var metadata = ReturnMetadata("release-original-" + id);
            var before = await run.CountsAsync();
            var audits = await run.DecisionAuditCount();
            probe.OnRelease = () =>
            {
                if (fault == "permission") frame.Authority.Allowed = false;
                else if (fault == "company") frame.Company.Set(TestCompanyIds.CompanyB);
                else frame.User.Actor = "SYNTHETIC-late-actor";
            };
            Task<CustomerReturnResponseV1> Command() => rejecting
                ? frame.Service.RejectAsync(id, new("1", "SYNTHETIC final note", "SYNTHETIC rack", "SYNTHETIC keeper"), metadata)
                : frame.Service.RequestAsync(source.InstructionId, source.LineId, request, metadata);
            void Restore()
            {
                frame.Authority.Allowed = true; frame.Company.Set(Company); frame.User.Actor = originalActor;
            }
            probe.Armed = true;
            Assert.Equal(403, (await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(Command)).Status);
            Assert.True(probe.Fired); Assert.Equal(0, probe.Rollbacks);
            var committed = await run.CountsAsync();
            Assert.Equal((before.Returns + (rejecting ? 0 : 1), before.Attempts + 1), committed);
            Assert.Equal(audits + 1, await run.DecisionAuditCount());
            Assert.False(frame.Writer.HasPendingDrafts); Assert.False(frame.Db.ChangeTracker.HasChanges());
            Restore();
            var replay = await Command();
            Assert.True(replay.IsReplay); Assert.True(replay.CommandReceiptProven);
            Assert.Equal(rejecting ? "Rejected" : "Pending", replay.Return.Status);
            Assert.Equal(rejecting ? "2" : "1", replay.Return.Version);
            Assert.Equal(metadata.CorrelationId, replay.OriginalCorrelationId);
            Assert.Equal(committed, await run.CountsAsync()); Assert.Equal(audits + 1, await run.DecisionAuditCount());
            var original = replay;
            probe.Armed = true; probe.Fired = false;
            Assert.Equal(403, (await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(Command)).Status);
            Assert.True(probe.Fired); Assert.Equal(0, probe.Rollbacks);
            Assert.Equal(committed, await run.CountsAsync()); Assert.Equal(audits + 1, await run.DecisionAuditCount());
            Restore();
            var recovered = await Command();
            Assert.True(recovered.IsReplay); Assert.Equal(original.Return, recovered.Return);
            Assert.Equal(original.OriginalCorrelationId, recovered.OriginalCorrelationId);
            Assert.Equal(committed, await run.CountsAsync()); Assert.Equal(audits + 1, await run.DecisionAuditCount());
        }
    }

    [SqlServerFact]
    public async Task Customer_return_approval_runner_withholds_an_existing_native_receipt_after_commit_or_dispose_authority_loss()
    {
        await using var run = await Run.StartAsync();
        var source = await run.CreateDeliveredSourceAsync(100);
        foreach (var phase in new[] { "commit", "dispose" })
        foreach (var fault in new[] { "permission", "company", "actor" })
        {
            var probe = new ReturnReleaseProbe(phase);
            await using var frame = run.DecisionFrame(probe, injectCompanyDrift: true);
            var request = new RequestCustomerReturnV1(Guid.NewGuid(), source.DeliveryId, "6", "1", "SYNTHETIC native receipt", T0);
            var metadata = ReturnMetadata("approval-release-original-" + request.CustomerReturnId);
            var original = await frame.Service.RequestAsync(source.InstructionId, source.LineId, request, metadata);
            var actor = frame.User.Actor;
            var captured = new LogisticsCustomerReturnScopeV1(Company, actor, []);
            var scopes = new LogisticsCustomerReturnScope(frame.Company, frame.User, frame.Authority);
            var envelope = new LogisticsWriteEnvelope(actor, LogisticsPermissionManifestV1.CustomerReturnsRequest, [],
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey, "Web");
            var hash = LogisticsRequestHash.Compute(LogisticsCustomerReturnCommandsV1.Request, source.InstructionId,
                new { lineId = source.LineId, request });
            var counts = await run.CountsAsync(); var audits = await run.DecisionAuditCount();
            probe.OnRelease = () =>
            {
                if (fault == "permission") frame.Authority.Allowed = false;
                else if (fault == "company") frame.Company.Set(TestCompanyIds.CompanyB);
                else frame.User.Actor = "SYNTHETIC-late-actor";
            };
            Task<CustomerReturnReplayV1?> ReadOriginal() => frame.Runner.ExecuteApprovalAsync(Company,
                (_, token) => frame.Store.FindReplayAsync(envelope, hash, LogisticsCustomerReturnCommandsV1.Request, token),
                async (stock, token) =>
                {
                    await scopes.RequireStillAsync(captured, LogisticsPermissionManifestV1.CustomerReturnsDecision, token);
                    await stock.RequireStillAsync(token);
                });
            probe.Armed = true;
            Assert.Equal(403, (await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(ReadOriginal)).Status);
            Assert.True(probe.Fired); Assert.Equal(0, probe.Rollbacks);
            Assert.Equal(counts, await run.CountsAsync()); Assert.Equal(audits, await run.DecisionAuditCount());
            frame.Authority.Allowed = true; frame.Company.Set(Company); frame.User.Actor = actor;
            var retained = Assert.IsType<CustomerReturnReplayV1>(await ReadOriginal());
            Assert.Equal(request.CustomerReturnId, retained.Return!.Id);
            Assert.Equal(CustomerReturnStatus.Pending, retained.Return.Status);
            Assert.Equal(original.OriginalCorrelationId, retained.OriginalCorrelationId);
            Assert.Equal(counts, await run.CountsAsync()); Assert.Equal(audits, await run.DecisionAuditCount());
        }
    }

    // This fixture proves the native Logistics owner boundary. The separate Inventory customer-return acceptance
    // suite proves the physical participant; no synthetic stock movement is invented for this release regression.
    private sealed class ReturnReleaseProbe(string phase) : DbTransactionInterceptor
    {
        public bool Armed, Fired;
        public int Rollbacks;
        public Action? OnRelease;
        public void Configure(DbContextOptionsBuilder<LogisticsDbContext> options) =>
            options.LogTo(_ => Fire("dispose"), [RelationalEventId.TransactionDisposed]);
        private void Fire(string current)
        {
            if (!Armed || current != phase) return;
            Armed = false; Fired = true; OnRelease?.Invoke();
        }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        { Fire("commit"); return Task.CompletedTask; }
        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        { Rollbacks++; return ValueTask.FromResult(result); }
    }
}
