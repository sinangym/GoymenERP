using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D558 through the service: the quote detail marks a piece line priced per kilogram (its weight is only an
/// estimate, "tahminî") with <c>kilogramPricedPiece = true</c>; a kg line and a piece line priced per piece answer null. The
/// mark is the domain's own rule over the kilogram identity the service gives (SettingsUnitIdentitiesV1.Kilogram), read again
/// on every detail.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task SAT_D558_the_quote_detail_marks_only_the_piece_line_priced_per_kilogram_as_an_estimate()
    {
        var world = new World { Clock = QuoteClock() }.AllowDiscountsUpTo(100m);
        world.Settings.PieceUnits.Add(PieceUnit);
        world.Products.StockUnit = SettingsUnitIdentitiesV1.Kilogram; // the sheet is stocked in kg: a kg price is one of its units
        var request = (await world.Service().CreateRequestAsync(RequestOf(), Metadata("r-558"))).Detail.Request.Id;
        var created = (await world.Service().CreateQuoteAsync(new CreateSalesQuoteRequest(Party, Account, Currency, Day,
            [new SalesQuoteLineRequest(Guid.Parse("0000000a-0000-4000-8000-000000000581"), Product, "7", PieceUnit, "4", "25",
                SettingsUnitIdentitiesV1.Kilogram),
             new SalesQuoteLineRequest(Guid.Parse("0000000a-0000-4000-8000-000000000582"), Product, "7", PieceUnit, "4", "300", PieceUnit),
             new SalesQuoteLineRequest(Guid.Parse("0000000a-0000-4000-8000-000000000583"), Product, "7", KgUnit, "1.25", "12.50", KgUnit)],
            [request], new DateOnly(2026, 10, 18), new DateOnly(2026, 10, 1), "Sentetik levha teklifi"), Metadata("q-558"))).Detail;

        bool?[] expected = [true, null, null];
        Assert.Equal(expected, created.Lines.OrderBy(line => line.LineNo).Select(line => line.KilogramPricedPiece));
        var reread = await world.Service().GetQuoteDetailAsync(created.Quote.Id);
        Assert.Equal(expected, reread.Lines.OrderBy(line => line.LineNo).Select(line => line.KilogramPricedPiece));
    }
}
