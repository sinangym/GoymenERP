using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Application;

/// <summary>Admitted native receipt owner evidence, not a client-selected price. Its source/version must come from the
/// finalized owner snapshot in the same participant transaction. This is not authority to post or convert currency.</summary>
public sealed record InventoryBaseUnitReceiptCostV1(Guid CompanyId, string SourceKind, Guid SourceId, Guid? SourceLineId,
    string SourceVersion, StockBaseUnitBindingV1 UnitBinding, decimal AcceptedQuantity, Guid CurrencyId, decimal Amount);
