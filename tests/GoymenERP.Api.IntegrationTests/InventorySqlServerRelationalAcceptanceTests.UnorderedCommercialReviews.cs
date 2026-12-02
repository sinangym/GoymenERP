using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Api.PurchasingRuntime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Unordered_commercial_review_native_receipt_and_audit_replay_once_without_invoice_or_stock_mutation() => CommercialReviewSql(false);

    [SqlServerFact]
    public Task Unordered_commercial_review_late_authority_loss_rolls_back_the_review_and_actual_audit_together() => CommercialReviewSql(true);

    private static async Task CommercialReviewSql(bool revokeAfterAudit)
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        // Keep the real database/Audit scope write-once; explicitly fault only the owner-facing context.
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        ICompanyContext company = new FaultInjectedCompanyContext(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var occurrence = await RecordPhysicalOccurrence(run, db, company, audit, writer);
        var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(),
            "SYN-NOPO-COMMERCIAL", null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), occurrence.Source.AcceptedQuantity);
        var envelope = PhysicalEnvelope(run, "nopo-review-physical", "physical-original");
        var physicalOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(occurrence, physical), ReceiptMetadata(run, envelope.IdempotencyKey, envelope.CorrelationId));
            await physicalOwner.StageAsync(occurrence, physical, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), envelope, _ => Task.CompletedTask, default);
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        var source = occurrence.Source; var product = Assert.IsType<PurchaseUnorderedGoodsSubjectV1>(source.Subject);
        var lineId = Guid.NewGuid(); var currency = Guid.NewGuid();
        var import = new PurchaseInvoiceImportProof(Guid.NewGuid(), "synthetic.v1", "{}",
            JsonSerializer.Serialize(new[] { new { lineId, productId = product.ProductId, unitId = source.UnitId, sourceLineId = "actual-line" } }),
            Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            JsonSerializer.Serialize(new[] { new { id = "actual-line", unitId = source.UnitId,
                profile = new { profileId = occurrence.UnitProfile.ProfileId, version = occurrence.UnitProfile.Version }, scale = 3 } }),
            null, FiscalQuantityProofVersion: PurchaseInvoiceFiscalQuantityProofReaderV1.Version);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), CompanyA, source.SupplierPartyId, source.CompanyAccountId,
            currency, currency, 2, 2, null, new(Guid.NewGuid(), 1, new string('d', 64), "SYN-NOPO-REVIEW", Guid.NewGuid(), new(2026, 9, 23), import),
            new(100m, 20m, 0m), null,
            [new(lineId, 1, product.ProductId, source.UnitId, decimal.Parse(source.AcceptedQuantity, CultureInfo.InvariantCulture), "material", "resale", 20m, new(100m, 20m, 0m), null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 10, 23), 120m, null)], run.Actor.ToString("D"), GoodsReceiptTime);
        var snapshot = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
        db.IncomingInvoices.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, SupplierPartyId = invoice.SupplierPartyId,
            Ettn = invoice.Source.Ettn, OfficialNumber = invoice.Source.OfficialNumber, DocumentId = invoice.Source.DocumentId,
            DocumentVersion = invoice.Source.DocumentVersion, DocumentSha256 = invoice.Source.Sha256 });
        db.IncomingInvoiceRevisions.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, Version = invoice.Version,
            Status = (int)invoice.Status, SnapshotJson = JsonSerializer.Serialize(snapshot, PurchasingJson.Options), RecordedAtUtc = GoodsReceiptTime });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var beforeSnapshot = await run.ScalarAsync<string>("SELECT SnapshotJson FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", invoice.Id));
        var authority = new CommercialReviewAuthority();
        IAuditTransactionWriterV1 reviewWriter = revokeAfterAudit ? new CommercialReviewAuditWriter(writer, () => authority.Granted = false) : writer;
        var reviewer = Guid.NewGuid(); var correlation = new CorrelationContext(); correlation.Set("review-original", null, "Integration", null, null);
        var service = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(reviewer, CompanyA), authority,
            correlation, physicalOwner, audit, reviewWriter, TimeProvider.System);
        var request = new RecordPurchaseUnorderedCommercialReviewV1(Guid.NewGuid(), "0", invoice.Id, "1", lineId,
            source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN actual invoice reviewed");
        var metadata = new PurchasingCommandMetadata("review-key", "review-original", null, GoodsReceiptTime);
        var previewSubject = PurchaseUnorderedCommercialReviewContractV1.Subject(request);
        var previewOwner = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(run.Actor, CompanyA), authority,
            correlation, physicalOwner, audit, writer, TimeProvider.System);
        var candidates = await service.ReadCandidatesAsync(new(invoice.Id, lineId, "1"));
        var actualCandidate = Assert.Single(candidates.Items);
        Assert.Equal((source.AcceptanceId, source.AcceptanceLineId, physical.ReceiptId),
            (actualCandidate.PhysicalReceipt.Occurrence.Source.AcceptanceId, actualCandidate.PhysicalReceipt.Occurrence.Source.AcceptanceLineId,
                actualCandidate.PhysicalReceipt.Physical.ReceiptId));
        Assert.False(candidates.HasNext);
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ReadCandidatesAsync(new(invoice.Id, lineId, "2")))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.ReadCandidatesAsync(new(invoice.Id, lineId, "1", -1)))).Status);
        var preview = await previewOwner.ReadPreviewAsync(previewSubject);
        Assert.Equal(100m, preview.Amounts.Net);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedCommercialReviews"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedCommercialReviewContractV1.Command)));
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => previewOwner.RecordAsync(request, metadata))).Status);
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => previewOwner.ReadPreviewAsync(previewSubject with { ExpectedInvoiceVersion = "2" }))).Status);
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(snapshot,
            preview.PhysicalReceipt with { Occurrence = preview.PhysicalReceipt.Occurrence with
                { UnitProfile = preview.PhysicalReceipt.Occurrence.UnitProfile with { Version = preview.QuantityProof.UnitProfileVersion + 1 } } }, previewSubject));
        company.Set(CompanyB);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => previewOwner.ReadPreviewAsync(previewSubject))).Status);
        company.Set(CompanyA);
        authority.RevokeAt = authority.Calls + 2;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => previewOwner.ReadPreviewAsync(previewSubject))).Status);
        authority.RevokeAt = null;

        if (revokeAfterAudit)
        {
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.RecordAsync(request, metadata))).Status);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedCommercialReviews"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedCommercialReviewContractV1.Command)));
            Assert.False(reviewWriter.HasPendingDrafts);
        }
        else
        {
            var first = await service.RecordAsync(request, metadata); Assert.False(first.IsReplay);
            Assert.Empty((await service.ReadCandidatesAsync(new(invoice.Id, lineId, "1"))).Items);
            var replay = await service.RecordAsync(request, metadata with { CorrelationId = "retry-correlation" });
            Assert.True(replay.IsReplay); Assert.Equal("review-original", replay.OriginalCorrelationId);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedCommercialReviews"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedCommercialReviewContractV1.Command)));
            Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.RecordAsync(request with { Decision = PurchaseUnorderedCommercialDecisionV1.Refused }, metadata))).Status);
            authority.Granted = false;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => service.RecordAsync(request, metadata))).Status);
        }
        Assert.Equal(beforeSnapshot, await run.ScalarAsync<string>("SELECT SnapshotJson FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id", ("@id", invoice.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", physical.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
        // The history migration's Down guard on real SQL: an empty store (rolled-back review) passes, while a stored review and
        // its replay history refuse with 52372 before any destructive DDL; the review row stays.
        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddUnorderedCommercialReviewHistory().DownOperations[0]).Sql;
        if (revokeAfterAudit) await run.ExecuteAsync(guard);
        else Assert.Equal(52372, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(revokeAfterAudit ? 0 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedCommercialReviews"));
    }

    private sealed class CommercialReviewAuthority : IErpAuthorityRevalidationService
    {
        public bool Granted { get; set; } = true;
        public int Calls { get; private set; }
        public int? RevokeAt { get; set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Assert.Equal(PurchaseUnorderedCommercialReviewContractV1.Permission, permission);
            Calls++;
            return Task.FromResult(Granted && (RevokeAt is null || Calls < RevokeAt) && companyId == CompanyA ? new PermissionScope(true, true,
                new HashSet<string> { "SYNTHETIC-REVIEW" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
        }
    }
    private sealed class CommercialReviewAuditWriter(IAuditTransactionWriterV1 inner, Action after) : IAuditTransactionWriterV1
    {
        public bool HasPendingDrafts => inner.HasPendingDrafts;
        public async Task WritePendingAsync(IDbTransaction transaction, CancellationToken token = default)
        { await inner.WritePendingAsync(transaction, token); after(); }
        public void DiscardPending() => inner.DiscardPending();
    }
}
