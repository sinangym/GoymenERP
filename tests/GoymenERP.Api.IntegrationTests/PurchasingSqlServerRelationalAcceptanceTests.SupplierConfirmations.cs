using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Supplier_confirmation_native_receipt_audit_rollback_and_final_release_replay_preserve_the_same_order_and_document_proof()
    {
        foreach (var phase in new[] { "normal", "save", "commit", "dispose" })
        {
            await using var run = await Run.StartAsync();
            var (id, _, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
            var before = await run.OrderCountsAsync(id);
            await using var scope = run.Factory.Services.CreateAsyncScope();
            // Keep the real Audit owner's write-once company; only the explicitly injected
            // command/read context drifts to B after all writes, as in the native safety fixtures.
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            ICompanyContext company = new FaultInjectedCompanyContext(); company.Set(CompanyA);
            var collector = scope.ServiceProvider.GetRequiredService<AuditEventCollector>();
            var auditWriter = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
            var release = new PurchasingGuardedFinalReleaseProbe(phase);
            var authority = new SupplierConfirmationAuthority(run.Actor, () => !release.Lost);
            var options = new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PurchasingDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company), release);
            var revokeOnSave = phase == "save";
            if (phase == "save") options.AddInterceptors(new RequestDecisionSavedInterceptor(() => { if (revokeOnSave) { authority.Granted = false; revokeOnSave = false; } }));
            options.LogTo(_ => release.Disposed(), [RelationalEventId.TransactionDisposed]);
            await using var db = new PurchasingDbContext(options.Options, company);
            var correlation = new CorrelationContext(); correlation.Set("SENTETIK-confirmation-original", null, "Integration", null, null);
            var proof = new SupplierConfirmationSqlProof();
            var owner = new PurchaseSupplierConfirmationServiceV1(db, company, new NumberTestUser { UserId = run.Actor }, authority, correlation,
                proof, collector, auditWriter, TimeProvider.System);
            var document = new PurchaseSupplierConfirmationDocumentV1(Guid.NewGuid(),2,new string('a',64));
            var command = new RecordPurchaseSupplierConfirmationV1(Guid.NewGuid(),version.ToString(System.Globalization.CultureInfo.InvariantCulture),document);
            var metadata = new PurchasingCommandMetadata("SENTETIK-confirmation-key","SENTETIK-confirmation-original",null,DateTimeOffset.UtcNow);
            var down = Assert.IsType<SqlOperation>(new RetainPurchaseSupplierConfirmations().DownOperations[0]).Sql;
            await run.ExecuteAsync(down);
            release.Armed = phase is "commit" or "dispose";
            if (phase == "normal") Assert.False((await owner.RecordAsync(id,command,metadata)).IsReplay);
            else Assert.Equal(403,(await Assert.ThrowsAsync<PurchasingServiceException>(() => owner.RecordAsync(id,command,metadata))).Status);
            var retained = phase != "save";
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Equal(retained ? 1 : 0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.SupplierConfirmations WHERE CompanyId=@company AND Id=@id",("@company",CompanyA),("@id",command.ConfirmationId)));
            Assert.Equal(retained ? 1 : 0,await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id",("@id",command.ConfirmationId.ToString("D"))));
            Assert.Equal(before,await run.OrderCountsAsync(id)); // confirmation never approves, revises or duplicates economic effects
            release.Armed = false; release.Lost = false; authority.Granted = true;
            if (phase == "save") await owner.RecordAsync(id,command,metadata);
            proof.Reads = 0; proof.Fail = true;
            var replay = await owner.RecordAsync(id,command,metadata with { CorrelationId = "SENTETIK-later" });
            Assert.True(replay.IsReplay); Assert.Equal(metadata.CorrelationId,replay.OriginalCorrelationId); Assert.Equal(0,proof.Reads);
            Assert.Equal((document.DocumentId,document.VersionNo,document.Sha256),(replay.Record.DocumentId,replay.Record.DocumentVersion,replay.Record.DocumentSha256));
            Assert.Equal(409,(await Assert.ThrowsAsync<PurchasingServiceException>(() => owner.RecordAsync(id,command with { ExpectedOrderVersion = "999" },metadata))).Status);
            var prevented = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(down)); Assert.Equal(52190,prevented.Number);
            company.Set(CompanyB); Assert.Empty((await owner.ReadAsync(id)).Items);
        }
    }
    private sealed class SupplierConfirmationSqlProof : IPurchaseSupplierConfirmationProofV1
    {
        public bool Fail; public int Reads;
        public Task<PurchaseSupplierConfirmationProofV1?> ReadAsync(Guid c,string actor,Guid order,PurchaseSupplierConfirmationDocumentV1 d,
            PurchaseSupplierConfirmationDraftV1? draft,Func<CancellationToken,Task> fence,CancellationToken t)
        { Reads++; if (Fail) throw new InvalidOperationException("Retained replay must not re-read mutable source."); return Task.FromResult<PurchaseSupplierConfirmationProofV1?>(new(c,order,d.DocumentId,d.VersionNo,d.Sha256,null,null)); }
    }
    private sealed class SupplierConfirmationAuthority(string actor,Func<bool> current) : IErpAuthorityRevalidationService
    {
        public bool Granted = true;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string p,Guid c,CancellationToken t = default) => throw new InvalidOperationException("Coherent native image required.");
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> ps,Guid c,CancellationToken t = default)
        {
            t.ThrowIfCancellationRequested();
            Assert.Equal(new[] { ErpPermissions.DocumentsFilesRead, ErpPermissions.PurchasingOrdersRead, PurchaseSupplierConfirmationV1.Permission }.Order(StringComparer.Ordinal),ps.Order(StringComparer.Ordinal));
            var grant = new PermissionScope(Granted && current(),true,new HashSet<string>{"SENTETIK-confirmation"},new HashSet<Guid>(),new HashSet<Guid>(),new HashSet<Guid>());
            return Task.FromResult<AuthorityRevalidationBatch?>(new(c,actor,new AuthorizationSnapshot("SENTETIK-current",new HashSet<Guid>{CompanyA,CompanyB},ps.ToDictionary(p=>p,_=>grant))));
        }
    }
}
