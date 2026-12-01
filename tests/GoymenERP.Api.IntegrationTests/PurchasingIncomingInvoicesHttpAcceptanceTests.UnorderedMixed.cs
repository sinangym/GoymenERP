using System.Net;
using System.Text.Json;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class PurchasingIncomingInvoicesHttpAcceptanceTests
{
    [Fact]
    public async Task Mixed_unordered_route_passes_both_real_source_families_to_one_native_command()
    {
        var owner = new IncomingInvoiceHttpOwner { Replay = true }; using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var review = Guid.NewGuid(); var control = Guid.NewGuid(); var line = Guid.NewGuid();
        using var response = await client.SendAsync(Post(PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-mixed-matching", "mixed-native-replay",
            JsonSerializer.Serialize(new { expectedVersion = "9007199254740993", reviewIds = new[] { review },
                serviceSelections = new[] { new { invoiceLineId = line, controlId = control, quantity = "1.25" } } })));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode); AssertPrivateNoStore(response);
        Assert.Equal(review, Assert.Single(owner.MixedSelection!.ReviewIds));
        Assert.Equal("1.25", Assert.Single(owner.MixedSelection.ServiceSelections).Quantity);
        Assert.Equal("mixed-native-replay", owner.Metadata!.IdempotencyKey);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues("Idempotency-Replayed")));
    }

    [Theory]
    [InlineData("unknown")] [InlineData("duplicate")] [InlineData("empty-family")] [InlineData("metadata")]
    public async Task Mixed_route_rejects_invalid_transport_without_calling_native_owner(string fault)
    {
        var owner = new IncomingInvoiceHttpOwner(); using var host = UnorderedInvoiceHost(owner); using var client = CreateClient(host);
        var body = JsonSerializer.Serialize(new { expectedVersion = "1", reviewIds = fault == "empty-family" ? Array.Empty<Guid>() : new[] { Guid.NewGuid() },
            serviceSelections = new[] { new { invoiceLineId = Guid.NewGuid(), controlId = Guid.NewGuid(), quantity = "1" } } });
        if (fault == "unknown") body = body[..^1] + ",\"approved\":true}";
        if (fault == "duplicate") body = body[..^1] + ",\"expectedVersion\":\"2\"}";
        using var request = Post(PurchaseIncomingInvoiceWireV1.Path + $"/{owner.Id:D}/unordered-mixed-matching", "mixed-invalid", body);
        if (fault == "metadata") request.Headers.Remove("Idempotency-Key");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode); Assert.Null(owner.MixedSelection); Assert.Null(owner.Metadata);
    }

    private sealed partial class IncomingInvoiceHttpOwner
    {
        public PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1? MixedSelection { get; private set; }
        public Task<PurchaseIncomingInvoiceOperationResultV1> MatchUnorderedMixedAsync(Guid id, PurchaseIncomingInvoiceUnorderedMixedMatchRequestV1 request,
            PurchasingCommandMetadata metadata, CancellationToken token = default)
        { Assert.Equal(Id, id); MixedSelection = request; return Answer(request.ExpectedVersion, metadata); }
    }
}
