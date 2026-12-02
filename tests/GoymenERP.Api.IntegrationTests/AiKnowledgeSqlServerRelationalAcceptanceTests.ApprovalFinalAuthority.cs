using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure;
using GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AiKnowledgeSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Approval_and_withdrawal_revoke_after_SQL_save_roll_back_state_attempt_and_audit_then_the_original_key_retries_once()
    {
        await WithDatabaseAsync(async connection =>
        {
            var approve = new AiKnowledgeCommandMetadataV1("final-permission-approve", "corr-final-permission-approve", null);
            var withdraw = new AiKnowledgeCommandMetadataV1("final-permission-withdraw", "corr-final-permission-withdraw", null);
            await using (var rejected = new ApprovalFinalAuthorityScope(connection, true))
            {
                var error = await Assert.ThrowsAsync<AiKnowledgeException>(() => rejected.Service.ApproveAsync(new("decision-index", PackageSha), approve));
                Assert.Equal(403, error.Status); Assert.True(rejected.Authority.Revoked);
                Assert.Empty(await rejected.Database.Approvals.AsNoTracking().ToArrayAsync());
                Assert.Empty(await rejected.Database.Attempts.AsNoTracking().ToArrayAsync());
                Assert.Equal(0, await ApprovalBoundaryAuditCountAsync(rejected.Database, approve.CorrelationId));
            }
            Guid id;
            await using (var accepted = new ApprovalFinalAuthorityScope(connection, false))
            {
                var result = await accepted.Service.ApproveAsync(new("decision-index", PackageSha), approve);
                id = result.Approval.Id; Assert.False(result.IsReplay);
                Assert.True((await accepted.Service.ApproveAsync(new("decision-index", PackageSha), approve)).IsReplay);
                Assert.Equal(1, await ApprovalBoundaryAuditCountAsync(accepted.Database, approve.CorrelationId));
            }
            await using (var rejected = new ApprovalFinalAuthorityScope(connection, true))
            {
                var error = await Assert.ThrowsAsync<AiKnowledgeException>(() => rejected.Service.WithdrawAsync(id, new("1", "SENTETIK native withdrawal"), withdraw));
                Assert.Equal(403, error.Status); Assert.True(rejected.Authority.Revoked);
                var actual = await rejected.Database.Approvals.AsNoTracking().SingleAsync();
                Assert.Equal((1L, (int)AiKnowledgeApprovalStatusV1.Approved), (actual.Version, actual.Status));
                Assert.Single(await rejected.Database.Attempts.AsNoTracking().ToArrayAsync());
                Assert.Equal(0, await ApprovalBoundaryAuditCountAsync(rejected.Database, withdraw.CorrelationId));
            }
            await using (var accepted = new ApprovalFinalAuthorityScope(connection, false))
            {
                var result = await accepted.Service.WithdrawAsync(id, new("1", "SENTETIK native withdrawal"), withdraw);
                Assert.False(result.IsReplay); Assert.Equal("2", result.Approval.Version);
                Assert.True((await accepted.Service.WithdrawAsync(id, new("1", "SENTETIK native withdrawal"), withdraw)).IsReplay);
                // A fresh SQL scope must replay the immutable original approval, not the
                // withdrawn row's current wire state. It must not activate the package again.
                await using var replayScope = new ApprovalFinalAuthorityScope(connection, false);
                var replay = await replayScope.Service.ApproveAsync(new("decision-index", PackageSha), approve);
                Assert.True(replay.IsReplay); Assert.Equal(id, replay.Approval.Id);
                Assert.Equal((AiKnowledgeApprovalV1.WireStatus(AiKnowledgeApprovalStatusV1.Approved), "1"),
                    (replay.Approval.Status, replay.Approval.Version));
                Assert.Null(replay.Approval.WithdrawnByUserId); Assert.Null(replay.Approval.WithdrawnAtUtc);
                Assert.Null(replay.Approval.WithdrawnOriginCompanyId); Assert.Null(replay.Approval.WithdrawReason);
                Assert.Equal(approve.CorrelationId, replay.OriginalCorrelationId);
                Assert.Equal(AiKnowledgeApprovalStateV1.NotApproved,
                    await new AiKnowledgeApprovalReaderV1(replayScope.Database)
                        .GetStateAsync(AiKnowledgeSourceKindV1.DecisionIndex, PackageSha));
                Assert.Equal(2L, (await replayScope.Database.Approvals.AsNoTracking().SingleAsync()).Version);
                Assert.Equal(2, await accepted.Database.Attempts.CountAsync());
                Assert.Equal(1, await ApprovalBoundaryAuditCountAsync(accepted.Database, withdraw.CorrelationId));
            }
        });
    }

    private static Task<int> ApprovalBoundaryAuditCountAsync(AiKnowledgeDbContext database, string correlation) =>
        database.Set<AuditEvent>().CountAsync(x => x.CorrelationId == correlation);

    private sealed class ApprovalFinalAuthorityScope : IAsyncDisposable
    {
        public AiKnowledgeDbContext Database { get; }
        public ApprovalBoundaryAuthority Authority { get; } = new();
        public AiKnowledgeApprovalServiceV1 Service { get; }
        public ApprovalFinalAuthorityScope(string connection, bool revokeAfterSave)
        {
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<AiKnowledgeDbContext>()
                .UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AiKnowledgeDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company), new ApprovalFinalSaveObserver(Authority, revokeAfterSave)).Options;
            Database = new AiKnowledgeDbContext(options, company);
            Service = new AiKnowledgeApprovalServiceV1(Database, company, new SqlUser(), Authority, new SqlCatalog(), collector, new SqlCorrelation(), TimeProvider.System);
        }
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }
    private sealed class ApprovalBoundaryAuthority : IErpAuthorityRevalidationService
    {
        public bool Revoked { get; set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) =>
            Task.FromResult(!Revoked && permission == ErpPermissions.AiKnowledgeApprove && companyId == TestCompanyIds.CompanyA
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-KNOWLEDGE-APPROVAL" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }
    private sealed class ApprovalFinalSaveObserver(ApprovalBoundaryAuthority authority, bool revoke) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken token = default)
        {
            if (revoke && eventData.Context!.ChangeTracker.Entries<AiKnowledgeApprovalRow>().Any()) authority.Revoked = true;
            return ValueTask.FromResult(result);
        }
    }
}
