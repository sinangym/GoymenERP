using GoymenERP.Modules.Inventory.Application;
namespace GoymenERP.Modules.Inventory.Infrastructure;
internal sealed partial class InventoryStockScrapQueryService
{
    public async Task<InventoryLabelStockScrapsV2> GetBaseAsync(Guid labelId, CancellationToken token = default)
    {
        var scope = await RequireAsync(null, token);
        if (labelId == Guid.Empty) throw Error(404, InventoryStockScrapCodesV1.LabelNotFound);
        InventoryLabelStockScrapsV2? result;
        try { result = await reader.ReadBaseStockScrapsAsync(labelId, token: token); }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) { await RequireAsync(scope, token); throw error as InventoryStockScrapException ?? Error(503, InventoryStockScrapCodesV1.Unavailable, error); }
        await RequireAsync(scope, token);
        if (result is null) throw Error(404, InventoryStockScrapCodesV1.LabelNotFound);
        if (result.LabelId != labelId || result.Items.Any(x => x is null || x.CompanyId != scope.CompanyId || x.LabelId != labelId))
            throw Error(503, InventoryStockScrapCodesV1.Unavailable);
        return result;
    }
}
