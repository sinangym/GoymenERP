using System.Globalization;
using GoymenERP.Modules.Logistics.Domain.Returns;
using QuantityUnit = GoymenERP.BuildingBlocks.Quantities.QuantityUnit;

namespace GoymenERP.Api.LogisticsRuntime;

/// <summary>SAT-D554: a part of a returned stock record in the unit the return was shipped in.</summary>
internal static class ReturnedStockUnits
{
    /// <summary>Goods sold by the piece are counted in pieces; missing pieces are an error, never replaced by kilograms.</summary>
    internal static decimal InUnitOf(CustomerReturn item, string kilograms, int? pieces) => item.Quantity.Unit switch
    {
        QuantityUnit.Kilogram => decimal.Parse(kilograms, NumberStyles.Number, CultureInfo.InvariantCulture),
        QuantityUnit.Piece => pieces ?? throw new InvalidOperationException("A piece return's stock record has no piece count."),
        _ => throw new InvalidOperationException("The return's quantity unit is unknown."),
    };
}
