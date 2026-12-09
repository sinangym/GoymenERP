using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>
/// The Settings unit identities an HZM (service) card may name as its sales or purchase unit: ton, sefer, saat and
/// adet (KIM-D125; SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948: "each service card picks its own
/// unit"). An identity only: whether a company may use the unit on a date is its Settings profile, read by the
/// eligibility. At this base only adet and sefer carry an approved company profile; ton and saat are identities
/// without a profile, so a card may name them but no selection can use them until Settings approves a profile.
/// </summary>
public static class ProductServiceTradeUnitsV1
{
    public static IReadOnlySet<Guid> UnitIds { get; } = new HashSet<Guid>
    {
        SettingsUnitIdentitiesV1.Tonne,
        SettingsUnitIdentitiesV1.Trip,
        SettingsUnitIdentitiesV1.Hour,
        SettingsUnitIdentitiesV1.Piece,
    };
}
