using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using System.Globalization;
using System.Data;
using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Storage;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.WorkInbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public Task Unordered_service_real_quantity_can_be_partially_invoiced_twice_and_original_command_replays_once() => ServiceClaimsSql(false, false);
    [SqlServerFact]
    public Task Unordered_service_late_authority_loss_rolls_back_claim_revision_and_audit() => ServiceClaimsSql(true, false);
    [SqlServerFact]
    public Task Unordered_service_native_save_failure_rolls_back_claim_and_can_retry_same_key() => ServiceClaimsSql(false, true);

    [SqlServerFact]
    public Task Unordered_service_concurrent_invoices_cannot_both_claim_more_than_actual_acceptance() => ServiceClaimsSql(false, false, true);

    [SqlServerFact]
    public Task Unordered_mixed_invoice_claims_both_families_in_one_native_command_and_replays_once() => ServiceClaimsSql(false, false, mixed: true);
    [SqlServerFact]
    public Task Unordered_mixed_invoice_save_failure_rolls_back_both_claim_families_and_same_key_can_retry() => ServiceClaimsSql(false, true, mixed: true);

    [SqlServerFact]
    public Task Unordered_service_control_issuer_refuses_the_acceptance_preparer_without_native_effects() => ServiceClaimsSql(false, false, controlFault: "self");
    [SqlServerFact]
    public Task Unordered_service_control_issuer_rolls_back_on_late_control_permission_loss() => ServiceClaimsSql(false, false, controlFault: "late");

    [SqlServerFact]
    public Task Unordered_service_control_final_release_withholds_committed_and_replayed_receipts_and_disposed_reads() =>
        ServiceClaimsSql(false, false, controlFault: "release");

    /// <summary>ROL-D60: the invoice is the person's own, the receipts without an order behind its candidates are somebody else's.</summary>
    [SqlServerFact]
    public Task Unordered_receipts_of_another_person_are_neither_offered_to_nor_matched_with_a_visible_invoice() => ServiceClaimsSql(false, false, mixed: true, hidden: true);

    private static async Task ServiceClaimsSql(bool lateRevoke, bool saveFailure, bool concurrent = false, bool mixed = false, string? controlFault = null, bool hidden = false)
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        // Keep the real database/Audit scope write-once; explicitly fault only the owner-facing context.
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        ICompanyContext company = new FaultInjectedCompanyContext(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var downGuard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations.AddPurchaseUnorderedServiceAndMaterialShares().DownOperations[0]).Sql;
        await run.ExecuteAsync(downGuard);
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        PurchaseUnorderedAcceptanceRecordV1? materialOccurrence = null;
        var physicalOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        if (mixed)
        {
            materialOccurrence = await RecordPhysicalOccurrence(run, db, company, audit, writer);
            var physicalRequest = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), "SYN-MIXED-MATERIAL",
                null, null, await run.LocationOfAsync(CompanyA), Guid.NewGuid(), materialOccurrence.Source.AcceptedQuantity);
            var physicalEnvelope = PhysicalEnvelope(run, "mixed-physical", "mixed-physical-original");
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(), tx.GetDbTransaction(), CompanyA, GoodsReceiptSettings(run));
            var stock = await inventory.StageAsync(PurchaseUnorderedPhysicalReceiptHostV1.StockRequest(materialOccurrence, physicalRequest), ReceiptMetadata(run, physicalEnvelope.IdempotencyKey, physicalEnvelope.CorrelationId));
            await physicalOwner.StageAsync(materialOccurrence, physicalRequest, PurchaseUnorderedPhysicalReceiptHostV1.StockResult(stock), physicalEnvelope, _ => Task.CompletedTask, default);
            await tx.CommitAsync(); db.ChangeTracker.Clear();
        }
        var day = new DateOnly(2026, 9, 23);
        var profile = new UnitProfileV1(CompanyA, Guid.NewGuid(), "SAAT", "time", false, new(Guid.NewGuid(), 1), 2, true, day, null);
        var occurrenceRequest = new RecordPurchaseUnorderedAcceptanceV1(Guid.NewGuid(), Guid.NewGuid(), "0", materialOccurrence?.Source.SupplierPartyId ?? Guid.NewGuid(), materialOccurrence?.Source.CompanyAccountId ?? Guid.NewGuid(), "1", "1",
            new PurchaseUnorderedServiceSubjectV1(Guid.NewGuid(), "1"), profile.UnitId, profile.Profile, "10", GoodsReceiptTime,
            new(Guid.NewGuid(), 1, new string('a', 64), "SYN-service-actual"), []);
        var occurrence = new RecordPurchaseUnorderedAcceptanceV2(occurrenceRequest, day, "SYN actual delivered service");
        var occurrenceOwner = new PurchaseUnorderedAcceptanceStoreV1(db, company, audit, writer);
        var envelope = PhysicalEnvelope(run, "service-occurrence", "service-occurrence-original");
        var recorded = await occurrenceOwner.RecordOccurrenceAsync(CompanyA, occurrence, envelope, PurchaseUnorderedAcceptanceOwnerContractV1.RequestHash(occurrence),
            _ => Task.FromResult(new PurchaseUnorderedAcceptanceRecordV1(new(CompanyA, occurrenceRequest.AcceptanceId, occurrenceRequest.AcceptanceLineId, 1,
                occurrenceRequest.SupplierPartyId, occurrenceRequest.CompanyAccountId, occurrenceRequest.Subject, profile.UnitId, "10", "10", GoodsReceiptTime,
                occurrenceRequest.Evidence, []) { Declaration = new(day, occurrence.Reason) }, "1", "1", profile.Profile, envelope.ActorId, GoodsReceiptTime)), _ => Task.CompletedTask, default);
        var source = recorded.Record.Source; var type = Assert.IsType<PurchaseUnorderedServiceSubjectV1>(source.Subject);
        // Real native control issuer and transaction; only its test authority/profile ports are explicit fixtures.
        var controlRequest = new RecordPurchaseUnorderedServiceControlV1(Guid.NewGuid(), "0",
            new(source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseServiceOrderKind.ServicePurchase), PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN independent service delivered");
        var controller = controlFault == "self" ? run.Actor : Guid.NewGuid();
        var controlAuthority = new ServiceControlAuthority { RevokeAt = controlFault == "late" ? 6 : null };
        var controlProfiles = new ServiceClaimProfiles(profile);
        var controlCorrelation = new CorrelationContext(); controlCorrelation.Set("native-service-control", null, "Integration", null, null);
        var releaseBoundary = new ServiceControlReleaseBoundary(() => controlAuthority.Granted = false);
        var controlOptions = new DbContextOptionsBuilder<PurchasingDbContext>(
            (DbContextOptions<PurchasingDbContext>)db.GetService<IDbContextOptions>()).AddInterceptors(releaseBoundary);
        controlOptions.LogTo((id, _) => id == RelationalEventId.TransactionDisposed, _ => releaseBoundary.Disposed());
        await using var releaseDb = controlFault == "release" ? new PurchasingDbContext(controlOptions.Options, company) : null;
        var controlOwner = new PurchaseUnorderedServiceControlServiceV1(releaseDb ?? db, company, new FixedCurrentUser(controller, CompanyA), controlAuthority,
            controlCorrelation, controlProfiles, audit, writer, TimeProvider.System);
        if (controlFault == "release")
        {
            var controlMetadata = new PurchasingCommandMetadata("native-service-control", "native-control-original", null, GoodsReceiptTime);
            releaseBoundary.Arm("commit");
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => controlOwner.RecordAsync(controlRequest, controlMetadata))).Status);
            Assert.True(releaseBoundary.Fired);
            var retainedJson = await run.ScalarAsync<string>("SELECT RecordJson FROM purchasing.UnorderedServiceControls WHERE ControlId=@id", ("@id", controlRequest.ControlId));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedServiceControlContractV1.Command)));
            controlAuthority.Granted = true; releaseBoundary.Arm("dispose");
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => controlOwner.RecordAsync(controlRequest, controlMetadata with { CorrelationId = "unreleased-replay" }))).Status);
            Assert.True(releaseBoundary.Fired);
            controlAuthority.Granted = true; releaseBoundary.Arm("dispose");
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => controlOwner.ReadPreviewAsync(controlRequest.Subject))).Status);
            Assert.True(releaseBoundary.Fired);
            controlAuthority.Granted = true; releaseBoundary.Arm("dispose");
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => controlOwner.ReadRecordedAsync(source.AcceptanceId, source.AcceptanceLineId))).Status);
            Assert.True(releaseBoundary.Fired);
            controlAuthority.Granted = true; releaseBoundary.Arm(null);
            var recovered = await controlOwner.RecordAsync(controlRequest, controlMetadata with { CorrelationId = "authorized-replay" });
            Assert.True(recovered.IsReplay); Assert.Equal(controlMetadata.CorrelationId, recovered.OriginalCorrelationId);
            Assert.Equal(retainedJson, JsonSerializer.Serialize(recovered.Record, PurchasingJson.Options));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedServiceControls"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedServiceControlContractV1.Command)));
            Assert.Null(releaseDb!.Database.CurrentTransaction); Assert.False(releaseDb.ChangeTracker.HasChanges()); Assert.False(writer.HasPendingDrafts);
            return;
        }
        var pendingControls = new PurchaseUnorderedServiceFollowUpReadV1(db, company, new FixedCurrentUser(controller, CompanyA), controlAuthority, controlOwner);
        if (controlFault is null)
        {
            Assert.Equal(source.AcceptanceId, Assert.Single((await pendingControls.ListMineAsync(null)).Items).AcceptanceId);
            Assert.Null(await controlOwner.ReadRecordedAsync(source.AcceptanceId, source.AcceptanceLineId));
        }
        if (controlFault is not null)
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => controlOwner.RecordAsync(controlRequest,
                new("native-service-control", "native-control-original", null, GoodsReceiptTime)));
            Assert.Equal(403, refused.Status);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedServiceControls"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedServiceControlContractV1.Command)));
            return;
        }
        var controlWrite = await controlOwner.RecordAsync(controlRequest, new("native-service-control", "native-control-original", null, GoodsReceiptTime));
        Assert.False(controlWrite.IsReplay);
        var replayControl = await controlOwner.RecordAsync(controlRequest, new("native-service-control", "new-correlation", null, GoodsReceiptTime));
        Assert.True(replayControl.IsReplay); Assert.Equal("native-control-original", replayControl.OriginalCorrelationId);
        Assert.Equal(controlRequest.ControlId, (await controlOwner.ReadRecordedAsync(source.AcceptanceId, source.AcceptanceLineId))!.Request.ControlId);
        Assert.Empty((await pendingControls.ListMineAsync(null)).Items);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=@type", ("@type", PurchaseUnorderedServiceControlContractV1.Command)));
        Assert.Equal(52376, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(downGuard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedServiceControls"));
        var currency = Guid.NewGuid();
        async Task<PurchaseIncomingInvoice> AddInvoice(decimal quantity, Guid? recorder = null)
        {
            var materialLine = Guid.NewGuid();
            var goods = materialOccurrence?.Source.Subject as PurchaseUnorderedGoodsSubjectV1;
            PurchaseInvoiceImportProof? import = mixed ? new(Guid.NewGuid(), "synthetic.v1", "{}",
                JsonSerializer.Serialize(new[] { new { lineId = materialLine, productId = goods!.ProductId, unitId = materialOccurrence!.Source.UnitId, sourceLineId = "actual-line" } }),
                Guid.NewGuid(), 1, Guid.NewGuid(), 1,
                JsonSerializer.Serialize(new[] { new { id = "actual-line", unitId = materialOccurrence!.Source.UnitId,
                    profile = new { profileId = materialOccurrence!.UnitProfile.ProfileId, version = materialOccurrence!.UnitProfile.Version }, scale = 3 } }), null,
                FiscalQuantityProofVersion: PurchaseInvoiceFiscalQuantityProofReaderV1.Version) : null;
            var lines = new List<PurchaseInvoiceLine> { new(Guid.NewGuid(), 1, Guid.Empty, source.UnitId, quantity, "Service", "service", 20m,
                new(quantity * 10m, quantity * 2m, 0m), null, type.ServiceTypeId) };
            if (mixed) lines.Add(new(materialLine, 2, goods!.ProductId, materialOccurrence!.Source.UnitId, quantity, "material", "resale", 20m,
                new(quantity * 10m, quantity * 2m, 0m), null));
            var factor = mixed ? 2 : 1;
            var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), CompanyA, source.SupplierPartyId, source.CompanyAccountId,
                currency, currency, 2, 2, null, new(Guid.NewGuid(), 1, new string('d', 64), "SYN-SERVICE-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), day, import),
                new(quantity * 10m * factor, quantity * 2m * factor, 0m), null, lines,
                [new(Guid.NewGuid(), Guid.NewGuid(), 1, day.AddMonths(1), quantity * 12m * factor, null)], (recorder ?? run.Actor).ToString("D"), GoodsReceiptTime);
            db.IncomingInvoices.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, SupplierPartyId = invoice.SupplierPartyId,
                Ettn = invoice.Source.Ettn, OfficialNumber = invoice.Source.OfficialNumber, DocumentId = invoice.Source.DocumentId,
                DocumentVersion = 1, DocumentSha256 = invoice.Source.Sha256 });
            db.IncomingInvoiceRevisions.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, Version = 1, Status = 1,
                SnapshotJson = JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice), PurchasingJson.Options), RecordedAtUtc = GoodsReceiptTime });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear(); return invoice;
        }
        var person = Guid.NewGuid();
        var first = await AddInvoice(concurrent ? 6m : 4m, hidden ? person : null); var second = await AddInvoice(6m); var excess = await AddInvoice(1m);
        Guid mixedReview = Guid.Empty;
        if (mixed)
        {
            var reviewCorrelation = new CorrelationContext(); reviewCorrelation.Set("mixed-review", null, "Integration", null, null);
            var reviewOwner = new PurchaseUnorderedCommercialReviewServiceV1(db, company, new FixedCurrentUser(Guid.NewGuid(), CompanyA),
                new CommercialReviewAuthority(), reviewCorrelation, physicalOwner, audit, writer, TimeProvider.System);
            mixedReview = Guid.NewGuid();
            await reviewOwner.RecordAsync(new(mixedReview, "0", first.Id, "1", first.Lines[1].Id,
                materialOccurrence!.Source.AcceptanceId, materialOccurrence!.Source.AcceptanceLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted,
                "SYN actual material price accepted", "4"), new("mixed-review", "mixed-review-original", null, GoodsReceiptTime));
        }
        if (hidden)
        {
            await AssertHiddenReceiptsAsync(run, scope.ServiceProvider, new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physicalOwner, new ServiceClaimProfiles(profile)),
                person, first, new(controlRequest.ControlId, source.AcceptanceId), new(mixedReview, materialOccurrence!.Source.AcceptanceId));
            return;
        }

        var actor = new FixedCurrentUser(Guid.NewGuid(), CompanyA); var authority = new UnorderedInvoiceAuthority(actor);
        var correlation = new CorrelationContext(); correlation.Set("service-match", null, "Integration", null, null);
        var profiles = new ServiceClaimProfiles(profile);
        var nativeSource = new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physicalOwner, profiles);
        IPurchaseUnorderedInvoiceMatchSourceV1 reader = lateRevoke ? new ServiceClaimRevocation(nativeSource, () => authority.Granted = false) : nativeSource;
        var fault = saveFailure;
        var nativeWriter = saveFailure ? new CommercialReviewAuditWriter(writer, () => { if (fault) throw new InvalidOperationException("SYN service claim save fault"); }) : writer;
        var store = new PurchasingStore(db, company, audit, TimeProvider.System, decisionAuditWriter: nativeWriter);
        var workflow = new PurchaseIncomingInvoiceWorkflow(company, actor, authority, correlation, store, TimeProvider.System, unorderedMatching: reader);
        PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 Select(PurchaseIncomingInvoice invoice, string quantity) => new("1", [new(invoice.Lines[0].Id, controlRequest.ControlId, quantity)]);
        var metadata = new PurchasingCommandMetadata("service-claim-first", "service-claim-original", null, GoodsReceiptTime);
        if (mixed)
        {
            var request = new PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1("1", [mixedReview], [new(first.Lines[0].Id, controlRequest.ControlId, "4")]);
            if (saveFailure)
            {
                Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedMixedAsync(first.Id, request, metadata))).Status);
                Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedServiceBindings"));
                Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedMaterialShareBindings"));
                Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));
                fault = false;
            }
            var mixedMatched = await workflow.MatchUnorderedMixedAsync(first.Id, request, metadata);
            Assert.Single(mixedMatched.Invoice.UnorderedMatches!); Assert.Single(mixedMatched.Invoice.UnorderedServiceMatches!);
            Assert.True((await workflow.MatchUnorderedMixedAsync(first.Id, request, metadata with { CorrelationId = "mixed-replay" })).IsReplay);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedServiceBindings"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedMaterialShareBindings"));
            var mixedFinalized = await workflow.FinalizeAsync(first.Id, new("2"), metadata with { IdempotencyKey = "mixed-finalize" });
            Assert.Equal(80m, mixedFinalized.Invoice.Amounts.Net);
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType='purchasing.invoice.finalized.v1'"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
            return;
        }
        if (!lateRevoke)
        {
            var options = await workflow.ReadUnorderedServiceMatchOptionsAsync(first.Id, "1");
            Assert.Equal("10", Assert.Single(options.Items).AvailableQuantity);
            Assert.Equal(controlRequest.ControlId, options.Items[0].ControlId);
            Assert.Equal([first.Lines[0].Id], options.Items[0].InvoiceLineIds);
            profiles.Current = profile with { Profile = new(profile.Profile.ProfileId, 2) };
            Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.ReadUnorderedServiceMatchOptionsAsync(first.Id, "1"))).Status);
            profiles.Current = profile;
        }
        if (concurrent)
        {
            var barrier = new ServiceClaimReadBarrier();
            async Task<bool> Attempt(PurchaseIncomingInvoice invoice, string key)
            {
                await using var other = run.Factory.Services.CreateAsyncScope();
                var companies = other.ServiceProvider.GetRequiredService<ICompanyContext>(); companies.Set(CompanyA);
                var context = other.ServiceProvider.GetRequiredService<PurchasingDbContext>();
                var events = other.ServiceProvider.GetRequiredService<IAuditEventCollector>();
                var transactionWriter = other.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
                var receiptOwner = new PurchaseUnorderedPhysicalReceiptStoreV1(context, companies, events, transactionWriter, TimeProvider.System);
                var sources = new ServiceClaimBarrierSource(new PurchaseUnorderedInvoiceMatchSourceV1(context, companies, receiptOwner, profiles), barrier);
                var native = new PurchasingStore(context, companies, events, TimeProvider.System, decisionAuditWriter: transactionWriter);
                var commands = new PurchaseIncomingInvoiceWorkflow(companies, actor, new UnorderedInvoiceAuthority(actor), correlation, native,
                    TimeProvider.System, unorderedMatching: sources);
                try
                {
                    await commands.MatchUnorderedServicesAsync(invoice.Id, Select(invoice, "6"), metadata with { IdempotencyKey = key });
                    return true;
                }
                catch (PurchasingServiceException error) when (error.Status == 409) { return false; }
            }
            var outcomes = await Task.WhenAll(Attempt(first, "service-race-first"), Attempt(second, "service-race-second"));
            Assert.Single(outcomes, x => x);
            Assert.Equal(6m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceUnorderedServiceBindings"));
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedServiceBindings"));
            Assert.Equal("4", (await occurrenceOwner.ReadAsync(CompanyA, source.AcceptanceId, source.AcceptanceLineId)).Source!.UninvoicedQuantity);
            return;
        }
        if (lateRevoke || saveFailure)
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedServicesAsync(first.Id, Select(first, "4"), metadata));
            Assert.Equal(lateRevoke ? 403 : 503, refused.Status);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedServiceBindings"));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceAttempts"));
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions"));
            if (lateRevoke) return;
            fault = false;
        }
        var matched = await workflow.MatchUnorderedServicesAsync(first.Id, Select(first, "4"), metadata);
        Assert.Equal(PurchaseIncomingInvoiceStatus.Matched, matched.Invoice.Status);
        var replay = await workflow.MatchUnorderedServicesAsync(first.Id, Select(first, "4"), metadata with { CorrelationId = "replay" });
        Assert.True(replay.IsReplay); Assert.Equal("service-claim-original", replay.OriginalCorrelationId);
        Assert.Equal("6", (await occurrenceOwner.ReadAsync(CompanyA, source.AcceptanceId, source.AcceptanceLineId)).Source!.UninvoicedQuantity);
        await workflow.MatchUnorderedServicesAsync(second.Id, Select(second, "6"), metadata with { IdempotencyKey = "service-claim-second" });
        Assert.Equal("0", (await occurrenceOwner.ReadAsync(CompanyA, source.AcceptanceId, source.AcceptanceLineId)).Source!.UninvoicedQuantity);
        await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedServicesAsync(excess.Id, Select(excess, "1"), metadata with { IdempotencyKey = "service-claim-excess" }));
        Assert.Equal(10m, await run.ScalarAsync<decimal>("SELECT SUM(Quantity) FROM purchasing.InvoiceUnorderedServiceBindings"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceUnorderedServiceBindings"));
        var finalized = await workflow.FinalizeAsync(first.Id, new("2"), metadata with { IdempotencyKey = "service-finalize" });
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, finalized.Invoice.Status);
        var eventLine = Assert.Single(PurchaseIncomingInvoiceFinalizationV1.Event(finalized.Invoice.Restore()).Lines);
        Assert.Equal(type.ServiceTypeId, eventLine.ServiceTypeId); Assert.Null(eventLine.GoodsCostSource); Assert.Null(eventLine.UnorderedGoodsCostSource);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OutboxMessages WHERE EventType=@event", ("@event", PurchaseInvoiceFinalizedEventV1.EventType)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.UnorderedPhysicalReceipts"));
        company.Set(CompanyB);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchUnorderedServicesAsync(excess.Id, Select(excess, "1"), metadata))).Status);
        Assert.Equal("10", recorded.Record.Source.UninvoicedQuantity); // immutable original receipt was not rewritten
    }

    private sealed class ServiceControlAuthority : IErpAuthorityRevalidationService
    {
        public int? RevokeAt { get; init; }
        public bool Granted { get; set; } = true;
        public int Calls { get; private set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default)
        {
            Assert.Equal(PurchaseUnorderedServiceControlContractV1.Permission, permission); Calls++;
            return Task.FromResult(Granted && companyId == CompanyA && (RevokeAt is null || Calls < RevokeAt)
                ? new PermissionScope(true, true, new HashSet<string> { "SYN-SERVICE-CONTROLLER" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
        }
    }

    private sealed class ServiceControlReleaseBoundary(Action revoke) : DbTransactionInterceptor
    {
        private string? phase;
        public bool Fired { get; private set; }
        public void Arm(string? value) { phase = value; Fired = false; }
        private void Hit(string value) { if (!Fired && phase == value) { Fired = true; revoke(); } }
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken token = default)
        { Hit("commit"); return Task.CompletedTask; }
        public void Disposed() => Hit("dispose");
    }

    private sealed class ServiceClaimProfiles(UnitProfileV1 profile) : ISettingsPrerequisiteProvider
    {
        public UnitProfileV1 Current { get; set; } = profile;
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid id, DateOnly day, CancellationToken token = default) =>
            Task.FromResult(Current.UnitId == id ? Current : throw new SettingsPrerequisiteException("settings_profile_invalid"));
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid id, string operation, DateOnly day, CancellationToken token = default) => throw new NotSupportedException();
        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly day, DateOnly? value, CancellationToken token = default) => throw new NotSupportedException();
    }
    private sealed class ServiceClaimRevocation(IPurchaseUnorderedInvoiceMatchSourceV1 inner, Action after) : IPurchaseUnorderedInvoiceMatchSourceV1
    {
        public Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice, IReadOnlyList<Guid> ids, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch>> ReadServicesAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> selections, Func<CancellationToken, Task> fence, CancellationToken token = default)
        { var result = await inner.ReadServicesAsync(invoice, selections, fence, token); after(); return result; }
    }

    private sealed class ServiceClaimReadBarrier
    {
        private int arrived;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task Wait(CancellationToken token)
        {
            if (Interlocked.Increment(ref arrived) == 2) ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
        }
    }
    private sealed class ServiceClaimBarrierSource(IPurchaseUnorderedInvoiceMatchSourceV1 inner, ServiceClaimReadBarrier barrier) : IPurchaseUnorderedInvoiceMatchSourceV1
    {
        public Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedReceiptMatch>> ReadAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<Guid> ids, Func<CancellationToken, Task> fence, CancellationToken token = default) => throw new NotSupportedException();
        public async Task<IReadOnlyList<PurchaseInvoiceAcceptedUnorderedServiceMatch>> ReadServicesAsync(PurchaseIncomingInvoice invoice,
            IReadOnlyList<PurchaseUnorderedServiceInvoiceSelectionV1> selections, Func<CancellationToken, Task> fence, CancellationToken token = default)
        {
            var result = await inner.ReadServicesAsync(invoice, selections, fence, token);
            await barrier.Wait(token); await fence(token); return result;
        }
    }
}
