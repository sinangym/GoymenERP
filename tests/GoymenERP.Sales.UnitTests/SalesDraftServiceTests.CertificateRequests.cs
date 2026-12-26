using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Sales.UnitTests;

/// <summary>SAT-D556 through the service: the quote's per-line choices reach the order at the conversion; unknown codes are a 422.</summary>
public sealed partial class SalesDraftServiceTests
{
    private static CreateSalesQuoteRequest CertificateQuote(Guid request, string? first, string? second) => new(Party, Account, Currency, Day,
        [new SalesQuoteLineRequest(Guid.Parse("0000000a-0000-4000-8000-000000000561"), Product, "7", KgUnit, "1.25", "12.50", KgUnit,
                CertificateRequest: first),
         new SalesQuoteLineRequest(Guid.Parse("0000000a-0000-4000-8000-000000000562"), Product, "7", KgUnit, "2", "12.50", KgUnit,
                CertificateRequest: second)],
        [request], new DateOnly(2026, 10, 18), new DateOnly(2026, 10, 1), "Sentetik sertifikalı teklif");

    [Fact]
    public async Task SAT_D556_the_quotes_line_choices_reach_the_order_line_by_line_at_the_conversion()
    {
        var world = new World { Clock = QuoteClock() }.AllowDiscountsUpTo(100m);
        var request = (await world.Service().CreateRequestAsync(RequestOf(), Metadata("r-556"))).Detail.Request.Id;
        var quote = (await world.Service().CreateQuoteAsync(CertificateQuote(request, MaterialCertificateRequestsV1.Type31,
            MaterialCertificateRequestsV1.NotRequired), Metadata("q-556"))).Detail;
        Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
            quote.Lines.Select(line => line.CertificateRequest));
        await world.Service().ApproveRequestAsync(request, Decision("1"), Metadata("r-556-approve"));

        var order = (await world.Service().ConvertQuoteAsync(quote.Quote.Id, new SalesQuoteConversionRequest("1", Day.AddDays(1)),
            Metadata("q-556-convert"))).Detail;
        Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
            order.Lines.OrderBy(line => line.LineNo).Select(line => line.CertificateRequest));
        var reread = await world.Service().GetDraftDetailAsync(order.Draft.Id);
        Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
            reread.Lines.OrderBy(line => line.LineNo).Select(line => line.CertificateRequest));
    }

    [Theory]
    [InlineData("3.1")] [InlineData("type31")] [InlineData(" Type31")] [InlineData("")]
    public async Task SAT_D556_an_unknown_code_is_refused_on_its_line_before_anything_is_read_or_recorded(string code)
    {
        var world = new World { Clock = QuoteClock() };
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().CreateQuoteAsync(
            CertificateQuote(Guid.NewGuid(), MaterialCertificateRequestsV1.Type31, code), Metadata("q-556-bad")));
        Assert.Equal((422, "lines[1].certificateRequest", SalesRuleCodes.CertificateRequestUnknown),
            (refused.Status, Assert.Single(refused.Errors).Field, refused.Errors[0].Code));
        Assert.Empty(world.Quotes!.Envelopes);
    }
}
