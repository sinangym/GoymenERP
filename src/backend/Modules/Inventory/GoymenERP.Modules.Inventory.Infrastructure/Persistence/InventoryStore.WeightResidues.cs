using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Counts;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryWeightResidueCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>
/// SAT-D532: approving a weight residue records the count "zero pieces, zero kilograms" and approves it in one step, so stock, cost and
/// history are those of every stock count. The count's first person is whoever recorded the shipment that emptied the label: that
/// shipment said no piece is left. The approver is the actor of every audit event written here.
/// </summary>
public sealed partial class InventoryStore : IInventoryWeightResidueStoreV1
{
    internal const string ApproveWeightResiduesCommand = "inventory.weight-residue.approve.v1";

    public async Task<IReadOnlyList<InventoryWeightResidueFactV1>> ReadWeightResiduesAsync(int limit, IReadOnlyCollection<Guid>? labelIds = null,
        CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        var shipments = from movement in dbContext.Movements.AsNoTracking()
                        where movement.Kind == (int)StockMovementKind.Issue && movement.SourceKind == StockMovementSourceKinds.DefiniteShipment
                        join line in dbContext.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
                        select new { movement.Id, movement.SourceId, movement.SourceLineId, movement.OccurredAtUtc, movement.RecordedAtUtc,
                            movement.RecordedBy, line.LabelId, line.QuantityKg };
        var query = from balance in dbContext.Balances.AsNoTracking()
                    where balance.PieceCount == 0 && balance.QuantityKg > 0m
                    join label in dbContext.Labels.AsNoTracking() on balance.LabelId equals label.Id
                    select new { balance.LabelId, label.Code, label.Version, balance.ProductId, balance.LocationId, balance.QuantityKg,
                        ShippedAt = shipments.Where(row => row.LabelId == balance.LabelId).Max(row => (DateTimeOffset?)row.RecordedAtUtc) };
        if (labelIds is not null) query = query.Where(row => labelIds.Contains(row.LabelId));
        var residues = await query.OrderBy(row => row.ShippedAt).ThenBy(row => row.LabelId).Take(limit).ToListAsync(cancellationToken);
        var found = residues.Select(row => row.LabelId).Distinct().ToArray();
        var last = (await shipments.Where(row => found.Contains(row.LabelId)).ToListAsync(cancellationToken))
            .GroupBy(row => row.LabelId).ToDictionary(group => group.Key, group => group.MaxBy(row => row.RecordedAtUtc)!);
        // Only a definite shipment leaves kilograms without a piece. Any other state is not read as "no residue".
        if (last.Count != found.Length || residues.Count != found.Length)
            throw StockCountError(503, InventoryStockCountCodesV1.Unavailable);
        var instructions = await LoadingInstructionsAsync([.. last.Values.Select(row => row.SourceId).Distinct()], cancellationToken);
        return [.. residues.Select(row =>
        {
            var shipment = last[row.LabelId];
            return new InventoryWeightResidueFactV1(row.LabelId, row.Code, row.Version, row.ProductId, row.LocationId, row.QuantityKg,
                shipment.QuantityKg + row.QuantityKg, shipment.Id, shipment.OccurredAtUtc, shipment.RecordedBy,
                instructions.TryGetValue(shipment.Id, out var instruction) ? instruction : null, shipment.SourceLineId);
        })];
    }

    /// <summary>The loading instruction of each shipment movement, from the event the shipment wrote with it.</summary>
    private async Task<IReadOnlyDictionary<Guid, Guid>> LoadingInstructionsAsync(Guid[] shipmentIds, CancellationToken cancellationToken)
    {
        var stored = await dbContext.Commands.AsNoTracking().Where(row => row.CommandName == InventoryDefiniteShipmentOutboxV1.SourceOperation
            && row.TargetId != null && shipmentIds.Contains(row.TargetId.Value)).Select(row => row.ResultJson).ToListAsync(cancellationToken);
        var events = stored.Select(json => JsonSerializer.Deserialize<InventoryDefiniteShipmentResultV1>(json, Json)?.OutboxMessageId)
            .OfType<Guid>().ToArray();
        var payloads = await dbContext.OutboxMessages.AsNoTracking().Where(row => events.Contains(row.Id)
            && row.EventType == InventoryDefiniteShipmentOutboxV1.EventType).Select(row => row.PayloadJson).ToListAsync(cancellationToken);
        var result = new Dictionary<Guid, Guid>();
        foreach (var payload in payloads)
            if (JsonSerializer.Deserialize<InventoryDefiniteShipmentRecordedV1>(payload, Json) is { } recorded)
                result[recorded.MovementId] = recorded.LoadingInstructionId;
        return result;
    }

