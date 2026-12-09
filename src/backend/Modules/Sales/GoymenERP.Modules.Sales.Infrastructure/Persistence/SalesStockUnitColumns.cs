using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// The four stock-unit binding columns of a stored product line (order draft, request, quote). They are all set or
/// all null: null exactly for a service (HZM) product, which has no stock unit (SINAN-CEVAP 2026-12-09 on Issue #1189,
/// comment 7560369948; KIM-D108). The tables' check constraints hold the same rule; a mixed row is a fault, never a
/// half binding.
/// </summary>
internal static class SalesStockUnitColumns
{
    /// <summary>The SQL rule of the four columns, as each line table's check constraint states it.</summary>
    internal const string AllOrNoneConstraint =
        "([StockUnitCompanyId] IS NULL AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL) "
        + "OR ([StockUnitCompanyId] IS NOT NULL AND [StockUnitId] IS NOT NULL AND [StockUnitProfileId] IS NOT NULL "
        + "AND [StockUnitProfileVersion] IS NOT NULL)";

    internal static UnitBindingSnapshot? Restore(Guid? companyId, Guid? unitId, Guid? profileId, string? profileVersion)
    {
        if (companyId is null && unitId is null && profileId is null && profileVersion is null) return null;
        if (companyId is { } company && unitId is { } unit && profileId is { } profile && profileVersion is not null)
            return new UnitBindingSnapshot(company, unit, profile, profileVersion);
        throw new InvalidOperationException("A stored sales line carries a partial stock unit binding.");
    }
}
