using System.Text.Json;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using static GoymenERP.Sales.UnitTests.SalesCustomerReturnFixtures;

namespace GoymenERP.Sales.UnitTests;

/// <summary>The additive <c>lines</c> and <c>drift</c> fields of the <c>sales.return-invoice.finalized.v1</c> payload.</summary>
public sealed class SalesCustomerReturnFinalizedPayloadTests
{
    private static readonly string[] LineFields = ["lineNo", "itemType", "buyerSituation", "exemptionCode", "vatPercent", "net", "vat", "withholding", "lineTotal", "drift",
        "functionalNet", "functionalVat", "functionalWithholding", "functionalLineTotal", "functionalDrift"];

    private static readonly Guid ReturnId = Guid.Parse("acacacac-acac-4cac-8cac-acacacacacac");
    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<SalesCustomerReturnPrior>> NoPriors =
        new Dictionary<Guid, IReadOnlyList<SalesCustomerReturnPrior>>();

    private static JsonElement Payload(SalesInvoice invoice, params SalesCustomerReturnLineInput[] lines) =>
        Payload(invoice, true, lines);

    private static JsonElement Payload(SalesInvoice invoice, bool original, params SalesCustomerReturnLineInput[] lines)
    {
        var item = SalesCustomerReturn.Create(ReturnId, Company, invoice, ShipmentOf(1), "IADE-SENTETIK-1", Day, lines, NoPriors,
            Preparer, Now);
        using var document = JsonDocument.Parse(SalesStore.CustomerReturnFinalizedPayload(item, original ? invoice : null));
        return document.RootElement.Clone();
    }

    private static decimal Number(JsonElement element, string name) => element.GetProperty(name).GetDecimal();

    [Fact]
    public void A_partial_return_of_one_line_publishes_that_one_line_with_the_frozen_amounts()
    {
        var root = Payload(TlInvoice(new StoredLine(2m, 200.00m, 40.00m, 0m, NetUnitPrice: 100m)),
            new SalesCustomerReturnLineInput(LineId(1), 1m));

        var line = Assert.Single(root.GetProperty("lines").EnumerateArray());
        Assert.Equal(LineFields, line.EnumerateObject().Select(property => property.Name));
        Assert.Equal((1, 20m, 100.00m, 20.00m, 0m, 120.00m, 0m), (line.GetProperty("lineNo").GetInt32(), Number(line, "vatPercent"),
            Number(line, "net"), Number(line, "vat"), Number(line, "withholding"), Number(line, "lineTotal"), Number(line, "drift")));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("functionalNet").ValueKind);
        Assert.Equal((120.00m, 0m), (Number(root, "lineTotal"), Number(root, "drift")));
    }

    [Fact]
    public void Two_vat_rates_publish_two_lines_whose_sums_are_exactly_the_document_totals_and_keep_the_drift_visible()
    {
        // Line 1 returns a third of 100.01 + 20.00: 33.34 + 6.67 against a proportioned total of 40.00, one kuruş of drift.
        var root = Payload(
            UsdInvoice(30m,
                new StoredLine(3m, 100.01m, 20.00m, 0m, NetUnitPrice: 33.3367m, Tl: (3000.30m, 600.00m, 0m)),
                new StoredLine(1m, 50.00m, 5.00m, 0m, NetUnitPrice: 50m, VatPercent: 10m, ShipmentId: ShipmentOf(1),
                    Tl: (1500.00m, 150.00m, 0m))),
            new SalesCustomerReturnLineInput(LineId(1), 1m), new SalesCustomerReturnLineInput(LineId(2), 1m));

        var lines = root.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal([20m, 10m], lines.Select(line => Number(line, "vatPercent")));
        Assert.Equal((-0.01m, 0m), (Number(lines[0], "drift"), Number(lines[1], "drift")));
        foreach (var name in new[] { "net", "vat", "withholding", "lineTotal", "drift", "functionalNet", "functionalVat",
            "functionalWithholding", "functionalLineTotal", "functionalDrift" })
        {
            Assert.Equal(Number(root, name), lines.Sum(line => Number(line, name)));
        }
    }

    [Fact]
    public void A_scrap_line_and_a_normal_line_of_one_return_keep_their_own_kind_from_the_original_invoice()
    {
        var invoice = TlInvoice(
            new StoredLine(1m, 100.00m, 20.00m, 0m, NetUnitPrice: 100m, ItemType: "Scrap", ExemptionCode: "SENTETIK-301"),
            new StoredLine(1m, 50.00m, 10.00m, 0m, NetUnitPrice: 50m, ShipmentId: ShipmentOf(1)));
        SalesCustomerReturnLineInput[] returned = [new(LineId(1), 1m), new(LineId(2), 1m)];

        var lines = Payload(invoice, returned).GetProperty("lines").EnumerateArray().ToArray();
        var unknown = Payload(invoice, false, returned).GetProperty("lines").EnumerateArray().ToArray();

        Assert.Equal(["Scrap", "Steel"], lines.Select(line => line.GetProperty("itemType").GetString()));
        Assert.All(lines, line => Assert.Equal("Normal", line.GetProperty("buyerSituation").GetString()));
        Assert.All(unknown, line => Assert.Equal(JsonValueKind.Null, line.GetProperty("itemType").ValueKind));
        Assert.Equal(["SENTETIK-301", null], lines.Select(line => line.GetProperty("exemptionCode").GetString()));
        Assert.All(unknown, line => Assert.Equal(JsonValueKind.Null, line.GetProperty("exemptionCode").ValueKind));
    }

    [Fact]
    public void The_fields_published_before_the_line_list_keep_their_names_and_order()
    {
        var root = Payload(TlInvoice(new StoredLine(2m, 200.00m, 40.00m, 0m, NetUnitPrice: 100m)),
            new SalesCustomerReturnLineInput(LineId(1), 1m));

        Assert.Equal(["customerReturnId", "companyId", "version", "originalInvoiceId", "originalDocumentNo", "shipmentId",
            "customerDocumentNo", "customerDocumentDate", "partyId", "companyAccountId", "currencyId", "amountScale", "rate",
            "functionalCurrencyId", "functionalScale", "net", "vat", "withholding", "lineTotal", "functionalNet", "functionalVat",
            "functionalWithholding", "functionalLineTotal", "finalizedBy", "finalizedAtUtc", "financeAcceptanceId",
            "drift", "functionalDrift", "lines"], root.EnumerateObject().Select(property => property.Name));
    }
}
