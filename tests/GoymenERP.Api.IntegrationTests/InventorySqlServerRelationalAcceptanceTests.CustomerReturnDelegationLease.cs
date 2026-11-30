using GoymenERP.Api.LogisticsRuntime;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;
using GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    // Real native Inventory participant, shared Logistics transaction, authority rows and lease.
    // Logistics lineage is the controlled existing participant-boundary input, not a delivery E2E claim.
    [CounterpartySqlServerTheory]
    [InlineData("commit")]
    [InlineData("audit-expiry")]
    [InlineData("commit-expiry")]
    public async Task Customer_return_native_lease_holds_both_owner_effects_and_authority_until_completion_and_replays_original_receipt(string boundary)
    {
        try
        {
            await using var run = await Run.StartAsync();
            var shipment = await RecordShipmentAsync(run, "SYN-RETURN-NATIVE-LEASE", "40");
            var request = ReturnRequest(shipment, "10");
            await using var proof = await NativeFinanceDelegationProofV1.CreateAsync(run.Factory.DatabaseConnectionString,
                CompanyA, WorkDecisionHostV1.LogisticsCustomerReturn, LogisticsPermissionManifestV1.CustomerReturnsDecision);
            await run.ExecuteAsync("INSERT [identity].[RolePermissions](RoleId,PermissionCode) VALUES(@role,@permission)",
                ("@role", proof.TargetRole), ("@permission", ErpPermissions.InventoryPhysicalAllocationWrite));
            var initialClock = proof.Clock.Now;
            var before = await ReturnEffectsAsync(run, shipment.ShipmentRequest.LabelId);
            const string correlationId = "SYN-return-native-lease-original";
            const string key = "SYN-return-native-lease-key";
            var stockRequest = new LogisticsCustomerReturnStockRequestV1(CompanyA, request.CustomerReturnId, Guid.NewGuid(),
                request.LoadingInstructionLineId, Guid.NewGuid(), request.SourceShipmentId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                10m, request.InventoryMovementId, request.OccurredAtUtc);
            var commits = 0;
            if (boundary == "commit") Assert.False((await ExecuteAsync(true)).IsReplay);
            else Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => ExecuteAsync(true))).Status);
            Assert.Equal(boundary == "audit-expiry" ? 0 : 1, commits);
            if (boundary == "audit-expiry")
            {
                Assert.Equal(before, await ReturnEffectsAsync(run, shipment.ShipmentRequest.LabelId));
                Assert.Equal(0, await AuditCountAsync());
            }
            else await AssertOneEffectAsync();
            proof.Clock.Now = initialClock;
            var recovered = await ExecuteAsync(false);
            Assert.Equal(boundary != "audit-expiry", recovered.IsReplay);
            Assert.Equal(correlationId, recovered.OriginalCorrelationId);
            // A real revocation is blocked while the lease owns authority locks (the commit probe above).
            // Once released, revoking the extra participant permission must deny even original receipt replay.
            await run.ExecuteAsync("DELETE [identity].[RolePermissions] WHERE RoleId=@role AND PermissionCode=@permission",
                ("@role", proof.TargetRole), ("@permission", ErpPermissions.InventoryPhysicalAllocationWrite));
            Assert.Equal(403, (await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => ExecuteAsync(false))).Status);
            await AssertOneEffectAsync();
            await run.ExecuteAsync("INSERT [identity].[RolePermissions](RoleId,PermissionCode) VALUES(@role,@permission)",
                ("@role", proof.TargetRole), ("@permission", ErpPermissions.InventoryPhysicalAllocationWrite));
            var replay = await ExecuteAsync(false);
            Assert.True(replay.IsReplay); Assert.Equal(recovered with { IsReplay = true }, replay);
            await AssertOneEffectAsync();

            async Task<LogisticsCustomerReturnStockResultV1> ExecuteAsync(bool inject)
            {
                using var scope = run.Factory.Services.CreateScope();
                var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
                var user = new LogisticsCustomerReturnDecisionSafetyTests.SafetyUser { Actor = proof.Target.ToString("D") };
                var collector = scope.ServiceProvider.GetRequiredService<AuditEventCollector>();
                var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                var committed = new FinanceDelegationLeaseCommitted(async () =>
                {
                    await proof.AssertNativeLocksAsync(); commits++;
                    if (inject && boundary == "commit-expiry") proof.Clock.Now = initialClock.AddHours(2);
                });
                await using var db = new LogisticsDbContext(new DbContextOptionsBuilder<LogisticsDbContext>()
                    .UseSqlServer(run.Factory.DatabaseConnectionString).AddInterceptors(committed).Options, company);
                await using var services = new ServiceCollection().AddSingleton(writer)
                    .AddSingleton<ISettingsPrerequisiteProvider>(Settings(run, CompanyA)).BuildServiceProvider();
                var runner = new LogisticsCustomerReturnTransactionRunner(db, services, company, user, proof.Authority, proof.Clock);
                var correlation = new CorrelationContext(); correlation.Set(correlationId, null, "Web", null, null);
                var source = new LogisticsCustomerReturnWorkInboxSourceV1(db, new LogisticsWorkInboxFence(company, user, proof.Authority));
                var item = new WorkInboxItemV1("logistics", source.Kind, request.CustomerReturnId, "SYN-return", initialClock,
                    "/synthetic", proof.Sender.ToString("D"), [], []);
                using var lease = await proof.Factory(company, user, correlation, db).OpenAsync(proof.Id, source, item, default);
                var envelope = new LogisticsWriteEnvelope(user.Actor, LogisticsPermissionManifestV1.CustomerReturnsDecision, [],
                    correlationId, null, key, SourceChannels.Integration);
                var fences = 0;
                try
                {
                    var answer = await runner.ExecuteApprovalAsync(CompanyA, async (stock, token) =>
                    {
                        var result = await stock.StageAsync(stockRequest, envelope, token);
                        // Do not create another owner audit on an actual participant replay.
                        if (!result.IsReplay) collector.Enqueue(new(CompanyA, "logistics.synthetic.customer-return-lease.v1",
                            "Logistics.CustomerReturn", request.CustomerReturnId.ToString("D"), "ApprovalBoundary", 1, 2,
                            AuditActorTypes.User, user.Actor, LogisticsPermissionManifestV1.CustomerReturnsDecision, [], "{}", "{}",
                            "SYNTHETIC Logistics boundary audit", null, AuditAiInvolvement.None, null, SourceChannels.Integration,
                            null, null, correlationId, null, key));
                        return result;
                    }, async (stock, token) =>
                    {
                        await stock.RequireStillAsync(token); fences++;
                        if (inject && boundary == "audit-expiry" && fences == 3)
                        {
                            Assert.False(writer.HasPendingDrafts);
                            proof.Clock.Now = initialClock.AddHours(2);
                        }
                        lease.RequireCurrent(token);
                    });
                    lease.RequireOwnerCompleted(default); return answer;
                }
                finally
                {
                    Assert.Null(db.Database.CurrentTransaction); Assert.False(db.ChangeTracker.HasChanges());
                    Assert.False(writer.HasPendingDrafts);
                }
            }
            Task<int> AuditCountAsync() => run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'logistics.synthetic.customer-return-lease.v1'");
            async Task AssertOneEffectAsync()
            {
                var effects = await ReturnEffectsAsync(run, shipment.ShipmentRequest.LabelId);
                Assert.Equal((1, 1, 1, 1), (effects.ReturnMovements, effects.Commands, effects.OutboxMessages, effects.AuditEvents));
                Assert.Equal(1, await AuditCountAsync());
            }
        }
        catch (Exception error)
        {
            NativeSqlExceptionDiagnostic.WriteFailure(output.WriteLine, error);
            throw;
        }
    }
}
