using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceTests
{
    [Fact]
    public void Accepted_whole_unordered_receipt_preserves_actual_price_without_a_fabricated_order_benchmark()
    {
        var invoice = Invoice(); var source = UnorderedSource(invoice);
        invoice.MatchUnordered(1, [source], "matcher");
        Assert.Empty(invoice.Matches); Assert.Empty(invoice.Variances); Assert.Null(invoice.Policy);
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        var restored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(
            JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!.Restore();
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinancePending, restored.Status);
        Assert.Equal(source, Assert.Single(restored.UnorderedMatches));
        Assert.Equal(invoice.AdmissionId, restored.AdmissionId);
        // ALS-D99 (3): the goods arrived and were recorded, so the payable is written even without an order to name.
        var offer = GoymenERP.Modules.Purchasing.Application.Contracts.PurchaseIncomingInvoiceFinalizationV1.Finance(restored, "finalizer", "c", null);
        Assert.True(offer.ClosesEarlierDocument); Assert.Null(offer.PurchaseOrderIds);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("version")]
    [InlineData("quantity")]
    [InlineData("price")]
    [InlineData("document")]
    [InlineData("maker")]
    public void Unordered_match_rejects_changed_native_facts_without_advancing_invoice(string changed)
    {
        var invoice = Invoice(); var source = UnorderedSource(invoice);
        source = changed switch
        {
            "company" => source with { CompanyId = Guid.NewGuid() },
            "version" => source with { SourceInvoiceVersion = 2 },
            "quantity" => source with { Quantity = 9m },
            "price" => source with { Amounts = new(99m, 20m, 0m) },
            "document" => source with { DocumentId = Guid.NewGuid() },
            _ => source with { ReviewedBy = invoice.RecordedBy }
        };
        Assert.Equal(PurchaseIncomingInvoice.SourceMismatch,
            Assert.Throws<PurchasingRuleException>(() => invoice.MatchUnordered(1, [source], "matcher")).Code);
        Assert.Equal(1, invoice.Version); Assert.Empty(invoice.UnorderedMatches);
    }

    [Fact]
    public void Ordinary_snapshot_keeps_its_existing_shape_and_cannot_mix_unordered_and_ordered_claims()
    {
        var invoice = Invoice();
        var recorded = PurchaseIncomingInvoiceSnapshot.Capture(invoice);
        Assert.DoesNotContain("UnorderedMatches", JsonSerializer.Serialize(recorded));
        invoice.Match(1, [Match(invoice)], Policy(), "matcher");
        var mixed = PurchaseIncomingInvoiceSnapshot.Capture(invoice) with { UnorderedMatches = [UnorderedSource(invoice) with { SourceInvoiceVersion = 1 }] };
        Assert.Throws<InvalidOperationException>(() => mixed.Restore());
    }

    private static PurchaseInvoiceAcceptedUnorderedReceiptMatch UnorderedSource(PurchaseIncomingInvoice invoice)
    {
        var line = invoice.Lines[0];
        return new(invoice.CompanyId, invoice.Id, invoice.Version, line.Id, Guid.NewGuid(), new string('b', 64),
            "commercial-reviewer", Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "1",
            line.ProductId, "1", line.UnitId, Guid.NewGuid(), 1, 28, line.Quantity, invoice.CurrencyId,
            invoice.FunctionalCurrencyId, line.Amounts, line.FunctionalAmounts, invoice.Source.DocumentId,
            invoice.Source.DocumentVersion, invoice.Source.Sha256, invoice.Source.Ettn);
    }
}