    public Task<InventoryWeightResiduesApprovedResultV1> ApproveWeightResiduesAsync(ApproveInventoryWeightResiduesV1 request,
        InventoryWeightResidueRulesV1 rules, InventoryCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence,
        CancellationToken cancellationToken = default) =>
        RunStockCountCommandAsync((fence, replayOnly) => ApproveWeightResiduesCoreAsync(request, rules, metadata, fence, replayOnly, cancellationToken),
            freshAuthorityFence, true, cancellationToken);

    private async Task<InventoryWeightResiduesApprovedResultV1> ApproveWeightResiduesCoreAsync(ApproveInventoryWeightResiduesV1 request,
        InventoryWeightResidueRulesV1 rules, InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, bool replayOnly,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(rules);
        RequireMetadata(metadata);
        RequireStockCountMetadata(metadata);
        var versions = new SortedDictionary<Guid, long>();
        if (request.Labels is not { Count: > 0 and <= InventoryWeightResidueApiV1.Window } asked
            || request.Reason?.Trim() is not { Length: > 0 and <= StockCount.MaximumReasonLength } reason || reason.Any(char.IsControl)
            || asked.Any(label => label is null || label.LabelId == Guid.Empty || !TryVersion(label.ExpectedLabelVersion, out var version)
                || !versions.TryAdd(label.LabelId, version)))
            throw StockCountError(400, InventoryStockCountCodesV1.ValidationFailed);

        var companyId = companyContext.CompanyId;
        var actor = metadata.ActorId.Trim();
        var keyHash = GenealogyHash(metadata.IdempotencyKey.Trim());
        var payloadHash = GenealogyPayloadHash(new { labels = versions.Select(entry => new { entry.Key, entry.Value }), reason });
        var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == ApproveWeightResiduesCommand
            && row.IdempotencyKeyHash == keyHash, cancellationToken);
        await RequireFreshAuthorityAsync(fence, cancellationToken);
        if (prior is not null)
        {
            if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
                throw StockCountError(409, InventoryStockCountCodesV1.IdempotencyConflict);
            return new(JsonSerializer.Deserialize<InventoryWeightResiduesApprovedV1>(prior.ResultJson, Json)
                ?? throw StockCountError(503, InventoryStockCountCodesV1.Unavailable), true, prior.CorrelationId);
        }

        if (replayOnly) throw StockCountError(409, InventoryStockCountCodesV1.ConcurrentChange);
        try
        {
            await LockPhysicalValidationAsync(cancellationToken);
        }
        catch (InventoryStoreException exception) when (exception.Code == InventoryStoreCodes.ConcurrentChange)
        {
            throw StockCountError(409, InventoryStockCountCodesV1.ConcurrentChange, exception);
        }

        var residues = (await ReadWeightResiduesAsync(InventoryWeightResidueApiV1.Window, [.. versions.Keys], cancellationToken))
            .ToDictionary(residue => residue.LabelId);
        await RequireFreshAuthorityAsync(fence, cancellationToken);
        foreach (var (labelId, version) in versions)
        {
            if (!residues.TryGetValue(labelId, out var residue)) throw Refused(labelId, Codes.NotAResidue);
            if (residue.LabelVersion != version) throw Refused(labelId, InventoryStockCountCodesV1.LabelVersionConflict);
            // The weighers were read for the shipment seen then; another one since has to be read again.
            if (!rules.WeighersByShipmentMovement.TryGetValue(residue.ShipmentMovementId, out var weighers))
                throw Refused(labelId, InventoryStockCountCodesV1.ConcurrentChange);
            if (InventoryWeightResidueService.IsSamePerson(residue, weighers, actor)) throw Refused(labelId, Codes.SamePerson);
            if (versions.Count > 1 && (weighers is null || !residue.IsBelow(rules.TogetherBelowPercent))) throw Refused(labelId, Codes.OneByOne);
        }

