using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseIncomingInvoiceTests
{
    [Fact]
    public void Mixed_unordered_invoice_matches_both_actual_families_once_and_restores_one_admission()
    {
        var invoice = MixedUnorderedInvoice();
        var material = UnorderedSource(invoice) with { AcceptedQuantity = 10m, Amounts = invoice.Lines[0].Amounts };
        var service = MixedServiceSource(invoice);
        invoice.MatchUnorderedMixed(1, [material], [service], "matcher");
        Assert.Equal(2, invoice.Version); Assert.Null(invoice.Policy); Assert.Empty(invoice.Matches); Assert.Empty(invoice.Variances);
        Assert.Equal(100m, invoice.Amounts.Net);
        var admission = Guid.NewGuid(); invoice.Finalize(2, admission, "finalizer", Now);
        var restored = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(JsonSerializer.Serialize(PurchaseIncomingInvoiceSnapshot.Capture(invoice)))!.Restore();
        Assert.Equal(3, restored.Version); Assert.Equal(admission, restored.AdmissionId);
        Assert.Single(restored.UnorderedMatches); Assert.Single(restored.UnorderedServiceMatches);
        var effects = PurchaseIncomingInvoiceFinalizationV1.Event(restored);
        Assert.Equal(2, effects.Lines.Count); Assert.Equal(100m, effects.Lines.Sum(x => x.Net));
    }

    [Theory]
    [InlineData("stale")] [InlineData("duplicate")] [InlineData("partial")] [InlineData("control")]
    public void Mixed_match_failure_leaves_both_source_families_and_invoice_unchanged(string fault)
    {
        var invoice = MixedUnorderedInvoice(); var material = UnorderedSource(invoice) with { AcceptedQuantity = 10m, Amounts = invoice.Lines[0].Amounts };
        var service = MixedServiceSource(invoice);
        Action match = () => invoice.MatchUnorderedMixed(fault == "stale" ? 2 : 1,
            fault == "duplicate" ? [material, material] : [material],
            [fault == "partial" ? service with { Quantity = 9m } : fault == "control" ? service with { ControlId = Guid.Empty } : service], "matcher");
        if (fault == "stale") Assert.Throws<PurchasingVersionConflictException>(match);
        else Assert.Throws<PurchasingRuleException>(match);
        Assert.Equal(1, invoice.Version); Assert.Equal(PurchaseIncomingInvoiceStatus.Recorded, invoice.Status);
        Assert.Empty(invoice.UnorderedMatches); Assert.Empty(invoice.UnorderedServiceMatches); Assert.Null(invoice.AdmissionId);
    }

    private static PurchaseIncomingInvoice MixedUnorderedInvoice()
    {
        var source = Invoice(); var material = source.Lines[0] with { Amounts = new(60m, 12m, 0m) };
        var service = material with { Id = Guid.NewGuid(), LineNo = 2, ProductId = Guid.Empty, ItemType = "Service", LinePurpose = "service",
            ServiceTypeId = Guid.NewGuid(), Amounts = new(40m, 8m, 0m) };
        return Copy(source, [material, service]);
    }
    private static PurchaseInvoiceAcceptedUnorderedServiceMatch MixedServiceSource(PurchaseIncomingInvoice invoice)
    {
        var line = invoice.Lines[1];
        return new(invoice.CompanyId, invoice.Id, invoice.Version, line.Id, Guid.NewGuid(), Guid.NewGuid(), 1,
            new string('b', 64), line.ServiceTypeId!.Value, "1", line.UnitId, Guid.NewGuid(), 1, 6, 10m, 10m,
            Guid.NewGuid(), new string('c', 64), "controller", "acceptance-maker");
    }
}
