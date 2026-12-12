using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// The Settings unit identities an HZM (service) card may name as its sales or purchase unit: kg, sefer, saat and adet
/// (KIM-D125; SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948: "each service card picks its own unit";
/// SINAN-CEVAP 7568477609, "Hizmette de kg olsun": ton is used on no card, e.g. contract painting is entered in kg). An
/// identity only: whether a company may use the unit on a date is its Settings profile, read by the eligibility. Every
/// one of the four carries an approved company profile in GDC, GSP and GIN (kg, adet, sefer, saat with two decimals).
/// </summary>
public static class ProductServiceTradeUnitsV1
{
    public static IReadOnlySet<Guid> UnitIds { get; } = new HashSet<Guid>
    {
        SettingsUnitIdentitiesV1.Kilogram,
        SettingsUnitIdentitiesV1.Trip,
        SettingsUnitIdentitiesV1.Hour,
        SettingsUnitIdentitiesV1.Piece,
    };
}