        var now = timeProvider.GetUtcNow();
        var closed = new List<InventoryWeightResidueClosedV1>();
        foreach (var labelId in versions.Keys)
        {
            try
            {
                closed.Add(await CloseWeightResidueAsync(residues[labelId], reason, now, metadata, fence, cancellationToken));
            }
            catch (InventoryStockCountException exception)
            {
                throw new InventoryStockCountException(exception.Status, exception.Code, exception) { LabelId = labelId };
            }
        }

        var approved = new InventoryWeightResiduesApprovedV1(closed, reason, actor, now);
        dbContext.Commands.Add(new InventoryCommandRow
        {
            CompanyId = companyId, CommandName = ApproveWeightResiduesCommand, IdempotencyKeyHash = keyHash, ActorId = metadata.ActorId,
            PayloadHash = payloadHash, TargetId = closed[0].CountId, ResultJson = JsonSerializer.Serialize(approved, Json),
            CorrelationId = metadata.CorrelationId.Trim(), RecordedAtUtc = now,
        });
        await SaveStockCountAsync(fence, cancellationToken);
        return new(approved, false, metadata.CorrelationId.Trim());

        static InventoryStockCountException Refused(Guid labelId, string code) => new(409, code) { LabelId = labelId };
    }

    private async Task<InventoryWeightResidueClosedV1> CloseWeightResidueAsync(InventoryWeightResidueFactV1 residue, string reason, DateTimeOffset now,
        InventoryCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken cancellationToken)
    {
        var balance = await dbContext.Balances.AsNoTracking().SingleAsync(row => row.LabelId == residue.LabelId && row.PieceCount == 0
            && row.QuantityKg > 0m, cancellationToken);
        var countId = Guid.NewGuid();
        var row = new StockCountRow
        {
            Id = countId, CompanyId = balance.CompanyId, LabelId = residue.LabelId, LabelVersion = residue.LabelVersion,
            OwnerKind = balance.OwnerKind, OwnerId = balance.OwnerId, CustodianKind = balance.CustodianKind, CustodianId = balance.CustodianId,
            LocationId = balance.LocationId, ProductId = balance.ProductId, Block = balance.Block, BookKg = balance.QuantityKg, CountedKg = 0m,
            BookPieceCount = 0, CountedPieceCount = 0, CountedAtUtc = now, Reason = reason,
            PayloadHash = GenealogyPayloadHash(new { countId, residue.LabelId, residue.LabelVersion, residue.ShipmentMovementId, reason }),
            RecordedAtUtc = now, RecordedBy = residue.ShippedBy.Trim(), CorrelationId = metadata.CorrelationId.Trim(),
        };
        dbContext.StockCounts.Add(row);
        Audit(metadata, row.CompanyId, StockCountEntityType, row.Id, "inventory.stock-count.recorded.v1", "Record", versionBefore: null,
            versionAfter: 1, before: "{}", after: JsonSerializer.Serialize(new { count = StockCountView(row, decision: null),
                weightResidueOfShipmentMovement = residue.ShipmentMovementId, bookedKg = Kilograms.Of(residue.BookedKg).ToString() }, Json), reason);
        await SaveStockCountAsync(fence, cancellationToken);
        var decided = await DecideStockCountCoreAsync(countId, new(InventoryStockCountDecisionKindV1.Approve, reason),
            metadata with { IdempotencyKey = $"weight-residue:{countId:N}" }, fence, replayOnly: false, cancellationToken);
        return new(residue.LabelId, countId, decided.Count.Decision?.AdjustmentMovementId
            ?? throw StockCountError(503, InventoryStockCountCodesV1.Unavailable), Kilograms.Of(residue.QuantityKg).ToString());
    }
}
