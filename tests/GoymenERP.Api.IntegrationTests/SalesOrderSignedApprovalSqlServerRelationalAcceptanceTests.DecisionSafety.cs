using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesOrderSignedApprovalSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Terminal_signed_refusal_rechecks_late_grant_and_context_loss_after_native_attempt_read_without_consuming_the_key()
        => TerminalSignedRefusalAuthorityAsync(afterSave: false);

    [SqlServerFact]
    public Task Terminal_signed_refusal_rolls_back_its_attempt_when_grant_or_context_is_lost_after_SQL_save()
        => TerminalSignedRefusalAuthorityAsync(afterSave: true);

    private static async Task TerminalSignedRefusalAuthorityAsync(bool afterSave)
    {
        await using var run = await Run.StartAsync();
        foreach (var staleVersion in new[] { false, true })
        foreach (var contextLoss in new[] { false, true })
        {
            var key = $"terminal-signed-{afterSave}-{staleVersion}-{contextLoss}";
            GoymenERP.Modules.Sales.Domain.Drafts.SalesOrderDraft order;
            if (staleVersion) order = await run.ApprovedOrderAsync(CompanyA, key);
            else
            {
                await using var seed = run.SalesStore(CompanyA);
                order = (await seed.Store.StoreDraftAsync(run.Envelope(key + "-draft"), Hash(key + "-draft"),
                    number => Draft(CompanyA, number, customerAcceptanceRequired: false))).Draft;
            }
            // Native Sales transaction/attempt persistence; the existing authority and current-human-context
            // ports are explicitly controlled, as in the signed success/withdrawal fence fixture.
            var context = new SignedDecisionCompany(); context.Set(CompanyA);
            var authority = new SignedWriteAuthority();
            var interceptor = new RevokeTerminalSignedAuthority(() =>
            {
                if (contextLoss) context.Set(CompanyB);
                else authority.Revoked = true;
            }, afterSave);
            var beforeAudits = await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents");
            var beforeAttempts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovalAttempts");
            var metadata = new SalesCommandMetadata(key, "terminal-signed-original", null, T0.AddHours(1));
            var request = new RecordSalesOrderSignedApprovalRequest(Guid.NewGuid(),
                (staleVersion ? order.Version - 1 : order.Version).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Task<SalesOrderSignedApprovalCommandResultV1> Send(SalesStore store) =>
                new SalesOrderSignedApprovalService(context, new SignedWriteUser(), authority,
                    new SignedWriteCorrelation(), store, TimeProvider.System, new SignedWriteDocumentPort())
                    .RecordAsync(order.Id, request, metadata);

            await using (var denied = run.SalesStore(CompanyA, interceptor))
            {
                var refusal = await Assert.ThrowsAsync<SalesDraftServiceException>(() => Send(denied.Store));
                Assert.Equal((403, "forbidden"), (refusal.Status, refusal.Code));
                Assert.True(interceptor.Fired);
            }
            Assert.Equal(beforeAttempts, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovalAttempts"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovalAttempts WHERE OrderId=@id", ("@id", order.Id)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovals WHERE OrderId=@id", ("@id", order.Id)));
            Assert.Equal(beforeAudits, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents"));

            context.Set(CompanyA); authority.Revoked = false;
            var expectedCode = staleVersion ? SalesDraftProblemCodesV1.VersionConflict : SalesOrderSignedApprovalProblemCodesV1.OrderNotApproved;
            await using (var retry = run.SalesStore(CompanyA))
            {
                var refusal = await Assert.ThrowsAsync<SalesDraftServiceException>(() => Send(retry.Store));
                Assert.Equal((409, expectedCode, false), (refusal.Status, refusal.Code, refusal.IsReplay));
            }
            await using (var replay = run.SalesStore(CompanyA))
            {
                var refusal = await Assert.ThrowsAsync<SalesDraftServiceException>(() => Send(replay.Store));
                Assert.Equal((409, expectedCode, true), (refusal.Status, refusal.Code, refusal.IsReplay));
                Assert.Equal(metadata.CorrelationId, refusal.OriginalCorrelationId);
            }
            Assert.Equal(beforeAttempts + 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovalAttempts"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.OrderSignedApprovalAttempts WHERE OrderId=@id", ("@id", order.Id)));
            Assert.Equal(beforeAudits, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents"));
        }
    }

    // Only this adversarial fixture may change its company after the native read/save.
    // Production CompanyContext remains write-once.
    private sealed class SignedDecisionCompany : ICompanyContext
    {
        public bool IsResolved { get; private set; }
        public Guid CompanyId { get; private set; }
        public void Set(Guid companyId) { CompanyId = companyId; IsResolved = true; }
    }

    private sealed class RevokeTerminalSignedAuthority(Action revoke, bool afterSave) : SaveChangesInterceptor, IDbCommandInterceptor
    {
        private int attemptReads;
        public bool Fired { get; private set; }
        public ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken token = default)
        {
            if (!afterSave && !Fired && command.CommandText.Contains("[sales].[OrderSignedApprovalAttempts]", StringComparison.Ordinal)
                && ++attemptReads == 2)
            {
                // First query is service replay lookup; second is the terminal owner's native attempt read.
                Fired = true; revoke();
            }
            return ValueTask.FromResult(result);
        }
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken token = default)
        {
            if (afterSave && !Fired && eventData.Context?.ChangeTracker.Entries()
                    .Any(entry => entry.Metadata.GetTableName() == "OrderSignedApprovalAttempts") == true)
            {
                Fired = true; revoke();
            }
            return ValueTask.FromResult(result);
        }
    }
}
