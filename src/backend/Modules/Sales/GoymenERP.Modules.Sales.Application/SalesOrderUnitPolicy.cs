using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// SAT-D443 / AK-4 (SAT-D434/SAT-D435): the units a sales line may be ordered in. Besides kilograms only the Settings standard piece
/// identity in the count dimension is approved; metre and every other non-kilogram dimension are refused as unsupported (golden
/// ADET_KG_FORMUL_GOLDEN_V1 K07/M05/M15 "bu trende gösterilmez"), never treated as a piece or mapped to a guessed unit. The same
/// gate as Purchasing (<c>PurchaseUnitVerifier</c>) and Logistics (<c>LoadingUnitVerifier</c>).
/// </summary>
internal static class SalesOrderUnitPolicy
{
    /// <summary>The Settings dimension code of the standard piece identity (ApprovedUnitProfileCatalog, AK-1).</summary>
    internal const string PieceDimensionCode = "count";

    internal static bool IsApproved(UnitProfileV1 profile) =>
        profile.IsKilogram
        || (profile.UnitId == SettingsUnitIdentitiesV1.Piece && string.Equals(profile.DimensionCode, PieceDimensionCode, StringComparison.Ordinal));

    /// <summary>
    /// SINAN-CEVAP 2026-12-09 on Issue #1189 (7564357876, continuing 7560369948; KIM-D125) and SINAN-CEVAP 7568477609 ("Hizmette de
    /// kg olsun"): a service (HZM) line — the Product owner names no stock unit — is entered in the card's own sales unit, one of kg,
    /// sefer, saat or adet (kg by its profile, the others the Settings standard identity in its own dimension). Ton is used on no
    /// card. Never applied to a stockable card (SAT-D443 stays as it is).
    /// </summary>
    internal static bool IsApprovedForService(UnitProfileV1 profile) =>
        profile.IsKilogram || ServiceUnits.Any(unit => unit.UnitId == profile.UnitId
            && string.Equals(unit.DimensionCode, profile.DimensionCode, StringComparison.Ordinal));

    /// <summary>The order unit a line's product allows: <see cref="IsApprovedForService"/> without a stock unit, else <see cref="IsApproved"/>.</summary>
    internal static bool IsApproved(UnitProfileV1 profile, bool service) =>
        service ? IsApprovedForService(profile) : IsApproved(profile);

    private static readonly (Guid UnitId, string DimensionCode)[] ServiceUnits =
    [
        (SettingsUnitIdentitiesV1.Trip, PieceDimensionCode),
        (SettingsUnitIdentitiesV1.Hour, "time"), (SettingsUnitIdentitiesV1.Piece, PieceDimensionCode),
    ];
}
