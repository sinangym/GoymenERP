using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchasingServiceTests
{
    [Theory]
    [InlineData(null, "Type31")]
    [InlineData("NotRequired", "NotRequired")]
    [InlineData("NotSpecified", "NotSpecified")]
    public async Task An_order_line_takes_the_certificate_its_request_line_asked_for_unless_it_says_otherwise(string? sent, string expected)
    {
        var world = new World();
        var asked = RequestOf("100");
        var created = await world.Service().CreateRequestAsync(asked with { Lines = [asked.Lines[0] with { CertificateRequest = "Type31" }] }, Metadata("k-req"));
        var requestId = created.Detail.Request.Id;
        Assert.Equal("Type31", Assert.Single(created.Detail.Lines).CertificateRequest);
        await world.Service().SubmitRequestAsync(requestId, new SubmitPurchaseRequestRequest("2"), Metadata("k-submit"));
        await world.ApproveRequestAsApprover(requestId, "3");
        var order = OrderOf(requestId, created.Detail.Lines[0].LineId, "40");

        var opened = await world.Service().CreateOrderAsync(order with { Lines = [order.Lines[0] with { CertificateRequest = sent }] }, Metadata("k-order"));

        Assert.Equal(expected, Assert.Single(opened.Detail.Lines).CertificateRequest);
        var line = Assert.Single((await world.Service().GetOrderDetailAsync(opened.Detail.Order.Id)).Lines);
        Assert.Equal((expected, sent is null), (line.CertificateRequest, line.CertificateFromRequest));
    }

    [Fact]
    public async Task A_line_that_says_nothing_is_not_specified_on_a_request_and_on_an_order_without_one()
    {
        var world = new World();
        Assert.Equal("NotSpecified", Assert.Single((await world.Service().CreateRequestAsync(RequestOf("1"), Metadata("k-1"))).Detail.Lines).CertificateRequest);
        Assert.Equal("NotSpecified", Assert.Single((await world.Service().CreateOrderAsync(OrderOf(null, null, "1"), Metadata("k-2"))).Detail.Lines).CertificateRequest);
    }
}
