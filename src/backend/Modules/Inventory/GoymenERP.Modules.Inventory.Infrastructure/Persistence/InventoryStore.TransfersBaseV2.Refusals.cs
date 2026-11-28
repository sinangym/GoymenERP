using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;
public sealed partial class InventoryStore
{
    public Task<InventoryTransferResultV2?> RecordBaseDispatchRefusalAsync(Guid id, DispatchInventoryTransferV1 request,
        InventoryTransferException refusal, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence,
        CancellationToken token = default) => WithinPhysicalValidationTransactionAsync(async () =>
    {
        RequireTransferCall(metadata);
        if (refusal.Status != 409 || !RecordableDispatchRefusals.Contains(refusal.Code))
            throw new ArgumentOutOfRangeException(nameof(refusal), "Only a native terminal outgoing-document refusal is recorded.");
        _ = DispatchPayload(id, request);
        if (await ReplayBaseDispatchAsync(id, request, metadata, fence, token) is { } winner) return winner;
        var header = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token);
        await RequireFreshAuthorityAsync(fence, token);
        if (header is null) throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        if (header.QuantityKind != 2) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        await SaveBaseRefusalAsync(header, BaseDispatchCommand, request, refusal.Code, metadata, fence, token);
        return (InventoryTransferResultV2?)null;
    }, token);

    private async Task SaveBaseRefusalAsync(InventoryTransferRow header, string command, object request, string code,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token)
    {
        var refusal = JsonSerializer.Serialize(new BaseTransferRefusalReceipt(409, code), Json);
        dbContext.Commands.Add(new() { CompanyId = header.CompanyId, CommandName = command, TargetId = header.Id,
            ActorId = metadata.ActorId, IdempotencyKeyHash = GenealogyHash(metadata.IdempotencyKey.Trim()),
            PayloadHash = BaseTransferHash(header.Id, request), ResultJson = refusal,
            CorrelationId = metadata.CorrelationId, RecordedAtUtc = timeProvider.GetUtcNow() });
        var state = JsonSerializer.Serialize(new { transferId = header.Id, header.Version, header.Status }, Json);
        Audit(metadata, header.CompanyId, TransferEntityType, header.Id, command + ".refused", "TransferRefused",
            header.Version, header.Version, state, refusal, "Transfer işlemi reddedildi");
        await RequireFreshAuthorityAsync(fence, token);
        try { await dbContext.SaveChangesAsync(token); }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException || IsUniqueConstraintViolation(error))
        { throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, error); }
        await RequireFreshAuthorityAsync(fence, token);
    }
}
