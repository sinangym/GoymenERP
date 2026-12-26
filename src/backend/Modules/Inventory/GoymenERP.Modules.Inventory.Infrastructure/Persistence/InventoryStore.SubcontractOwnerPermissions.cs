using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Api = GoymenERP.Modules.Inventory.Application.InventorySubcontractOwnerPermissionApiV1;
using Codes = GoymenERP.Modules.Inventory.Application.InventorySubcontractOwnerPermissionCodesV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractOwnerPermissionStatusesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>Q06: a customer's permission to send its goods to a subcontractor, per job, customer and kilograms. No stock moves here.</summary>
public sealed partial class InventoryStore : IInventorySubcontractOwnerPermissionStoreV1
{
    internal const string RecordSubcontractOwnerPermissionCommand = "inventory.subcontract-owner-permission.record.v1";
    internal const string DecideSubcontractOwnerPermissionCommand = "inventory.subcontract-owner-permission.decide.v1";
    private const string SubcontractOwnerPermissionEntityType = "Inventory.SubcontractOwnerPermission";

    public async Task<InventorySubcontractOwnerPermissionResultV1> RecordSubcontractOwnerPermissionAsync(
        RecordInventorySubcontractOwnerPermissionV1 request, IReadOnlyCollection<Guid> orderLabelIds, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(orderLabelIds);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var reason = OwnerPermissionText(request.Reason, Api.MaximumReasonLength);
        var document = string.IsNullOrWhiteSpace(request.Document) ? null : OwnerPermissionText(request.Document, Api.MaximumDocumentLength);
        if (request.PermissionId == Guid.Empty || request.SubcontractOrderId == Guid.Empty || request.OwnerPartyId == Guid.Empty
            || ShortfallKilograms(request.QuantityKg) is not { } kilograms)
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);

        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new
        {
            request.PermissionId, request.SubcontractOrderId, request.OwnerPartyId, quantityKg = kilograms.ToString(), document, reason,
        });
        if (await FindOwnerPermissionReplayAsync(RecordSubcontractOwnerPermissionCommand, keyHash, payloadHash, metadata, freshAuthorityFence,
            cancellationToken) is { } replay) return replay;

        if (!await dbContext.Balances.AsNoTracking().AnyAsync(row => orderLabelIds.Contains(row.LabelId) && row.QuantityKg > 0m
            && row.OwnerKind == (int)StockPartyKind.Counterparty && row.OwnerId == request.OwnerPartyId, cancellationToken))
            throw TransferError(409, Codes.OwnerNotOnOrder);

        var row = new SubcontractOwnerPermissionRow
        {
            Id = request.PermissionId, CompanyId = companyContext.CompanyId, SubcontractOrderId = request.SubcontractOrderId,
            OwnerPartyId = request.OwnerPartyId, QuantityKg = kilograms.Value, Document = document, Reason = reason, RecordedBy = metadata.ActorId.Trim(),
            RecordedAtUtc = timeProvider.GetUtcNow(), CorrelationId = metadata.CorrelationId.Trim(), Status = SubcontractOwnerPermissionRow.Pending,
        };
        dbContext.SubcontractOwnerPermissions.Add(row);
        return await SaveOwnerPermissionAsync(row, RecordSubcontractOwnerPermissionCommand, "Record", "{}", reason, keyHash, payloadHash, metadata,
            freshAuthorityFence, Codes.AlreadyRecorded, cancellationToken);
    }

    public async Task<InventorySubcontractOwnerPermissionResultV1> DecideSubcontractOwnerPermissionAsync(Guid permissionId,
        DecideInventorySubcontractOwnerPermissionV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        var reason = OwnerPermissionText(request.Reason, Api.MaximumReasonLength);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { permissionId, request.Approve, reason });
        if (await FindOwnerPermissionReplayAsync(DecideSubcontractOwnerPermissionCommand, keyHash, payloadHash, metadata, freshAuthorityFence,
            cancellationToken) is { } replay) return replay;

        var row = await dbContext.SubcontractOwnerPermissions.SingleOrDefaultAsync(candidate => candidate.Id == permissionId, cancellationToken)
            ?? throw TransferError(404, InventoryTransferCodesV1.TransferNotFound);
        if (row.Status != SubcontractOwnerPermissionRow.Pending) throw TransferError(409, Codes.AlreadyDecided);
        if (IsRecordedBy(row, metadata.ActorId)) throw TransferError(409, Codes.SelfApproval);

        var before = JsonSerializer.Serialize(OwnerPermissionView(row, metadata.ActorId), Json);
        row.Status = request.Approve ? SubcontractOwnerPermissionRow.Approved : SubcontractOwnerPermissionRow.Rejected;
        row.DecidedBy = metadata.ActorId.Trim();
        row.DecidedAtUtc = timeProvider.GetUtcNow();
        row.DecisionReason = reason;
        return await SaveOwnerPermissionAsync(row, DecideSubcontractOwnerPermissionCommand, request.Approve ? "Approve" : "Reject", before, reason,
            keyHash, payloadHash, metadata, freshAuthorityFence, InventoryTransferCodesV1.ConcurrentChange, cancellationToken);
    }

    public async Task<InventorySubcontractOwnerPermissionsV1> ReadSubcontractOwnerPermissionsAsync(Guid? subcontractOrderId, string actorId,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        var stored = dbContext.SubcontractOwnerPermissions.AsNoTracking();
        var chosen = subcontractOrderId is { } orderId
            ? stored.Where(row => row.SubcontractOrderId == orderId).OrderByDescending(row => row.RecordedAtUtc).ThenBy(row => row.Id)
            : stored.Where(row => row.Status == SubcontractOwnerPermissionRow.Pending).OrderBy(row => row.RecordedAtUtc).ThenBy(row => row.Id);
        var rows = await chosen.Take(Api.Window + 1).ToListAsync(cancellationToken);
        return new([.. rows.Take(Api.Window).Select(row => OwnerPermissionView(row, actorId))], rows.Count > Api.Window);
    }

    /// <summary>
    /// The customers whose goods are on a shipment. Everything that left on the order counts against the permission, dispatches from before
    /// this rule included; only what came back unprocessed and was confirmed may be sent again under it.
    /// </summary>
    private async Task<InventorySubcontractShipmentOwnerV1[]> SubcontractShipmentOwnersAsync(Guid orderId,
        IEnumerable<(int OwnerKind, Guid OwnerId, decimal Kilograms)> sending, CancellationToken cancellationToken)
    {
        var goods = sending.Where(row => row.OwnerKind == (int)StockPartyKind.Counterparty).GroupBy(row => row.OwnerId)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Kilograms));
        if (goods.Count == 0) return [];
        var permissions = await dbContext.SubcontractOwnerPermissions.AsNoTracking().Where(row => row.SubcontractOrderId == orderId
            && row.Status != SubcontractOwnerPermissionRow.Rejected).Select(row => new { row.OwnerPartyId, row.QuantityKg, row.Status }).ToListAsync(cancellationToken);
        var left = await (from dispatch in dbContext.TransferDispatches.AsNoTracking()
                          where dispatch.SubcontractOrderId == orderId
                              && !dbContext.TransferDispatchCancellations.Any(row => row.TransferId == dispatch.TransferId)
                          join bucket in dbContext.TransferBuckets.AsNoTracking() on dispatch.TransferId equals bucket.TransferId
                          where bucket.OwnerKind == (int)StockPartyKind.Counterparty
                          select new { bucket.TransferId, bucket.LineId, bucket.OwnerId, bucket.StoredQuantityKg }).ToListAsync(cancellationToken);
        if (left.FirstOrDefault(row => row.StoredQuantityKg is null) is { } unknown)
            throw new InventoryTransferException(409, InventoryTransferSubcontractCodesV1.SentWeightUnknown) { RelatedTransferId = unknown.TransferId };
        var owners = left.GroupBy(row => (row.TransferId, row.LineId)).ToDictionary(group => group.Key, group => group.Select(row => row.OwnerId).Distinct().ToArray());
        var returned = (await dbContext.SubcontractReturnReviews.AsNoTracking().Where(row => row.SubcontractOrderId == orderId && row.IsUnprocessed)
                .Select(row => new { row.SentTransferId, row.SentLineId, row.ReturnedKg }).ToListAsync(cancellationToken))
            // Goods of two owners on one line cannot be told apart when they come back; they stay counted as sent.
            .Select(row => (Owner: row is { SentTransferId: { } transferId, SentLineId: { } lineId } && owners.TryGetValue((transferId, lineId), out var found)
                && found.Length == 1 ? found[0] : Guid.Empty, row.ReturnedKg)).ToLookup(row => row.Owner, row => row.ReturnedKg);
        return [.. goods.OrderBy(row => row.Key).Select(row =>
        {
            decimal Of(int status) => permissions.Where(item => item.OwnerPartyId == row.Key && item.Status == status).Sum(item => item.QuantityKg);
            var (permitted, sent) = (Of(SubcontractOwnerPermissionRow.Approved),
                left.Where(item => item.OwnerId == row.Key).Sum(item => item.StoredQuantityKg!.Value) - returned[row.Key].Sum());
            return new InventorySubcontractShipmentOwnerV1(row.Key, KgText(permitted), KgText(Of(SubcontractOwnerPermissionRow.Pending)), KgText(sent),
                KgText(row.Value), KgText(Math.Max(0m, sent + row.Value - permitted)));
        })];
    }

    private async Task<InventorySubcontractOwnerPermissionResultV1?> FindOwnerPermissionReplayAsync(string command, string keyHash, string payloadHash,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null) return null;
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
            throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
        return new(JsonSerializer.Deserialize<InventorySubcontractOwnerPermissionV1>(prior.ResultJson, Json)
            ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable), true, prior.CorrelationId);
    }

    private async Task<InventorySubcontractOwnerPermissionResultV1> SaveOwnerPermissionAsync(SubcontractOwnerPermissionRow row, string command,
        string operation, string before, string reason, string keyHash, string payloadHash, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, string duplicateCode, CancellationToken cancellationToken)
    {
        var view = OwnerPermissionView(row, metadata.ActorId);
        var json = JsonSerializer.Serialize(view, Json);
        var decided = row.Status != SubcontractOwnerPermissionRow.Pending;
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = row.CompanyId, CommandName = command, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId, PayloadHash = payloadHash,
            TargetId = row.Id, ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = row.DecidedAtUtc ?? row.RecordedAtUtc,
        });
        Audit(metadata, row.CompanyId, SubcontractOwnerPermissionEntityType, row.Id, command, operation,
            versionBefore: decided ? 1 : null, versionAfter: decided ? 2 : 1, before, json, reason);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            dbContext.ChangeTracker.Clear();
            throw TransferError(409, duplicateCode, exception);
        }

        return new(view, false, metadata.CorrelationId);
    }

    private static InventorySubcontractOwnerPermissionV1 OwnerPermissionView(SubcontractOwnerPermissionRow row, string actorId) =>
        new(row.Id, row.SubcontractOrderId, row.OwnerPartyId, KgText(row.QuantityKg), row.Document, row.Reason, row.Status switch
        {
            SubcontractOwnerPermissionRow.Pending => Statuses.PendingApproval,
            SubcontractOwnerPermissionRow.Approved => Statuses.Approved,
            SubcontractOwnerPermissionRow.Rejected => Statuses.Rejected,
            _ => throw TransferError(503, InventoryTransferCodesV1.Unavailable),
        }, IsRecordedBy(row, actorId), row.RecordedAtUtc, row.DecisionReason);

    private static bool IsRecordedBy(SubcontractOwnerPermissionRow row, string actorId) =>
        string.Equals(row.RecordedBy, actorId.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string OwnerPermissionText(string? text, int maximumLength) =>
        text?.Trim() is { Length: > 0 } value && value.Length <= maximumLength && !value.Any(char.IsControl)
            ? value : throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
}
