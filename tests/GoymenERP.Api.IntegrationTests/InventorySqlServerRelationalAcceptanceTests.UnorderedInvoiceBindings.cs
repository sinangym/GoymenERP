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
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Unordered_invoice_claim_finalizes_and_replays_in_native_ledger_without_fake_order_or_second_stock_effect() => UnorderedInvoiceBindingSql(false);
    [SqlServerFact]
    public Task Unordered_invoice_claim_late_authority_loss_preserves_recorded_invoice_and_unclaimed_receipt() => UnorderedInvoiceBindingSql(true);

    [SqlServerFact]
    public Task Unordered_invoice_binding_down_guard_allows_empty_history_and_preserves_genuine_retained_claim() =>
        UnorderedInvoiceBindingSql(false, verifyDownGuard: true);

    [SqlServerFact]
    public Task Unordered_match_options_unknown_retained_proof_returns_unavailable_without_false_candidate_or_writes() =>
        UnorderedInvoiceBindingSql(false, corruptProof: true);

    private static async Task UnorderedInvoiceBindingSql(bool revokeAfterSource, bool verifyDownGuard = false, bool corruptProof = false)
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        // Keep the real database/Audit scope write-once; explicitly fault only the owner-facing context.
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        ICompanyContext company = new FaultInjectedCompanyContext(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var migration = new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddUnorderedInvoiceReceiptBindings();
        var downGuard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        if (verifyDownGuard)
        {
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
            await run.ExecuteAsync(downGuard);
        }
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
        IAuditTransactionWriterV1 reviewWriter = writer;
        var reviewer = Guid.NewGuid(); var correlation = new CorrelationContext(); correlation.Set("review-original", null, "Integration", null, null);
        var service = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(reviewer, CompanyA), authority,
            correlation, physicalOwner, audit, reviewWriter, TimeProvider.System);
        var request = new RecordPurchaseUnorderedCommercialReviewV1(Guid.NewGuid(), "0", invoice.Id, "1", lineId,
            source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN actual invoice reviewed");
        var metadata = new PurchasingCommandMetadata("review-key", "review-original", null, GoodsReceiptTime);

        await service.RecordAsync(request, metadata);
        var matcher = new FixedCurrentUser(Guid.NewGuid(), CompanyA);
        var matchingAuthority = new UnorderedInvoiceAuthority(matcher);
        var store = new PurchasingStore(db, company, audit, TimeProvider.System, decisionAuditWriter: writer);
        var nativeSource = new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physicalOwner);
        IPurchaseUnorderedInvoiceMatchSourceV1 matchingSource = revokeAfterSource
            ? new UnorderedMatchRevocation(nativeSource, () => matchingAuthority.Granted = false) : nativeSource;
        var workflow = new PurchaseIncomingInvoiceWorkflow(company, matcher, matchingAuthority, correlation, store,
            TimeProvider.System, unorderedMatching: matchingSource);
        if (corruptProof)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE purchasing.UnorderedCommercialReviews SET RecordHash={new string('0', 64)} WHERE CompanyId={CompanyA} AND ReviewId={request.ReviewId}");
            Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "1"))).Status);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));
            Assert.False(db.ChangeTracker.HasChanges());
            return;
        }
        var options = await workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "1");
        Assert.Equal(invoice.Id, options.InvoiceId); Assert.Equal("1", options.InvoiceVersion);
        var option = Assert.Single(options.Items); Assert.Equal(request.ReviewId, option.ReviewId);
        Assert.Equal(invoice.Lines[0].Id, option.InvoiceLineId); Assert.Equal(physical.ReceiptId, option.ReceiptId);
        Assert.Equal("100.00", option.Amounts.Net); Assert.False(db.ChangeTracker.HasChanges());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));
        company.Set(CompanyB);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "1"))).Status);
        company.Set(CompanyA);
        var matchRequest = new PurchaseIncomingInvoiceUnorderedMatchRequestV1("1", [request.ReviewId]);
        var matchMetadata = new PurchasingCommandMetadata("native-unordered-match", "native-match-original", null, GoodsReceiptTime);
        if (revokeAfterSource)
        {
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
                workflow.MatchUnorderedAsync(invoice.Id, matchRequest, matchMetadata))).Status);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@event", ("@event", PurchaseInvoiceFinalizedEventV1.EventType)));
        }
        else
        {
            var matched = await workflow.MatchUnorderedAsync(invoice.Id, matchRequest, matchMetadata);
            Assert.Equal(PurchaseIncomingInvoiceStatus.Matched, matched.Invoice.Status);
            Assert.Empty(matched.Invoice.Matches); Assert.Null(matched.Invoice.Policy);
            var replay = await workflow.MatchUnorderedAsync(invoice.Id, matchRequest, matchMetadata with { CorrelationId = "match-retry" });
            Assert.True(replay.IsReplay); Assert.Equal("native-match-original", replay.OriginalCorrelationId);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
            Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "1"))).Status);
            Assert.Empty((await workflow.ReadUnorderedMatchOptionsAsync(invoice.Id, "2")).Items);
            var finalized = await workflow.FinalizeAsync(invoice.Id, new("2"), matchMetadata with { IdempotencyKey = "native-unordered-finalize" });
            Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, finalized.Invoice.Status);
            Assert.NotEqual("admitted", finalized.FinanceOutcome); // no Finance adapter was supplied in this owner fixture
            Assert.NotNull(Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(finalized.Invoice.Restore()).Lines).UnorderedGoodsCostSource);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@event", ("@event", PurchaseInvoiceFinalizedEventV1.EventType)));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceReceiptBindings"));
            if (verifyDownGuard)
            {
                const string retainedClaim = """
                    SELECT CompanyId, InvoiceId, InvoiceLineId, SourceInvoiceVersion, ReviewId, ReviewSha256,
                           AcceptanceId, AcceptanceLineId, AcceptanceVersion, ReceiptId, Quantity
                    FROM purchasing.InvoiceUnorderedReceiptBindings
                    WHERE CompanyId=@company AND InvoiceId=@invoice AND InvoiceLineId=@line
                    FOR JSON PATH, WITHOUT_ARRAY_WRAPPER
                    """;
                var parameters = new (string Name, object Value)[]
                {
                    ("@company", CompanyA), ("@invoice", invoice.Id), ("@line", lineId)
                };
                var before = await run.ScalarAsync<string>(retainedClaim, parameters);
                Assert.False(string.IsNullOrWhiteSpace(before));
                var refusal = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(downGuard));
                Assert.Equal(52373, refusal.Number);
                Assert.Contains("forward fix", refusal.Message, StringComparison.Ordinal);
                Assert.Equal(before, await run.ScalarAsync<string>(retainedClaim, parameters));
                Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedReceiptBindings"));
                Assert.Equal(beforeSnapshot, await run.ScalarAsync<string>(
                    "SELECT SnapshotJson FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Version=1", ("@id", invoice.Id)));
                Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@event",
                    ("@event", PurchaseInvoiceFinalizedEventV1.EventType)));
            }
            db.Add(new PurchaseInvoiceUnorderedReceiptBindingRow { CompanyId = CompanyB, InvoiceId = invoice.Id,
                InvoiceLineId = Guid.NewGuid(), SourceInvoiceVersion = 1, ReviewId = request.ReviewId,
                ReviewSha256 = new string('a', 64), AcceptanceId = source.AcceptanceId, AcceptanceLineId = source.AcceptanceLineId,
                AcceptanceVersion = 1, ReceiptId = physical.ReceiptId, Quantity = 1m });
            Assert.Throws<InvalidOperationException>(() => db.SaveChanges()); // tenant guard never crosses into another company's claim
            db.ChangeTracker.Clear();
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", physical.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
    }

    private sealed class UnorderedInvoiceAuthority(ICurrentUser actor) : IErpAuthorityRevalidationService
    {
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions,
            Guid companyId, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(2, permissions.Count);
            Assert.Contains(PurchasingPermissionManifestV1.OrdersPriceRead, permissions);
            Assert.Single(permissions, name => name is PurchaseIncomingInvoicePermissionNamesV1.Match
                or PurchaseIncomingInvoicePermissionNamesV1.Finalize or PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance
                or PurchaseIncomingInvoicePermissionNamesV1.Read);
            var granted = Granted && companyId == CompanyA && actor.IsAuthenticated && actor.CanAccessCompany(companyId);
            var scopes = permissions.ToDictionary(name => name, _ => granted ? new PermissionScope(true, true,
                new HashSet<string> { "SYNTHETIC-INVOICE" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
            return Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, actor.UserId!,
                new AuthorizationSnapshot("SYNTHETIC-invoice-sql-image", actor.AllowedCompanyIds, scopes)));
        }
        public bool Granted { get; set; } = true;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Assert.Contains(permission, new[] { PurchaseIncomingInvoicePermissionNamesV1.Match, PurchaseIncomingInvoicePermissionNamesV1.Finalize,
                PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, PurchaseIncomingInvoicePermissionNamesV1.Read });
            return Task.FromResult(Granted && companyId == CompanyA ? new PermissionScope(true, true,
                new HashSet<string> { "SYNTHETIC-INVOICE" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
        }
    }
    private sealed class UnorderedMatchRevocation(IPurchaseUnorderedInvoiceMatchSourceV1 inner, Action after) : IPurchaseUnorderedInvoiceMatchSourceV1
    {
        public Task<PurchaseUnorderedInvoiceMatchOptionsV1> ReadOptionsAsync(Guid invoiceId, long version, int pageIndex, RecordVisibilityV1 visibility,
            Func<CancellationToken, Task> fence, CancellationToken token = default) => inner.ReadOptionsAsync(invoiceId, version, pageIndex, visibility, fence, token);
        public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<Guid> ids, Func<CancellationToken, Task> fence, CancellationToken token = default)
        { var source = await inner.ReadAsync(invoice, ids, fence, token); after(); return source; }
    }
}
