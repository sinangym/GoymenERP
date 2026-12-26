using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Unordered_material_partial_claims_limit_legacy_whole_writer_and_replay_original_receipt() => MaterialSharesSql(false, false);
    [SqlServerFact]
    public Task Unordered_material_legacy_whole_claim_limits_new_partial_writer() => MaterialSharesSql(true, false);
    [SqlServerFact]
    public Task Unordered_material_concurrent_whole_and_partial_writers_share_one_genuine_quantity_limit() => MaterialSharesSql(false, true);

    private static async Task MaterialSharesSql(bool wholeFirst, bool concurrent)
    {
        await using var run = await Run.StartAsync(); await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(); var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var occurrence = await RecordPhysicalOccurrence(run, db, company, audit, writer); var source = occurrence.Source;
        var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SYN-MATERIAL-SHARE",
            null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), source.AcceptedQuantity);
        var physicalOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        var envelope = PhysicalEnvelope(run, "material-share-physical", "material-share-physical-original");
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(occurrence, physical), ReceiptMetadata(run, envelope.IdempotencyKey, envelope.CorrelationId));
            await physicalOwner.StageAsync(occurrence, physical, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), envelope, _ => Task.CompletedTask, default);
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        var product = Assert.IsType<PurchaseUnorderedGoodsSubjectV1>(source.Subject); var currency = Guid.NewGuid();
        var accepted = decimal.Parse(source.AcceptedQuantity, CultureInfo.InvariantCulture);
        var correlation = new CorrelationContext(); correlation.Set("material-share", null, "Integration", null, null);
        var reviewer = Guid.NewGuid();
        var reviews = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(reviewer, CompanyA), new CommercialReviewAuthority(),
            correlation, physicalOwner, audit, writer, TimeProvider.System);
        Task<(PurchaseIncomingInvoice Invoice, Guid ReviewId)> AddInvoice(decimal quantity, bool legacy) =>
            AddMaterialInvoiceAsync(run, db, reviews, occurrence, currency, quantity, legacy, 3);
        var whole = await AddInvoice(accepted, true); var partial = await AddInvoice(4m, false); var tail = await AddInvoice(accepted - 4m, false);
        var actor = new FixedCurrentUser(Guid.NewGuid(), CompanyA); var authority = new UnorderedInvoiceAuthority(actor);
        var nativeSource = new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physicalOwner);
        var store = new PurchasingStore(db, company, audit, TimeProvider.System, decisionAuditWriter: writer);
        var workflow = new PurchaseIncomingInvoiceWorkflow(company, actor, authority, correlation, store, TimeProvider.System, unorderedMatching: nativeSource);
        var metadata = new PurchasingCommandMetadata("partial-match", "partial-original", null, GoodsReceiptTime);
        if (concurrent)
        {
            var barrier = new ServiceClaimReadBarrier();
            async Task<bool> Attempt((PurchaseIncomingInvoice Invoice, Guid ReviewId) item, string key)
            {
                await using var other = run.Factory.Services.CreateAsyncScope();
                var companies = other.ServiceProvider.GetRequiredService<ICompanyContext>(); companies.Set(CompanyA);
                var context = other.ServiceProvider.GetRequiredService<PurchasingDbContext>();
                var events = other.ServiceProvider.GetRequiredService<IAuditEventCollector>(); var tw = other.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                var receipts = new PurchaseUnorderedPhysicalReceiptStoreV1(context, companies, events, tw, TimeProvider.System);
                var sources = new MaterialClaimBarrierSource(new PurchaseUnorderedInvoiceMatchSourceV1(context, companies, receipts), barrier);
                var native = new PurchasingStore(context, companies, events, TimeProvider.System, decisionAuditWriter: tw);
                var commands = new PurchaseIncomingInvoiceWorkflow(companies, actor, new UnorderedInvoiceAuthority(actor), correlation, native, TimeProvider.System, unorderedMatching: sources);
                try { await commands.MatchUnorderedAsync(item.Invoice.Id, new("1", [item.ReviewId]), metadata with { IdempotencyKey = key }); return true; }
                catch (PurchasingServiceException error) when (error.Status == 409) { return false; }
            }
            var result = await Task.WhenAll(Attempt(whole, "race-whole"), Attempt(partial, "race-partial"));
            Assert.Single(result, x => x);
            var total = await run.ScalarAsync<decimal>("SELECT (SELECT COALESCE(SUM(Quantity),0) FROM purchasing.InvoiceUnorderedReceiptBindings) + (SELECT COALESCE(SUM(Quantity),0) FROM purchasing.InvoiceUnorderedMaterialShareBindings)");
            Assert.Equal(result[0] ? accepted : 4m, total);
        }
        else if (wholeFirst)
        {
            await workflow.MatchUnorderedAsync(whole.Invoice.Id, new("1", [whole.ReviewId]), metadata with { IdempotencyKey = "whole-match" });
            await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedAsync(partial.Invoice.Id, new("1", [partial.ReviewId]), metadata));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedMaterialShareBindings"));
        }
        else
        {
            var options = await workflow.ReadUnorderedMatchOptionsAsync(partial.Invoice.Id, "1");
            Assert.Equal(source.AcceptedQuantity, Assert.Single(options.Items).AcceptedQuantity);
            await workflow.MatchUnorderedAsync(partial.Invoice.Id, new("1", [partial.ReviewId]), metadata);
            Assert.True((await workflow.MatchUnorderedAsync(partial.Invoice.Id, new("1", [partial.ReviewId]), metadata with { CorrelationId = "retry" })).IsReplay);
            await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedAsync(whole.Invoice.Id, new("1", [whole.ReviewId]), metadata with { IdempotencyKey = "whole-after-partial" }));
            await workflow.MatchUnorderedAsync(tail.Invoice.Id, new("1", [tail.ReviewId]), metadata with { IdempotencyKey = "tail" });
            var finalized = await workflow.FinalizeAsync(partial.Invoice.Id, new("2"), metadata with { IdempotencyKey = "partial-finalize" });
            var cost = Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(finalized.Invoice.Restore()).Lines);
            Assert.Null(cost.UnorderedGoodsCostSource); Assert.Equal(4m, Assert.Single(cost.UnorderedGoodsCostShares!).MatchedQuantity);
            Assert.Equal(accepted, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceUnorderedMaterialShareBindings"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", physical.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
        Assert.Equal(source.AcceptedQuantity, occurrence.Source.UninvoicedQuantity);
    }

    private static async Task<(PurchaseIncomingInvoice Invoice, Guid ReviewId)> AddMaterialInvoiceAsync(Run run, PurchasingDbContext db,
        PurchaseUnorderedCommercialReviewServiceV1 reviews, PurchaseUnorderedAcceptanceRecordV1 occurrence, Guid currency, decimal quantity, bool legacy, int scale)
    {
        var source = occurrence.Source; var product = Assert.IsType<PurchaseUnorderedGoodsSubjectV1>(source.Subject);
        var line = Guid.NewGuid();
        var import = new PurchaseInvoiceImportProof(Guid.NewGuid(), "synthetic.v1", "{}",
            JsonSerializer.Serialize(new[] { new { lineId = line, productId = product.ProductId, unitId = source.UnitId, sourceLineId = "actual-line" } }),
            Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            JsonSerializer.Serialize(new[] { new { id = "actual-line", unitId = source.UnitId,
                profile = new { profileId = occurrence.UnitProfile.ProfileId, version = occurrence.UnitProfile.Version }, scale } }), null,
            FiscalQuantityProofVersion: PurchaseInvoiceFiscalQuantityProofReaderV1.Version);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), CompanyA, source.SupplierPartyId, source.CompanyAccountId, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('d', 64), "SYN-MATERIAL-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), new(2026, 9, 23), import),
            new(100m, 20m, 0m), null, [new(line, 1, product.ProductId, source.UnitId, quantity, "material", "resale", 20m, new(100m, 20m, 0m), null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 10, 23), 120m, null)], run.Actor.ToString("D"), GoodsReceiptTime);
        db.IncomingInvoices.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, SupplierPartyId = invoice.SupplierPartyId,
            Ettn = invoice.Source.Ettn, OfficialNumber = invoice.Source.OfficialNumber, DocumentId = invoice.Source.DocumentId,
            DocumentVersion = 1, DocumentSha256 = invoice.Source.Sha256 });
        db.IncomingInvoiceRevisions.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, Version = 1, Status = 1,
            SnapshotJson = JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice), PurchasingJson.Options), RecordedAtUtc = GoodsReceiptTime });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var request = new RecordPurchaseUnorderedCommercialReviewV1(Guid.NewGuid(), "0", invoice.Id, "1", line,
            source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN actual invoice price accepted",
            legacy ? null : PurchaseAcceptanceParticipantContractV1.FormatQuantity(quantity));
        await reviews.RecordAsync(request, new("review-" + invoice.Id.ToString("N"), "material-review", null, GoodsReceiptTime));
        return (invoice, request.ReviewId);
    }

    private sealed class MaterialClaimBarrierSource(IPurchaseUnorderedInvoiceMatchSourceV1 inner, ServiceClaimReadBarrier barrier) : IPurchaseUnorderedInvoiceMatchSourceV1
    {
        public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<Guid> ids, Func<CancellationToken, Task> fence, CancellationToken token = default)
        { var result = await inner.ReadAsync(invoice, ids, fence, token); await barrier.Wait(token); await fence(token); return result; }
    }
}
