using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.InventoryRuntime;

/// <summary>KLN-D41 (goods receipt) and URT-D62 (production output): both ask Inventory's one label register.</summary>
public sealed class InventoryLabelCodeRegisterAdapter(IInventoryLabelCodeRegisterReadPortV1 register)
    : IPurchaseLabelCodeRegisterReadPortV1, IManufacturingLabelCodeRegisterReadPortV1
{
    public Task<IReadOnlySet<string>> RegisteredAsync(
        Guid companyId, IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
        register.RegisteredAsync(companyId, codes, cancellationToken);
}
