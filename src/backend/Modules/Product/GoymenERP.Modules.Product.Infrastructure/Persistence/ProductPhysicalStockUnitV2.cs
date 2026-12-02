using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Product.Infrastructure.Persistence;

/// <summary>Service/time is not physical stock. This selects no family default, quantity precision or conversion.</summary>
internal static class ProductPhysicalStockUnitV2
{
    internal static bool IsStockable(Guid unitId, string dimension) => unitId != SettingsUnitIdentitiesV1.Service
        && unitId != SettingsUnitIdentitiesV1.Hour && unitId != SettingsUnitIdentitiesV1.Day
        && !string.Equals(dimension, "time", StringComparison.Ordinal);
}
