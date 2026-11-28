using GoymenERP.Modules.Inventory.Application;
namespace GoymenERP.Modules.Inventory.Infrastructure;
public sealed partial class InventoryStockScrapCommandService
{
    public async Task<InventoryStockScrapResultV2> RecordBaseAsync(RecordInventoryStockScrapV2 request, InventoryCommandMetadata transport, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request); const string permission = InventoryPermissionManifestV1.StockScrapRecord;
        var authorized = await AuthorizeAsync(permission, transport, token);
        return await BasePassThrough(() => writer.RecordBaseStockScrapAsync(request, authorized.Metadata,
            current => FreshAuthorityFenceAsync(permission, authorized.Scope, current), token));
    }
    public async Task<InventoryStockScrapResultV2> DecideBaseAsync(Guid scrapId, DecideInventoryStockScrapV1 request, InventoryCommandMetadata transport, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request); const string permission = InventoryPermissionManifestV1.StockScrapApprove;
        var authorized = await AuthorizeAsync(permission, transport, token);
        return await BasePassThrough(() => writer.DecideBaseStockScrapAsync(scrapId, request, authorized.Metadata,
            current => FreshAuthorityFenceAsync(permission, authorized.Scope, current), token));
    }
    private static async Task<InventoryStockScrapResultV2> BasePassThrough(Func<Task<InventoryStockScrapResultV2>> call)
    {
        try { return await call(); }
        catch (InventoryStockScrapException error) when (error.Status == 400 && InventoryStockScrapHttpCodesV1.Status503Codes.Contains(error.Code))
        { throw new InventoryStockScrapException(503, error.Code, error); }
    }
}
