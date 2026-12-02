using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseUnorderedCommercialReviewRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Accepted)]
    [InlineData(PurchaseUnorderedCommercialDecisionV1.Refused)]
    public void Native_review_freezes_the_actual_price_and_does_not_match_finalize_or_move_any_ledger(PurchaseUnorderedCommercialDecisionV1 decision)
    {
        var world = World();
        var request = world.Request with { Decision = decision };
        var result = PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice, world.Receipt, request, "reviewer", Now);
        Assert.Equal(decision, result.Request.Decision);
        Assert.Equal((100m, 20m, 0m), (result.Facts.Amounts.Net, result.Facts.Amounts.Vat, result.Facts.Amounts.Withholding));
        Assert.Equal(world.Invoice.CurrencyId, result.Facts.CurrencyId);
        Assert.Equal(JsonSerializer.Serialize(world.Receipt, PurchasingJson.Options),
            JsonSerializer.Serialize(result.Facts.PhysicalReceipt, PurchasingJson.Options));
        Assert.Equal(PurchaseIncomingInvoiceStatus.Recorded, world.Invoice.Status);
        Assert.Equal(1, world.Invoice.Version);
        Assert.Empty(world.Invoice.Matches);
        Assert.Null(world.Invoice.AdmissionId);
        var json = JsonSerializer.Serialize(result, PurchasingJson.Options);
        Assert.DoesNotContain("expectedNet", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("orderId", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<PurchaseUnorderedCommercialReviewRecordV1>(json, PurchasingJson.Options), PurchasingJson.Options));
    }

    [Fact]
    public void Preview_reads_real_facts_without_a_review_identity_decision_reason_or_maker_decision_bypass()
    {
        var world = World();
        var subject = PurchaseUnorderedCommercialReviewContractV1.Subject(world.Request);
        var facts = PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(world.Invoice, world.Receipt, subject);
        Assert.Equal(100m, facts.Amounts.Net);
        Assert.Equal(world.Invoice.Source, facts.OfficialSource);
        var input = JsonSerializer.Serialize(subject, PurchasingJson.Options);
        Assert.DoesNotContain("reviewId", input, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("decision", input, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("reason", input, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("expectedNet", JsonSerializer.Serialize(facts, PurchasingJson.Options), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(403, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Decide(
            facts, world.Request, "invoice-preparer", Now)).Status);
        Assert.Equal(409, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(
            world.Invoice, world.Receipt, subject with { ExpectedInvoiceVersion = "2" })).Status);
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(world.Invoice,
            world.Receipt with { Occurrence = world.Receipt.Occurrence with { UnitProfile = world.Receipt.Occurrence.UnitProfile with { Version = 2 } } }, subject));
    }

    [Theory]
    [InlineData("company")] [InlineData("supplier")] [InlineData("account")] [InlineData("unit")]
    [InlineData("profile")] [InlineData("quantity")] [InlineData("acceptance-version")] [InlineData("product")]
    public void Whole_native_receipt_and_frozen_invoice_owner_proofs_must_agree(string fault)
    {
        var world = World(); var receipt = world.Receipt; var occurrence = receipt.Occurrence; var source = occurrence.Source;
        source = fault switch
        {
            "company" => source with { CompanyId = Guid.NewGuid() },
            "supplier" => source with { SupplierPartyId = Guid.NewGuid() },
            "account" => source with { CompanyAccountId = Guid.NewGuid() },
            "unit" => source with { UnitId = Guid.NewGuid() },
            "quantity" => source with { AcceptedQuantity = "9" },
            "acceptance-version" => source with { Version = 2 },
            "product" => source with { Subject = new PurchaseUnorderedGoodsSubjectV1(Guid.NewGuid(), "7") },
            _ => source,
        };
        occurrence = occurrence with { Source = source };
        if (fault == "profile") occurrence = occurrence with { UnitProfile = occurrence.UnitProfile with { Version = 2 } };
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice,
            receipt with { Occurrence = occurrence }, world.Request, "reviewer", Now));
    }

    [Theory]
    [InlineData("invoice-preparer")] [InlineData("occurrence-preparer")] [InlineData("physical-preparer")]
    public void A_preparer_cannot_accept_or_refuse_their_own_commercial_review(string actor)
    {
        var world = World();
        Assert.Equal(403, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Prepare(
            world.Invoice, world.Receipt, world.Request, actor, Now)).Status);
    }

    [Fact]
    public void Missing_frozen_profile_or_stale_invoice_version_never_turns_into_a_price_tolerance_success()
    {
        var world = World();
        Assert.Equal(409, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice,
            world.Receipt, world.Request with { ExpectedInvoiceVersion = "2" }, "reviewer", Now)).Status);
        Assert.Equal(422, Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewRulesV1.Prepare(
            world.Invoice with { Source = world.Invoice.Source with { ImportProof = null } }, world.Receipt, world.Request, "reviewer", Now)).Status);
        Assert.False(PurchaseUnorderedCommercialReviewContractV1.Valid(world.Request with { ExpectedVersion = "1" }));
        Assert.False(PurchaseUnorderedCommercialReviewContractV1.Valid(world.Request with { Reason = "" }));
    }

    [Fact]
    public void Retained_review_checks_native_identity_payload_hash_and_actor_without_mutable_master_reads()
    {
        var world = World();
        var record = PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice, world.Receipt, world.Request, "reviewer", Now);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options); var request = record.Request;
        var row = new PurchaseUnorderedCommercialReviewRow { CompanyId = world.Invoice.CompanyId, ReviewId = request.ReviewId,
            InvoiceId = world.Invoice.Id, InvoiceLineId = request.InvoiceLineId, InvoiceVersion = world.Invoice.Version,
            AcceptanceId = request.AcceptanceId, AcceptanceLineId = request.AcceptanceLineId, AcceptanceVersion = 1,
            RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = "reviewer", CorrelationId = "original",
            RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(request, PurchasingJson.Options)) };
        Assert.Equal(json, JsonSerializer.Serialize(PurchaseUnorderedCommercialReviewServiceV1.Restore(row), PurchasingJson.Options));
        row.ActorId = "foreign";
        Assert.Throws<PurchasingServiceException>(() => PurchaseUnorderedCommercialReviewServiceV1.Restore(row));
    }

    [Theory]
    [InlineData(false, "commit")]
    [InlineData(false, "dispose")]
    [InlineData(true, "commit")]
    [InlineData(true, "dispose")]
    public async Task Committed_commercial_review_withholds_after_the_last_transaction_await_and_replays_the_original_receipt(
        bool replay, string lossAt)
    {
        var world = World();
        var record = PurchaseUnorderedCommercialReviewRulesV1.Prepare(world.Invoice, world.Receipt, world.Request, "reviewer", Now);
        var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
        var retained = new PurchaseUnorderedCommercialReviewRow
        {
            CompanyId = world.Invoice.CompanyId, ReviewId = world.Request.ReviewId, InvoiceId = world.Invoice.Id,
            InvoiceLineId = world.Request.InvoiceLineId, InvoiceVersion = world.Invoice.Version,
            AcceptanceId = world.Request.AcceptanceId, AcceptanceLineId = world.Request.AcceptanceLineId, AcceptanceVersion = 1,
            KeyHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha("retained-key"),
            RequestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(world.Request, PurchasingJson.Options)),
            RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = "reviewer", CorrelationId = "first-correlation",
        };
        // Unit fault seam only: the durable owner-shaped receipt and audit counts model
        // persistence; no InMemory/SQL transaction or rollback proof is claimed here.
        PurchaseUnorderedCommercialReviewRow? stored = replay ? retained : null;
        var reviewWrites = replay ? 1 : 0; var auditWrites = replay ? 1 : 0;
        var granted = true; var revokeOnce = true; var disposed = false; var cleaned = false;
        async Task<PurchaseUnorderedCommercialReviewWriteV1> PersistAsync()
        {
            disposed = false; cleaned = false;
            var isReplay = stored is not null;
            stored ??= retained;
            if (!isReplay) { reviewWrites++; auditWrites++; }
            try
            {
                await Task.Yield(); // The commit may yield after the durable receipt exists.
                if (revokeOnce && lossAt == "commit") granted = false;
                return new(PurchaseUnorderedCommercialReviewServiceV1.Restore(stored), isReplay, stored.CorrelationId);
            }
            finally
            {
                await Task.Yield(); // Asynchronous transaction disposal follows the return expression.
                if (revokeOnce && lossAt == "dispose") granted = false;
                disposed = true; cleaned = true;
            }
        }
        Task FenceAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.True(disposed); Assert.True(cleaned);
            return granted ? Task.CompletedTask : Task.FromException(new PurchasingServiceException(403, "forbidden"));
        }
        PurchaseUnorderedCommercialReviewWriteV1? released = null;
        var refusal = await Assert.ThrowsAsync<PurchasingServiceException>(async () => released =
            await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(PersistAsync, FenceAsync, CancellationToken.None));
        Assert.Equal((403, "forbidden"), (refusal.Status, refusal.Code));
        Assert.Null(released);
        Assert.Same(retained, stored);
        Assert.Equal((1, 1), (reviewWrites, auditWrites));
        Assert.Equal(json, stored!.RecordJson);
        granted = true; revokeOnce = false;
        var retry = await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(PersistAsync, FenceAsync, CancellationToken.None);
        Assert.True(retry.IsReplay);
        Assert.Equal("first-correlation", retry.OriginalCorrelationId);
        Assert.Equal(world.Request.ReviewId, retry.Record.Request.ReviewId);
        Assert.Equal(json, JsonSerializer.Serialize(retry.Record, PurchasingJson.Options));
        Assert.Equal((1, 1), (reviewWrites, auditWrites));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commercial_preview_and_candidates_withhold_facts_if_disposal_await_loses_the_grant(bool candidates)
    {
        var world = World();
        var facts = PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(world.Invoice, world.Receipt,
            PurchaseUnorderedCommercialReviewContractV1.Subject(world.Request));
        object retained = candidates
            ? new PurchaseUnorderedCommercialCandidatesV1(facts.CompanyId, facts.InvoiceId, facts.InvoiceLineId, "1", 0, false, [facts])
            : facts;
        var disposed = false; var granted = true; var revoke = true;
        // Unit fault seam for the production shared release boundary, not native SQL/query
        // coverage: the core already committed its read but its asynchronous disposal yields.
        async Task<object> ReadCoreAsync()
        {
            disposed = false;
            try { return retained; }
            finally
            {
                await Task.Yield();
                disposed = true;
                if (revoke) granted = false;
            }
        }
        Task FenceAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.True(disposed);
            return granted ? Task.CompletedTask : Task.FromException(new PurchasingServiceException(403, "forbidden"));
        }
        object? released = null;
        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(async () => released =
            await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(ReadCoreAsync, FenceAsync, CancellationToken.None));
        Assert.Equal((403, "forbidden"), (denied.Status, denied.Code));
        Assert.Null(released);
        granted = true; revoke = false;
        var current = await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(ReadCoreAsync, FenceAsync, CancellationToken.None);
        Assert.Same(retained, current);
    }

    private static (PurchaseIncomingInvoiceSnapshot Invoice, PurchaseUnorderedPhysicalReceiptRecordV1 Receipt,
        RecordPurchaseUnorderedCommercialReviewV1 Request) World()
    {
        var company = Guid.NewGuid(); var product = Guid.NewGuid(); var unit = Guid.NewGuid(); var lineId = Guid.NewGuid();
        var supplier = Guid.NewGuid(); var account = Guid.NewGuid(); var currency = Guid.NewGuid(); var profile = Guid.NewGuid();
        var import = new PurchaseInvoiceImportProof(Guid.NewGuid(), "synthetic.v1", "{}",
            JsonSerializer.Serialize(new[] { new { lineId, productId = product, unitId = unit, sourceLineId = "line-1" } }),
            Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            JsonSerializer.Serialize(new[] { new { id = "line-1", unitId = unit, profile = new { profileId = profile, version = 1 }, scale = 0 } }),
            null, FiscalQuantityProofVersion: PurchaseInvoiceFiscalQuantityProofReaderV1.Version);
        var invoice = PurchaseIncomingInvoice.Record(Guid.NewGuid(), company, supplier, account, currency, currency, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('a', 64), "SENTETIK-NOPO", Guid.NewGuid(), new(2026, 11, 28), import),
            new(100m, 20m, 0m), null, [new(lineId, 1, product, unit, 10m, "material", "resale", 20m, new(100m, 20m, 0m), null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 28), 120m, null)], "invoice-preparer", Now);
        var source = new PurchaseUnorderedAcceptanceSourceV1(company, Guid.NewGuid(), Guid.NewGuid(), 1, supplier, account,
            new PurchaseUnorderedGoodsSubjectV1(product, "7"), unit, "10", "10", Now,
            new(Guid.NewGuid(), 1, new string('b', 64), "SENTETIK-line"), []) { Declaration = new(new(2026, 11, 28), null) };
        var occurrence = new PurchaseUnorderedAcceptanceRecordV1(source, "1", "1", new(profile, 1), "occurrence-preparer", Now);
        var physical = new RecordPurchaseUnorderedPhysicalReceiptV1(Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(),
            "SENTETIK-label", null, null, Guid.NewGuid(), Guid.NewGuid(), null, BaseQuantity: "10");
        var stock = new PurchaseUnorderedPhysicalStockResultV1(company, physical.ReceiptId, source.AcceptanceId, source.AcceptanceLineId, "1",
            product, "7", unit, profile, 1, "10", source.Declaration.BusinessDate, Now, physical.LotId, physical.LabelId, "1", physical.MovementId,
            null, null, "physical-original", "10");
        var receipt = new PurchaseUnorderedPhysicalReceiptRecordV1(occurrence, physical, stock, "physical-preparer", Now);
        var request = new RecordPurchaseUnorderedCommercialReviewV1(Guid.NewGuid(), "0", invoice.Id, "1", lineId,
            source.AcceptanceId, source.AcceptanceLineId, "1", PurchaseUnorderedCommercialDecisionV1.Accepted, "SENTETIK actual invoice price reviewed");
        return (PurchaseIncomingInvoiceSnapshot.Capture(invoice), receipt, request);
    }
}
