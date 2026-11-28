using System.Globalization;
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

    private static async Task ServiceClaimsSql(bool lateRevoke, bool saveFailure, bool concurrent = false)
    {
        await using var run = await Run.StartAsync();
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>(); company.Set(CompanyA);
        var db = scope.ServiceProvider.GetRequiredService<PurchasingDbContext>(); await db.Database.MigrateAsync();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        var writer = scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>();
        var day = new DateOnly(2026, 9, 23);
        var profile = new UnitProfileV1(CompanyA, Guid.NewGuid(), "SAAT", "time", false, new(Guid.NewGuid(), 1), 2, true, day, null);
        var occurrenceRequest = new RecordPurchaseUnorderedAcceptanceV1(Guid.NewGuid(), Guid.NewGuid(), "0", Guid.NewGuid(), Guid.NewGuid(), "1", "1",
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
        // Explicit synthetic native control fixture: this tests claim persistence, not unconfigured public control authority.
        var controlRequest = new RecordPurchaseUnorderedServiceControlV1(Guid.NewGuid(), "0",
            new(source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseServiceOrderKind.ServicePurchase), PurchaseUnorderedCommercialDecisionV1.Accepted, "SYN independent service delivered");
        var control = PurchaseUnorderedServiceControlRulesV1.Decide(new(recorded.Record, profile, 10m), controlRequest, Guid.NewGuid().ToString("D"), GoodsReceiptTime);
        var controlJson = JsonSerializer.Serialize(control, PurchasingJson.Options);
        db.Add(new PurchaseUnorderedServiceControlRow { CompanyId = CompanyA, ControlId = controlRequest.ControlId,
            AcceptanceId = source.AcceptanceId, AcceptanceLineId = source.AcceptanceLineId, AcceptanceVersion = 1,
            KeyHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha("synthetic-service-control"),
            RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(controlRequest, PurchasingJson.Options)),
            RecordJson = controlJson, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(controlJson), ActorId = control.ControlledBy, CorrelationId = "synthetic-control-original" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var currency = Guid.NewGuid();
        async Task<PurchaseIncomingInvoice> AddInvoice(decimal quantity)
        {
            var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), CompanyA, source.SupplierPartyId, source.CompanyAccountId,
                currency, currency, 2, 2, null, new(Guid.NewGuid(), 1, new string('d', 64), "SYN-SERVICE-" + Guid.NewGuid().ToString("N"), Guid.NewGuid(), day),
                new(quantity * 10m, quantity * 2m, 0m), null,
                [new(Guid.NewGuid(), 1, Guid.Empty, source.UnitId, quantity, "Service", "service", 20m, new(quantity * 10m, quantity * 2m, 0m), null, type.ServiceTypeId)],
                [new(Guid.NewGuid(), Guid.NewGuid(), 1, day.AddMonths(1), quantity * 12m, null)], run.Actor.ToString("D"), GoodsReceiptTime);
            db.IncomingInvoices.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, SupplierPartyId = invoice.SupplierPartyId,
                Ettn = invoice.Source.Ettn, OfficialNumber = invoice.Source.OfficialNumber, DocumentId = invoice.Source.DocumentId,
                DocumentVersion = 1, DocumentSha256 = invoice.Source.Sha256 });
            db.IncomingInvoiceRevisions.Add(new() { CompanyId = CompanyA, InvoiceId = invoice.Id, Version = 1, Status = 1,
                SnapshotJson = JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice), PurchasingJson.Options), RecordedAtUtc = GoodsReceiptTime });
            await db.SaveChangesAsync(); db.ChangeTracker.Clear(); return invoice;
        }
        var first = await AddInvoice(concurrent ? 6m : 4m); var second = await AddInvoice(6m); var excess = await AddInvoice(1m);
        var authority = new UnorderedInvoiceAuthority(); var actor = new FixedCurrentUser(Guid.NewGuid(), CompanyA);
        var correlation = new CorrelationContext(); correlation.Set("service-match", null, "Integration", null, null);
        var profiles = new ServiceClaimProfiles(profile);
        var physical = new PurchaseUnorderedPhysicalReceiptStoreV1(db, company, audit, writer, TimeProvider.System);
        var nativeSource = new PurchaseUnorderedInvoiceMatchSourceV1(db, company, physical, profiles);
        IPurchaseUnorderedInvoiceMatchSourceV1 reader = lateRevoke ? new ServiceClaimRevocation(nativeSource, () => authority.Granted = false) : nativeSource;
        var fault = saveFailure;
        var nativeWriter = saveFailure ? new CommercialReviewAuditWriter(writer, () => { if (fault) throw new InvalidOperationException("SYN service claim save fault"); }) : writer;
        var store = new PurchasingStore(db, company, audit, TimeProvider.System, decisionAuditWriter: nativeWriter);
        var workflow = new PurchaseIncomingInvoiceWorkflow(company, actor, authority, correlation, store, TimeProvider.System, unorderedMatching: reader);
        PurchaseIncomingInvoiceUnorderedServiceMatchRequestV1 Select(PurchaseIncomingInvoice invoice, string quantity) => new("1", [new(invoice.Lines[0].Id, controlRequest.ControlId, quantity)]);
        var metadata = new PurchasingCommandMetadata("service-claim-first", "service-claim-original", null, GoodsReceiptTime);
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
                var commands = new PurchaseIncomingInvoiceWorkflow(companies, actor, new UnorderedInvoiceAuthority(), correlation, native,
                    TimeProvider.System, unorderedMatching: sources);
                try
                {
                    await commands.MatchUnorderedServicesAsync(invoice.Id, Select(invoice, "6"), metadata with { IdempotencyKey = key });
                    return true;
                }
                catch (PurchasingServiceException error) when (error.Status == 409) { return false; }
            }
            var outcomes = await Task.WhenAll(Attempt(first, "service-race-first"), Attempt(second, "service-race-second"));
            Assert.Single(outcomes.Where(x => x));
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
