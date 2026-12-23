using GoymenERP.Modules.Inventory.Application;
namespace GoymenERP.Modules.Inventory.Infrastructure;
public sealed partial class InventoryTransferCommandService : IInventoryTransferCommandV2
{
    private IInventoryTransferWriterV2 BaseTransferWriter => writer as IInventoryTransferWriterV2
        ?? throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
    public async Task<InventoryTransferViewV2> GetBaseAsync(Guid id, CancellationToken token = default)
    {
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, token);
        return await ReadBaseWithFenceAsync(scope, id, token);
    }
    private async Task<InventoryTransferViewV2> ReadBaseWithFenceAsync(Scope scope, Guid id, CancellationToken token)
    {
        InventoryTransferViewV2? transfer;
        try { transfer = await BaseTransferWriter.ReadBaseAsync(id, token); }
        catch { await FreshAuthorityFenceAsync(scope, token); throw; }
        await FreshAuthorityFenceAsync(scope, token);
        if (transfer is null) throw new InventoryTransferException(404, InventoryTransferCodesV1.TransferNotFound);
        if (transfer.CompanyId != scope.CompanyId || transfer.TransferId != id) throw new InventoryTransferException(503, InventoryTransferCodesV1.Unavailable);
        return transfer;
    }
    public async Task<InventoryTransferResultV2> PlanBaseAsync(PlanInventoryTransferV2 request, InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, token);
        var final = await FinalizeAsync(scope, metadata, token);
        if (await BaseTransferWriter.ReplayBasePlanAsync(request, final, x => FreshAuthorityFenceAsync(scope, x), token) is { } replay) return replay;
        await RequireDestinationAsync(scope, request.DestinationLocationId, request.DestinationCustodianKind, request.DestinationCustodianId, token);
        final = await FinalizeAsync(scope, metadata, token);
        return await BaseTransferWriter.PlanBaseAsync(request, final, x => FreshAuthorityFenceAsync(scope, x), token);
    }
    public async Task<InventoryTransferResultV2> DispatchBaseAsync(Guid id, DispatchInventoryTransferV1 request, InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, token); var final = await FinalizeAsync(scope, metadata, token);
        if (await BaseTransferWriter.ReplayBaseDispatchAsync(id, request, final, x => FreshAuthorityFenceAsync(scope, x), token) is { } replay) return replay;
        if (!InventoryTransferApiV1.TryParseOutgoingDocumentVersion(request.ExpectedOutgoingDocumentVersion, out var version))
            throw new InventoryTransferException(400, InventoryTransferCodesV1.ValidationFailed);
        var transfer = await ReadBaseWithFenceAsync(scope, id, token);
        var proof = await RequireCurrentEffectiveOutgoingDocumentAsync(scope, new(scope.CompanyId, id, request.OutgoingDocumentId, version,
            transfer.Lines.Select(x => x.LineId)), token);
        if (proof.Refusal is { } refusal)
        {
            final = await FinalizeAsync(scope, metadata, token);
            if (await BaseTransferWriter.RecordBaseDispatchRefusalAsync(id, request, refusal, final,
                    x => FreshAuthorityFenceAsync(scope, x), token) is { } winner) return winner;
            throw refusal;
        }
        var setting = await ReadSourceScaleSettingAsync(scope, transfer.SourceLocationId, token);
        var outside = await RequireDestinationPurposeAsync(scope, transfer.DestinationLocationId, transfer.DestinationCustodianKind,
            transfer.DestinationCustodianId, [.. transfer.Lines.Select(line => line.LabelId)], request.SubcontractOrderId, token);
        final = await FinalizeAsync(scope, metadata, token);
        return await BaseTransferWriter.DispatchBaseAsync(id, request, proof.Effective!, InventoryTransferDispatchCancelMapping.ToDomain(setting), final,
            x => FreshAuthorityFenceAsync(scope, x), token, outside);
    }
    public async Task<InventoryTransferReverseResultV2> ReverseBaseAsync(Guid originalId, ReverseInventoryTransferV2 request, InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, token);
        var final = await FinalizeAsync(scope, metadata, token);
        if (await BaseTransferWriter.ReplayBaseReverseAsync(originalId, request, final, x => FreshAuthorityFenceAsync(scope, x), token) is { } replay) return replay;
        var original = await ReadBaseWithFenceAsync(scope, originalId, token);
        await RequireDestinationAsync(scope, original.SourceLocationId, original.SourceCustodianKind, original.SourceCustodianId, token);
        final = await FinalizeAsync(scope, metadata, token);
        return await BaseTransferWriter.ReverseBaseAsync(originalId, request, final, x => FreshAuthorityFenceAsync(scope, x), token);
    }
    public async Task<InventoryTransferResultV2> AcceptBaseAsync(Guid id, Guid lineId, AcceptInventoryTransferLineV2 request, InventoryCommandMetadata metadata, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var scope = await RequireAsync(InventoryPermissionManifestV1.StockTransferWrite, token); var final = await FinalizeAsync(scope, metadata, token);
        if (await BaseTransferWriter.ReplayBaseAcceptAsync(id, lineId, request, final, x => FreshAuthorityFenceAsync(scope, x), token) is { } replay) return replay;
        var transfer = await ReadBaseWithFenceAsync(scope, id, token);
        await RequireDestinationAsync(scope, transfer.DestinationLocationId, transfer.DestinationCustodianKind, transfer.DestinationCustodianId, token);
        final = await FinalizeAsync(scope, metadata, token);
        return await BaseTransferWriter.AcceptBaseAsync(id, lineId, request, final, x => FreshAuthorityFenceAsync(scope, x), token);
    }
}
