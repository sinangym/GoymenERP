using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// B2c-2 (SINAN-CEVAP 2026-12-09, Issue #1189 7560369948 item 4 and 7564357876; SINAN-CEVAP 7568477609 "Hizmette de kg olsun"): a
/// service (HZM) purchase line is measured only in kg, sefer, saat or adet; saat is a service measure, sefer and adet a whole count;
/// ton and every other unit are refused.
/// </summary>
public sealed partial class PurchaseUnitVerifierTests
{
    private static UnitProfileV1 ServiceProfile(Guid unitId, string code, string dimension, int scale) => new(Company, unitId, code,
        dimension, unitId == SettingsUnitIdentitiesV1.Kilogram, new ProfileVersionV1(ProfileId, 4), scale, true, new DateOnly(2026, 9, 1), null);

    public static TheoryData<string, string, int, decimal, int> ServiceUnits => new()
    {
        { "kilogram", "weight", 3, 2.125m, (int)QuantityUnit.Kilogram },
        { "hour", "time", 2, 7.5m, (int)QuantityUnit.Measure },
        { "trip", "count", 0, 4m, (int)QuantityUnit.Piece },
        { "piece", "count", 0, 3m, (int)QuantityUnit.Piece },
    };

    private static Guid ServiceUnitId(string name) => name switch
    {
        "kilogram" => SettingsUnitIdentitiesV1.Kilogram,
        "hour" => SettingsUnitIdentitiesV1.Hour,
        "trip" => SettingsUnitIdentitiesV1.Trip,
        _ => SettingsUnitIdentitiesV1.Piece,
    };

    [Theory]
    [MemberData(nameof(ServiceUnits))]
    public async Task A_service_line_verifies_each_service_trade_unit_in_its_quantity_kind(string name, string dimension, int scale,
        decimal quantity, int expectedUnit)
    {
        var unitId = ServiceUnitId(name);
        var settings = new StubSettings { Profile = ServiceProfile(unitId, name, dimension, scale) };

        var result = await new PurchaseUnitVerifier(settings).VerifyAsync(Company, unitId, quantity, Day, service: true);

        Assert.True(result.IsVerified);
        Assert.Equal(Quantity.Of(quantity, (QuantityUnit)expectedUnit), result.Unit!.Quantity);
    }

    [Fact]
    public async Task A_service_line_refuses_ton_a_unit_outside_the_service_trade_units_and_a_wrong_dimension()
    {
        var tonne = await new PurchaseUnitVerifier(new StubSettings
            { Profile = ServiceProfile(SettingsUnitIdentitiesV1.Tonne, "t", "weight", 3) })
            .VerifyAsync(Company, SettingsUnitIdentitiesV1.Tonne, 1m, Day, service: true);
        var day = await new PurchaseUnitVerifier(new StubSettings
            { Profile = ServiceProfile(SettingsUnitIdentitiesV1.Day, "gun", "time", 0) })
            .VerifyAsync(Company, SettingsUnitIdentitiesV1.Day, 1m, Day, service: true);
        var wrongDimension = await new PurchaseUnitVerifier(new StubSettings
            { Profile = ServiceProfile(SettingsUnitIdentitiesV1.Hour, "saat", "count", 0) })
            .VerifyAsync(Company, SettingsUnitIdentitiesV1.Hour, 1m, Day, service: true);

        Assert.Equal((PurchaseUnitCodes.UnitUnsupported, PurchaseUnitCodes.UnitUnsupported, PurchaseUnitCodes.UnitUnsupported),
            (tonne.Code, day.Code, wrongDimension.Code));
    }

    [Fact]
    public async Task A_goods_line_still_refuses_hour_and_a_service_count_is_whole()
    {
        var hour = await new PurchaseUnitVerifier(new StubSettings
            { Profile = ServiceProfile(SettingsUnitIdentitiesV1.Hour, "saat", "time", 2) })
            .VerifyAsync(Company, SettingsUnitIdentitiesV1.Hour, 1m, Day);
        var fractionalTrip = await new PurchaseUnitVerifier(new StubSettings
            { Profile = ServiceProfile(SettingsUnitIdentitiesV1.Trip, "sefer", "count", 2) })
            .VerifyAsync(Company, SettingsUnitIdentitiesV1.Trip, 1.5m, Day, service: true);

        Assert.Equal((PurchaseUnitCodes.UnitUnsupported, PurchaseUnitCodes.QuantityScaleExceeded), (hour.Code, fractionalTrip.Code));
    }
}
