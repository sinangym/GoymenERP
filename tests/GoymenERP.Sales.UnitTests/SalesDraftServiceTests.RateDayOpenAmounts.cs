using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// FNS-D283: the amount a rate day's mark affects is the payable amount (the risk read's own calculator) of that Istanbul day's shipments
/// no active invoice carries; what cannot be read is unknown (null), never a smaller number. SENTETIK.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public async Task The_rate_day_open_amount_is_the_uninvoiced_shipments_of_that_day_and_unknown_when_anything_is_unread()
    {
        var (world, approved, _, shares, invoices) = await UnbilledWorldAsync();
        var day = new DateOnly(2026, 10, 20);
        var whole = decimal.Parse((await world.Service().GetDraftTotalsAsync(approved.Draft.Id)).Totals.PayableAmount!, CultureInfo.InvariantCulture);
        var company = new CompanyContext();
        company.Set(Company);
        var source = new SalesRateDayOpenAmountSourceV1(company, world.Store, invoices, shares);
        Assert.Equal("Sales", source.Module);

        // 21:30 UTC of the 19th is already the 20th in Istanbul; a shipment of the 19th belongs to another rate day.
        var share = Share(approved, 1.25m) with { ShippedAtUtc = new DateTimeOffset(2026, 10, 19, 21, 30, 0, TimeSpan.Zero) };
        shares.Answer = _ => SharesOf(share, Share(approved, 1.25m) with { ShippedAtUtc = new DateTimeOffset(2026, 10, 19, 20, 30, 0, TimeSpan.Zero) });
        Assert.Equal([new ExchangeRateOpenAmountV1(Currency, whole)], await source.ReadAsync(Company, day, default));

        // An invoice that took the shipment stored its own rate: nothing is left, and that is a known zero.
        invoices.Invoiced.Add(share.ShipmentId);
        Assert.Empty((await source.ReadAsync(Company, day, default))!);
        invoices.Invoiced.Clear();

        shares.Answer = _ => SharesOf(share) with { HasMore = true };
        Assert.Null(await source.ReadAsync(Company, day, default));
        shares.Answer = _ => SharesOf(share with { SalesOrderId = Guid.NewGuid() });
        Assert.Null(await source.ReadAsync(Company, day, default));
        shares.Answer = _ => SharesOf(share with { UnitId = Guid.NewGuid() });
        Assert.Null(await source.ReadAsync(Company, day, default));
        shares.Answer = _ => throw new InvalidOperationException("SENTETIK");
        Assert.Null(await source.ReadAsync(Company, day, default));
        shares.Answer = _ => SharesOf(share);
        Assert.Null(await source.ReadAsync(Guid.NewGuid(), day, default));
        Assert.Null(await new SalesRateDayOpenAmountSourceV1(company, world.Store, invoices).ReadAsync(Company, day, default));
    }
}
