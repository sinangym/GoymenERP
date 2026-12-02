using System.Net;
using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingUnorderedAcceptancesHttpAcceptanceTests
{
    private static string UnorderedPhysicalPath => $"{PurchasingEndpoints.UnorderedAcceptancesPath}/{AcceptanceId:D}/lines/{PurchaseOrderLineId:D}";
    private static RecordPurchaseUnorderedPhysicalReceiptV1 PhysicalHttpRequest() => new(Guid.NewGuid(), "1", Guid.NewGuid(),
        Guid.NewGuid(), "SENTETIK-physical-label", null, null, Guid.NewGuid(), Guid.NewGuid(), "2");

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Unordered_physical_command_uses_native_receipt_and_original_key_without_creating_an_order(bool baseUnit)
    {
        var owner = new UnorderedPhysicalHttpOwner();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPurchaseUnorderedPhysicalReceiptServiceV1>();
            services.AddSingleton<IPurchaseUnorderedPhysicalReceiptServiceV1>(owner);
        }));
        using var client = CreateClient(host);
        var request = PhysicalHttpRequest();
        if (baseUnit) request = request with { MeasuredQuantityKg = null, BaseQuantity = "2" };
        using var response = await client.SendAsync(Post(UnorderedPhysicalPath + "/physical-receipt", "SENTETIK-physical-key",
            JsonSerializer.Serialize(request, PurchasingJson.Options)));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal("SENTETIK-physical-key", owner.Metadata!.IdempotencyKey);
        Assert.Equal(request, owner.Request); Assert.Equal(1, owner.Calls);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
        Assert.Equal("SENTETIK-physical-original", Assert.Single(response.Headers.GetValues("Idempotency-Original-Correlation-Id")));
        Assert.EndsWith("/physical-options", response.Headers.Location!.AbsolutePath);
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(AcceptanceId, json.GetProperty("record").GetProperty("stock").GetProperty("acceptanceId").GetGuid());
        Assert.Equal(request.ReceiptId, json.GetProperty("record").GetProperty("stock").GetProperty("receiptId").GetGuid());
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("query")] [InlineData("metadata")] [InlineData("media")]
    public async Task Unordered_physical_transport_refuses_invalid_envelope_before_owner(string defect)
    {
        var owner = new UnorderedPhysicalHttpOwner();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPurchaseUnorderedPhysicalReceiptServiceV1>();
            services.AddSingleton<IPurchaseUnorderedPhysicalReceiptServiceV1>(owner);
        }));
        using var client = CreateClient(host);
        var body = JsonSerializer.Serialize(PhysicalHttpRequest(), PurchasingJson.Options);
        if (defect == "unknown") body = body[..^1] + ",\"companyId\":\"foreign\"}";
        if (defect == "duplicate") body = body[..^1] + ",\"expectedAcceptanceVersion\":\"2\"}";
        using var request = Post(UnorderedPhysicalPath + "/physical-receipt" + (defect == "query" ? "?price=1" : ""),
            "SENTETIK-physical-shape", body, defect == "media" ? "text/plain" : "application/json");
        if (defect == "metadata") request.Headers.Remove("Idempotency-Key");
        using var response = await client.SendAsync(request);
        Assert.Equal(defect == "media" ? HttpStatusCode.UnsupportedMediaType : HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, owner.Calls); AssertPrivateNoStore(response);
    }

    private sealed class UnorderedPhysicalHttpOwner : IPurchaseUnorderedPhysicalReceiptServiceV1
    {
        public int Calls { get; private set; }
        public RecordPurchaseUnorderedPhysicalReceiptV1? Request { get; private set; }
        public PurchasingCommandMetadata? Metadata { get; private set; }
        public Task<PurchaseUnorderedPhysicalReceiptOptionsV1> GetOptionsAsync(Guid acceptanceId, Guid acceptanceLineId,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException("This transport fixture does not supply master data.");
        public async Task<PurchaseUnorderedPhysicalReceiptWriteV1> RecordAsync(Guid acceptanceId, Guid acceptanceLineId,
            RecordPurchaseUnorderedPhysicalReceiptV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
        {
            Calls++; Request = request; Metadata = metadata;
            Assert.Equal(AcceptanceId, acceptanceId); Assert.Equal(PurchaseOrderLineId, acceptanceLineId);
            var original = JsonSerializer.Deserialize<RecordPurchaseUnorderedAcceptanceV2>(UnorderedBody(), PurchasingJson.Options)!;
            var occurrence = (await new UnorderedHttpOwner().RecordOccurrenceAsync(original, metadata, cancellationToken)).Record;
            var source = occurrence.Source; var product = Assert.IsType<PurchaseUnorderedGoodsSubjectV1>(source.Subject);
            var stock = new PurchaseUnorderedPhysicalStockResultV1(CompanyA, request.ReceiptId, acceptanceId, acceptanceLineId, "1",
                product.ProductId, product.ProductVersion, source.UnitId, occurrence.UnitProfile.ProfileId, occurrence.UnitProfile.Version,
                source.AcceptedQuantity, original.BusinessDate, source.OccurredAtUtc, request.LotId, request.LabelId, "1", request.MovementId,
                request.MeasuredQuantityKg, request.PieceCount, "SENTETIK-physical-original", request.BaseQuantity);
            return new(new(occurrence, request, stock, "SENTETIK-physical-recorder", source.OccurredAtUtc), true, "SENTETIK-physical-original");
        }
    }
}
