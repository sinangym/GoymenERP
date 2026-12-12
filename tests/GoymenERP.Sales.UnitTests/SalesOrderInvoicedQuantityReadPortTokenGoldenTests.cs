using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-3 Delta Review A (P3): service invoice lines entered the invoiced-quantity read (Issue #1189 P2-2) without changing a
/// stock-only order's answer or token. The token hashes the discovery, the source versions, the lines and the cancelled proofs
/// as Web JSON; this golden pins the exact pre-B2c-3 bytes of a stock-only discovery and line, so a consumer holding an older
/// token of such an order never sees it change.
/// </summary>
public sealed class SalesOrderInvoicedQuantityReadPortTokenGoldenTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Order = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Invoice = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid InvoiceLine = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Shipment = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid OrderLine = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Unit = Guid.Parse("77777777-7777-4777-8777-777777777777");

    private static object Nested(string name, params object?[] arguments)
    {
        var type = typeof(SalesOrderInvoicedQuantityReadPortV1).GetNestedType(name, BindingFlags.NonPublic)!;
        return Activator.CreateInstance(type, arguments)!;
    }

    private static object StockOnlyDiscovery()
    {
        var normalType = typeof(SalesOrderInvoicedQuantityReadPortV1).GetNestedType("NormalLine", BindingFlags.NonPublic)!;
        var subcontractType = typeof(SalesOrderInvoicedQuantityReadPortV1).GetNestedType("SubcontractHeader", BindingFlags.NonPublic)!;
        var serviceType = typeof(SalesOrderInvoicedQuantityReadPortV1).GetNestedType("ServiceLine", BindingFlags.NonPublic)!;
        var normal = Array.CreateInstance(normalType, 1);
        normal.SetValue(Nested("NormalLine", Invoice, InvoiceLine, Shipment, null, 3, 5L), 0);
        // A stock-only order discovers no service line: the port stores null, never an empty array.
        return Nested("Discovery", normal, Array.CreateInstance(subcontractType, 0), null);
    }

    [Fact]
    public void A_stock_only_discovery_and_line_serialize_to_the_pre_service_line_bytes()
    {
        Assert.Equal(
            "{\"normal\":[{\"invoiceId\":\"33333333-3333-4333-8333-333333333333\",\"lineId\":\"44444444-4444-4444-8444-444444444444\","
            + "\"shipmentId\":\"55555555-5555-4555-8555-555555555555\",\"releasedAtUtc\":null,\"state\":3,\"version\":5}],\"subcontract\":[]}",
            JsonSerializer.Serialize(StockOnlyDiscovery(), Json));
        Assert.Equal(
            "{\"invoiceId\":\"33333333-3333-4333-8333-333333333333\",\"invoiceLineId\":\"44444444-4444-4444-8444-444444444444\","
            + "\"salesOrderLineId\":\"66666666-6666-4666-8666-666666666666\",\"unitId\":\"77777777-7777-4777-8777-777777777777\","
            + "\"quantity\":4.5,\"invoiceKind\":\"Normal\",\"sourceVersion\":\"" + new string('a', 64) + "\"}",
            JsonSerializer.Serialize(StockLine(), Json));
    }

    [Fact]
    public void A_stock_only_order_token_is_pinned()
    {
        var after = StockOnlyDiscovery();
        var versions = new List<string> { new('b', 64) };
        var lines = new List<SalesOrderInvoicedQuantityLineV1> { StockLine() };
        var cancelledProofs = Array.Empty<SalesOrderCancelledInvoiceProofV1>();
        // The port's own expression (SalesOrderInvoicedQuantityReadPortV1, the Available answer's source version).
        var token = ISalesOrderInvoicedQuantityReadPortV1.SourceVersionPrefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(new { companyId = Company, salesOrderId = Order, after, versions, lines, cancelledProofs }, Json)))).ToLowerInvariant();
        Assert.Equal(ISalesOrderInvoicedQuantityReadPortV1.SourceVersionPrefix + Sha(
            "{\"companyId\":\"11111111-1111-4111-8111-111111111111\",\"salesOrderId\":\"22222222-2222-4222-8222-222222222222\","
            + "\"after\":{\"normal\":[{\"invoiceId\":\"33333333-3333-4333-8333-333333333333\",\"lineId\":\"44444444-4444-4444-8444-444444444444\","
            + "\"shipmentId\":\"55555555-5555-4555-8555-555555555555\",\"releasedAtUtc\":null,\"state\":3,\"version\":5}],\"subcontract\":[]},"
            + "\"versions\":[\"" + new string('b', 64) + "\"],"
            + "\"lines\":[{\"invoiceId\":\"33333333-3333-4333-8333-333333333333\",\"invoiceLineId\":\"44444444-4444-4444-8444-444444444444\","
            + "\"salesOrderLineId\":\"66666666-6666-4666-8666-666666666666\",\"unitId\":\"77777777-7777-4777-8777-777777777777\","
            + "\"quantity\":4.5,\"invoiceKind\":\"Normal\",\"sourceVersion\":\"" + new string('a', 64) + "\"}],\"cancelledProofs\":[]}"),
            token);
    }

    [Fact]
    public void A_service_line_adds_its_members_only_when_present()
    {
        var withService = JsonSerializer.Serialize(StockLine() with { AdmissionId = Invoice, FinalizedVersion = 4 }, Json);
        Assert.EndsWith(",\"admissionId\":\"33333333-3333-4333-8333-333333333333\",\"finalizedVersion\":4}", withService);
    }

    private static SalesOrderInvoicedQuantityLineV1 StockLine() =>
        new(Invoice, InvoiceLine, OrderLine, Unit, 4.5m, "Normal", new string('a', 64));

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
