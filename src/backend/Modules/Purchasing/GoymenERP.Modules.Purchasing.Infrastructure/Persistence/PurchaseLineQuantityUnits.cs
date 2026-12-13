using GoymenERP.BuildingBlocks.Quantities;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>
/// The arithmetic unit of a stored request or order line: kilograms, whole pieces or — B2c-2 (SINAN-CEVAP 2026-12-09, Issue #1189
/// 7560369948 item 2; KIM-D125) — a service measure (saat) of a service (HZM) line. The two flags are never both set
/// (<c>CK_*Lines_UnitKind</c>).
/// </summary>
internal static class PurchaseLineQuantityUnits
{
    public static QuantityUnit Of(bool isKilogram, bool isMeasure) =>
        isKilogram && isMeasure ? throw new InvalidOperationException("Kayıtlı satır hem kilogram hem hizmet ölçüsü olamaz.")
            : isKilogram ? QuantityUnit.Kilogram : isMeasure ? QuantityUnit.Measure : QuantityUnit.Piece;
}
