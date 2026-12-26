using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A4 + S29 = a: a shipment recorded in another unit is counted through a VERIFIED conversion, otherwise the
/// line's shipped total is unknown and the caller waits (fail-closed); a negative or inconsistent owner answer is refused, never
/// counted as 0. S29's example: the bağlantı is in tonnes, 8 t were shipped but recorded as 8000 kg — with the verified conversion
/// the floor reads 8 t (8 + 10 t open requests = 18 t); without it nothing is released. Units and identities are SYNTHETIC.
/// </summary>
public sealed class SalesShippedInUnitTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Tonne = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-00000000000a");
    private static readonly Guid Kilogram = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-00000000000b");

    [Fact]
    public async Task A_total_in_the_measured_unit_is_added_and_a_zero_total_in_another_unit_adds_nothing()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var totals = await SumAsync(order, line, null, (Tonne, 5m, 0m), (Tonne, 3m, 1m), (Kilogram, 0m, 0m));

        Assert.Equal(8m, totals[line]);
    }

    [Fact]
    public async Task A_shipment_in_another_unit_without_a_verified_conversion_is_unknown_never_zero()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());

        Assert.Null((await SumAsync(order, line, null, (Kilogram, 8000m, 0m)))[line]);
        Assert.Null((await SumAsync(order, line, new Conversion(null), (Tonne, 1m, 0m), (Kilogram, 8000m, 0m)))[line]);
    }

    [Fact]
    public async Task S29_a_shipment_in_kilograms_counts_in_tonnes_through_the_verified_conversion()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var conversion = new Conversion(8m);

        var totals = await SumAsync(order, line, conversion, (Kilogram, 8000m, 0m));

        Assert.Equal(8m, totals[line]);
        Assert.Equal((order, line, 8000m, Kilogram, Tonne), Assert.Single(conversion.Asked));
        // S29: 8 t shipped + 10 t still open on the request → the share floor is 18 t.
        Assert.Equal(18m, totals[line]!.Value + 10m);
    }

    [Theory]
    [InlineData(-1.0, 0.0, false)]
    [InlineData(1.0, -1.0, false)]
    [InlineData(1.0, 2.0, false)]
    [InlineData(1.0, 0.0, true)]
    public async Task A_negative_or_inconsistent_owner_answer_is_refused(double shipped, double delivered, bool foreign)
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var answer = new SalesOrderDeliveryReadAnswerV1(foreign ? Guid.NewGuid() : Company, order,
            [new SalesOrderLineDeliveryV1(line, Tonne, (decimal)shipped, (decimal)delivered)]);

        await Assert.ThrowsAsync<SalesShippedAnswerInvalidException>(() =>
            SalesShippedInUnit.SumAsync(Company, [answer], new Dictionary<Guid, Guid> { [line] = Tonne }, null, CancellationToken.None));
    }

    [Fact]
    public async Task A_negative_converted_quantity_is_refused()
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());

        await Assert.ThrowsAsync<SalesShippedAnswerInvalidException>(() =>
            SumAsync(order, line, new Conversion(-8m), (Kilogram, 8000m, 0m)));
    }

    [Fact]
    public async Task A_line_the_owner_holds_nothing_for_is_zero_and_an_unasked_line_is_ignored()
    {
        var (order, line, other) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var answer = new SalesOrderDeliveryReadAnswerV1(Company, order, [new SalesOrderLineDeliveryV1(other, Kilogram, 5m, 0m)]);

        var totals = await SalesShippedInUnit.SumAsync(Company, [answer], new Dictionary<Guid, Guid> { [line] = Tonne }, null,
            CancellationToken.None);

        Assert.Equal(0m, Assert.Single(totals).Value);
    }

    [Fact]
    public async Task S29_linked_parts_in_another_unit_convert_like_the_total_and_an_unconvertible_part_makes_the_line_unknown()
    {
        var (order, line, request) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        SalesOrderDeliveryReadAnswerV1 Answer(decimal unmarked) => new(Company, order,
            [new SalesOrderLineDeliveryV1(line, Kilogram, 8000m, 0m, null, [new SalesShipmentRequestShippedV1(request, 5000m)], unmarked)]);
        var units = new Dictionary<Guid, Guid> { [line] = Tonne };

        var converted = (await SalesShippedInUnit.SumLinkedAsync(Company, [Answer(3000m)], units, new PerThousand(), CancellationToken.None))[line]!.Value;
        Assert.Equal((8m, 5m, true), (converted.Total, converted.LinkedTo(request), converted.HasUnmarked));

        Assert.Null((await SalesShippedInUnit.SumLinkedAsync(Company, [Answer(0m)], units, null, CancellationToken.None))[line]);
        var noLegacy = (await SalesShippedInUnit.SumLinkedAsync(Company, [Answer(0m)], units, new PerThousand(), CancellationToken.None))[line]!.Value;
        Assert.False(noLegacy.HasUnmarked);
    }

    [Theory]
    [InlineData(-1.0, null)]
    [InlineData(9.0, null)]
    [InlineData(5.0, 4.0)]
    [InlineData(1.0, -1.0)]
    [InlineData(1.0, 9.0)]
    public async Task S29_a_negative_linked_part_or_parts_above_the_shipped_total_are_a_malformed_answer(double linked, double? unmarked)
    {
        var (order, line) = (Guid.NewGuid(), Guid.NewGuid());
        var answer = new SalesOrderDeliveryReadAnswerV1(Company, order,
            [new SalesOrderLineDeliveryV1(line, Tonne, 8m, 0m, null, [new SalesShipmentRequestShippedV1(Guid.NewGuid(), (decimal)linked)],
                (decimal?)unmarked)]);

        await Assert.ThrowsAsync<SalesShippedAnswerInvalidException>(() =>
            SalesShippedInUnit.SumLinkedAsync(Company, [answer], new Dictionary<Guid, Guid> { [line] = Tonne }, null, CancellationToken.None));
    }

    [Fact]
    public async Task S29_parts_of_the_same_request_in_two_entries_add_up_and_an_owner_that_names_no_links_serves_no_request()
    {
        var (order, line, request) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var answer = new SalesOrderDeliveryReadAnswerV1(Company, order,
        [
            new SalesOrderLineDeliveryV1(line, Tonne, 3m, 0m, null, [new SalesShipmentRequestShippedV1(request, 3m)]),
            new SalesOrderLineDeliveryV1(line, Tonne, 4m, 0m, null, [new SalesShipmentRequestShippedV1(request, 2m)]),
            new SalesOrderLineDeliveryV1(line, Tonne, 1m, 0m),
        ]);

        var sum = (await SalesShippedInUnit.SumLinkedAsync(Company, [answer], new Dictionary<Guid, Guid> { [line] = Tonne }, null,
            CancellationToken.None))[line]!.Value;

        Assert.Equal((8m, 5m, false), (sum.Total, sum.LinkedTo(request), sum.HasUnmarked));
    }

    private static Task<IReadOnlyDictionary<Guid, decimal?>> SumAsync(Guid order, Guid line, Conversion? conversion,
        params (Guid Unit, decimal Shipped, decimal Delivered)[] entries) =>
        SalesShippedInUnit.SumAsync(Company,
            [new SalesOrderDeliveryReadAnswerV1(Company, order,
                [.. entries.Select(entry => new SalesOrderLineDeliveryV1(line, entry.Unit, entry.Shipped, entry.Delivered))])],
            new Dictionary<Guid, Guid> { [line] = Tonne }, conversion, CancellationToken.None);

    /// <summary>A SYNTHETIC verified kilogram → tonne conversion (÷ 1000).</summary>
    private sealed class PerThousand : ISalesShippedQuantityConversionPortV1
    {
        public Task<SalesShippedQuantityConversionV1> ConvertAsync(Guid orderId, Guid orderLineId, decimal quantity, Guid fromUnitId,
            Guid toUnitId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesShippedQuantityConversionV1(true, quantity / 1000m));
    }

    /// <summary>A SYNTHETIC owner: answers the given converted quantity, or unknown when null.</summary>
    private sealed class Conversion(decimal? answer) : ISalesShippedQuantityConversionPortV1
    {
        public List<(Guid Order, Guid Line, decimal Quantity, Guid From, Guid To)> Asked { get; } = [];

        public Task<SalesShippedQuantityConversionV1> ConvertAsync(Guid orderId, Guid orderLineId, decimal quantity, Guid fromUnitId,
            Guid toUnitId, CancellationToken cancellationToken = default)
        {
            Asked.Add((orderId, orderLineId, quantity, fromUnitId, toUnitId));
            return Task.FromResult(answer is null ? SalesShippedQuantityConversionV1.Unknown : new SalesShippedQuantityConversionV1(true, answer));
        }
    }
}
