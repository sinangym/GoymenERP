using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventorySubcontractReturnCodesV1;
using Statuses = GoymenERP.Modules.Inventory.Application.InventorySubcontractReturnStatusesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>LOJ-D33: goods that came back from a subcontractor and the dispatch they left on.</summary>
public sealed partial class InventoryStore : IInventorySubcontractReturnStoreV1
{
    internal const string ReviewSubcontractReturnCommand = "inventory.subcontract-return.review.v1";
    private const string SubcontractReturnEntityType = "Inventory.SubcontractReturn";

    public async Task<InventorySubcontractReturnResultV1> ReviewSubcontractReturnAsync(Guid transferId, Guid lineId,
        ReviewInventorySubcontractReturnV1 request, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        RequireTransferCall(metadata);
        if (transferId == Guid.Empty || lineId == Guid.Empty || string.IsNullOrEmpty(request.ReturnedKg) || request.ReturnedKg.Length > 32
            || request.Reason?.Trim() is not { Length: > 0 and <= InventorySubcontractReturnApiV1.MaximumReasonLength } reason
            || reason.Any(char.IsControl))
            throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
        try
        {
            return await WithinPhysicalValidationTransactionAsync(() => ReviewSubcontractReturnCoreAsync(transferId, lineId, request, reason,
                metadata, freshAuthorityFence, cancellationToken), cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsUniqueConstraintViolation(exception))
        {
            throw TransferError(409, InventoryTransferCodesV1.ConcurrentChange, exception);
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private async Task<InventorySubcontractReturnResultV1> ReviewSubcontractReturnCoreAsync(Guid transferId, Guid lineId,
        ReviewInventorySubcontractReturnV1 request, string reason, InventoryCommandMetadata metadata,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken)
    {
        // One company lock with every dispatch: two returns of one dispatch line cannot both fit into the same sent kilograms.
        await LockPhysicalValidationAsync(cancellationToken);
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { transferId, lineId, request.Unprocessed, request.ReturnedKg, reason });
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == ReviewSubcontractReturnCommand
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
            if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
                throw TransferError(409, InventoryTransferCodesV1.IdempotencyConflict);
            return new(JsonSerializer.Deserialize<InventorySubcontractReturnV1>(prior.ResultJson, Json)
                ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable), true, prior.CorrelationId);
        }

        var line = await SubcontractReturnLines().SingleOrDefaultAsync(row => row.TransferId == transferId && row.LineId == lineId, cancellationToken)
            ?? throw TransferError(404, Codes.NotFound);
        if (await dbContext.SubcontractReturnReviews.AnyAsync(row => row.TransferId == transferId && row.LineId == lineId, cancellationToken))
            throw TransferError(409, Codes.AlreadyReviewed);
        var current = await SubcontractReturnAsync(line, cancellationToken);
        if (!string.Equals(current.ReturnedKg, request.ReturnedKg, StringComparison.Ordinal))
            throw TransferError(409, Codes.Changed);
        if (request.Unprocessed && current.Status != Statuses.Waiting)
            throw TransferError(409, current.Status == Statuses.ExceedsSent ? Codes.ExceedsSent : Codes.SourceUnknown);

        var now = timeProvider.GetUtcNow();
        var (companyId, actor, correlation) = (companyContext.CompanyId, metadata.ActorId.Trim(), metadata.CorrelationId.Trim());
        dbContext.SubcontractReturnReviews.Add(new SubcontractReturnReviewRow
        {
            CompanyId = companyId, TransferId = transferId, LineId = lineId, LabelId = line.LabelId, ProductId = line.ProductId,
            ReturnedKg = line.ReturnedKg, IsUnprocessed = request.Unprocessed, SentTransferId = current.SentTransferId,
            SentLineId = current.SentLineId, SubcontractOrderId = current.SubcontractOrderId,
            SentKg = current.SentKg is { } sent ? decimal.Parse(sent, System.Globalization.CultureInfo.InvariantCulture) : null,
            Reason = reason, RecordedBy = actor, RecordedAtUtc = now, CorrelationId = correlation,
        });
        var view = current with { Status = request.Unprocessed ? Statuses.Unprocessed : Statuses.Processed, Reason = reason };
        var json = JsonSerializer.Serialize(view, Json);
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId, CommandName = ReviewSubcontractReturnCommand, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId,
            PayloadHash = payloadHash, TargetId = transferId, ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = now,
        });
        Audit(metadata, companyId, SubcontractReturnEntityType, transferId, "inventory.subcontract-return.reviewed.v1", "Review",
            versionBefore: null, versionAfter: 1, JsonSerializer.Serialize(current, Json), json, reason);
        await RequireFreshAuthorityAsync(freshAuthorityFence, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return new(view, false, metadata.CorrelationId);
    }

    public async Task<InventoryOpenSubcontractReturnsV1> ReadOpenSubcontractReturnsAsync(CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        // Goods made there are not goods that came back, and a place no subcontract order ever sent to only stores.
        var lines = await SubcontractReturnLines()
            .Where(line => !dbContext.SubcontractReturnReviews.Any(row => row.TransferId == line.TransferId && row.LineId == line.LineId)
                && !dbContext.LabelTransformationOutputs.Any(output => output.LabelId == line.LabelId && dbContext.LabelTransformations.Any(row =>
                    row.Id == output.TransformationId && row.Kind == (int)InventoryLabelTransformationKind.Manufacturing))
                && dbContext.Transfers.Any(sent => sent.DestinationLocationId == line.LocationId && dbContext.TransferDispatches.Any(row =>
                    row.TransferId == sent.Id && row.SubcontractOrderId != null)))
            .OrderBy(line => line.ReturnedAtUtc).ThenBy(line => line.TransferId).ThenBy(line => line.LineId)
            .Take(InventorySubcontractReturnApiV1.OpenWindow + 1).ToListAsync(cancellationToken);
        var items = new List<InventorySubcontractReturnV1>();
        foreach (var line in lines.Take(InventorySubcontractReturnApiV1.OpenWindow))
            items.Add(await SubcontractReturnAsync(line, cancellationToken));
        return new(items, lines.Count > InventorySubcontractReturnApiV1.OpenWindow);
    }

    /// <summary>Ordered, sent, returned unprocessed and still to be sent, per product of the order.</summary>
    internal async Task<IReadOnlyList<SubcontractProductRemaining>> ReadSubcontractRemainingAsync(Guid orderId,
        IReadOnlyCollection<InventorySubcontractOrderMaterialV1> materials, CancellationToken cancellationToken)
    {
        RequireResolvedCompany();
        var (sent, returned) = await SubcontractKilogramsAsync(orderId, cancellationToken);
        return SubcontractShipmentExcess.Remaining([.. materials.Select(row => new SubcontractProductKilograms(row.ProductId, row.QuantityKg))], sent, returned);
    }

    /// <summary>Accepted kilogram lines from a place a counterparty keeps to one of the company's own.</summary>
    private IQueryable<SubcontractReturnLine> SubcontractReturnLines() =>
        from transfer in dbContext.Transfers.AsNoTracking()
        where transfer.QuantityKind == 1 && transfer.SourceCustodianKind == (int)StockPartyKind.Counterparty
            && transfer.DestinationCustodianKind == (int)StockPartyKind.Company
        join dispatch in dbContext.TransferDispatches.AsNoTracking() on transfer.Id equals dispatch.TransferId
        join line in dbContext.TransferLines.AsNoTracking() on transfer.Id equals line.TransferId
        join left in dbContext.TransferDispatchLines.AsNoTracking() on new { line.TransferId, line.LineId } equals new { left.TransferId, left.LineId }
        join label in dbContext.Labels.AsNoTracking() on left.PhysicalLabelId ?? line.LabelId equals label.Id
        where left.StoredActualKg != null
            && dbContext.TransferAcceptances.Any(row => row.TransferId == line.TransferId && row.LineId == line.LineId)
        select new SubcontractReturnLine
        {
            TransferId = line.TransferId, LineId = line.LineId, LocationId = transfer.SourceLocationId, PartyId = transfer.SourceCustodianId,
            LabelId = label.Id, LabelCode = label.Code, ProductId = label.ProductId, DispatchedAtUtc = dispatch.RecordedAtUtc,
            ReturnedAtUtc = dbContext.TransferAcceptances.Where(row => row.TransferId == line.TransferId && row.LineId == line.LineId)
                .Max(row => row.AcceptedAtUtc),
            // A shortage never came back; an excess is not part of what was sent.
            ReturnedKg = left.StoredActualKg!.Value - (dbContext.TransferReceipts.Where(row => row.TransferId == line.TransferId && row.LineId == line.LineId)
                .Sum(row => (decimal?)row.ShortageKg) ?? 0m),
        };

    private async Task<InventorySubcontractReturnV1> SubcontractReturnAsync(SubcontractReturnLine line, CancellationToken cancellationToken)
    {
        var source = await SentLineOfAsync(line, cancellationToken);
        var confirmed = source is null ? 0m : await dbContext.SubcontractReturnReviews.AsNoTracking()
            .Where(row => row.IsUnprocessed && row.SentTransferId == source.TransferId && row.SentLineId == source.LineId)
            .SumAsync(row => row.ReturnedKg, cancellationToken);
        var status = source is null || line.ReturnedKg <= 0m ? Statuses.SourceUnknown
            : confirmed + line.ReturnedKg > source.SentKg ? Statuses.ExceedsSent : Statuses.Waiting;
        return new(line.TransferId, line.LineId, line.LabelId, line.LabelCode, line.ProductId, line.PartyId, line.ReturnedAtUtc, KgText(line.ReturnedKg),
            status, source?.OrderId, source?.TransferId, source?.LineId, source is null ? null : KgText(source.SentKg),
            source is null ? null : KgText(confirmed), null);
    }

    /// <summary>
    /// The last dispatch before the return that brought this label, or the label it was split from, to the place it came back from. A
    /// merge has no single dispatch and an output of production is not what was sent: both stay unknown.
    /// </summary>
    private async Task<SentLine?> SentLineOfAsync(SubcontractReturnLine line, CancellationToken cancellationToken)
    {
        var labelId = line.LabelId;
        for (var visited = new HashSet<Guid>(); visited.Add(labelId);)
        {
            var id = labelId;
            var sent = await (from dispatch in dbContext.TransferDispatches.AsNoTracking()
                              where dispatch.RecordedAtUtc <= line.DispatchedAtUtc && dispatch.TransferId != line.TransferId
                                  && !dbContext.TransferDispatchCancellations.Any(row => row.TransferId == dispatch.TransferId)
                              join transfer in dbContext.Transfers.AsNoTracking() on dispatch.TransferId equals transfer.Id
                              where transfer.DestinationLocationId == line.LocationId && transfer.DestinationCustodianId == line.PartyId
                                  && transfer.DestinationCustodianKind == (int)StockPartyKind.Counterparty
                              join planned in dbContext.TransferLines.AsNoTracking() on dispatch.TransferId equals planned.TransferId
                              join left in dbContext.TransferDispatchLines.AsNoTracking() on new { planned.TransferId, planned.LineId }
                                  equals new { left.TransferId, left.LineId }
                              where (left.PhysicalLabelId ?? planned.LabelId) == id
                              join label in dbContext.Labels.AsNoTracking() on id equals label.Id
                              orderby dispatch.RecordedAtUtc descending, left.LabelVersionAfterDispatch descending
                              select new { planned.TransferId, planned.LineId, dispatch.SubcontractOrderId, left.StoredActualKg, label.ProductId })
                .FirstOrDefaultAsync(cancellationToken);
            if (sent is not null)
                return sent is { SubcontractOrderId: { } order, StoredActualKg: { } kilograms } && sent.ProductId == line.ProductId
                    ? new(sent.TransferId, sent.LineId, order, kilograms) : null;

            var parents = await (from output in dbContext.LabelTransformationOutputs.AsNoTracking()
                                 where output.LabelId == id
                                 join transformation in dbContext.LabelTransformations.AsNoTracking() on output.TransformationId equals transformation.Id
                                 join input in dbContext.LabelTransformationInputs.AsNoTracking() on output.TransformationId equals input.TransformationId
                                 select new { transformation.Kind, input.LabelId }).Take(2).ToArrayAsync(cancellationToken);
            if (parents is not [{ Kind: (int)InventoryLabelTransformationKind.Split } parent]) return null;
            labelId = parent.LabelId;
        }

        return null;
    }

    private sealed record SentLine(Guid TransferId, Guid LineId, Guid OrderId, decimal SentKg);

    private sealed class SubcontractReturnLine
    {
        public Guid TransferId { get; init; }
        public Guid LineId { get; init; }
        public Guid LocationId { get; init; }
        public Guid PartyId { get; init; }
        public Guid LabelId { get; init; }
        public string LabelCode { get; init; } = string.Empty;
        public Guid ProductId { get; init; }
        public DateTimeOffset DispatchedAtUtc { get; init; }
        public DateTimeOffset ReturnedAtUtc { get; init; }
        public decimal ReturnedKg { get; init; }
    }
}
