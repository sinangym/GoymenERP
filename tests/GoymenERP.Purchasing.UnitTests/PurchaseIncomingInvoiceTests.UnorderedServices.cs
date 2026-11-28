using System.Text.Json;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceTests
{
    [Fact]
    public void Unordered_service_can_combine_real_partial_acceptances_without_a_PO_or_price_benchmark()
    {
        var invoice = ServiceInvoice(); var first = ServiceSource(invoice, 4m, 8m); var second = ServiceSource(invoice, 6m, 6m);
        invoice.MatchUnorderedServices(1, [first, second], "matcher");
        Assert.Null(invoice.Policy); Assert.Empty(invoice.Matches); Assert.Empty(invoice.UnorderedMatches); Assert.Empty(invoice.Variances);
        Assert.Equal(100m, invoice.Amounts.Net);
        invoice.Finalize(2, Guid.NewGuid(), "finalizer", Now);
        var restored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(
            JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!.Restore();
        Assert.Equal(new[] { first, second }, restored.UnorderedServiceMatches);
        Assert.Equal(invoice.AdmissionId, restored.AdmissionId);
    }

    [Theory]
    [InlineData("company")]
    [InlineData("version")]
    [InlineData("service")]
    [InlineData("unit")]
    [InlineData("hash")]
    [InlineData("control")]
    [InlineData("acceptance-maker")]
    [InlineData("quantity")]
    public void Unordered_service_rejects_missing_control_or_changed_native_source(string changed)
    {
        var invoice = ServiceInvoice(); var source = ServiceSource(invoice, 10m, 10m);
        source = changed switch
        {
            "company" => source with { CompanyId = Guid.NewGuid() },
            "version" => source with { SourceInvoiceVersion = 2 },
            "service" => source with { ServiceTypeId = Guid.NewGuid() },
            "unit" => source with { UnitId = Guid.NewGuid() },
            "hash" => source with { AcceptanceSha256 = "" },
            "control" => source with { ControlId = Guid.Empty },
            "acceptance-maker" => source with { ControlledBy = source.AcceptanceRecordedBy },
            _ => source with { Quantity = 11m }
        };
        Assert.Throws<PurchasingRuleException>(() => invoice.MatchUnorderedServices(1, [source], "matcher"));
        Assert.Equal(1, invoice.Version); Assert.Empty(invoice.UnorderedServiceMatches);
    }

    [Fact]
    public void Same_service_occurrence_cannot_be_claimed_twice_or_exceed_its_real_quantity()
    {
        var invoice = ServiceInvoice(); var first = ServiceSource(invoice, 5m, 6m);
        Assert.Throws<PurchasingRuleException>(() => invoice.MatchUnorderedServices(1, [first, first], "matcher"));
        Assert.Equal(1, invoice.Version);
        Assert.Throws<PurchasingRuleException>(() => invoice.MatchUnorderedServices(1, [first], "matcher"));
        Assert.Equal(1, invoice.Version);
    }

    [Fact]
    public void Acceptance_control_is_not_a_second_invoice_approval()
    {
        var invoice = ServiceInvoice(); var source = ServiceSource(invoice, 10m, 10m) with { ControlledBy = invoice.RecordedBy };
        invoice.MatchUnorderedServices(1, [source], "matcher");
        Assert.Equal(2, invoice.Version);
    }

    [Fact]
    public void Historical_snapshot_omits_service_claims_and_cannot_mix_material_and_service_proofs()
    {
        var invoice = Invoice();
        Assert.DoesNotContain("UnorderedServiceMatches", JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)));
        invoice.MatchUnordered(1, [UnorderedSource(invoice)], "matcher");
        var invalid = PurchaseIncomingInvoiceSnapshot.Capture(invoice) with { UnorderedServiceMatches = [ServiceSource(ServiceInvoice(), 10m, 10m)] };
        Assert.Throws<InvalidOperationException>(() => invalid.Restore());
    }

    private static PurchaseIncomingInvoice ServiceInvoice()
    {
        var source = Invoice(); var line = source.Lines[0];
        return Copy(source, [line with { ProductId = Guid.Empty, ItemType = "Service", LinePurpose = "service", ServiceTypeId = Guid.NewGuid() }]);
    }
    private static PurchaseInvoiceAcceptedUnorderedServiceMatch ServiceSource(PurchaseIncomingInvoice invoice, decimal share, decimal accepted)
    {
        var line = invoice.Lines[0];
        return new(invoice.CompanyId, invoice.Id, invoice.Version, line.Id, Guid.NewGuid(), Guid.NewGuid(), 1,
            new string('b', 64), line.ServiceTypeId!.Value, "1", line.UnitId, Guid.NewGuid(), 1, 6, accepted, share,
            Guid.NewGuid(), new string('c', 64), "delivery-controller", "service-recorder");
    }
}
