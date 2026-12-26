using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.CustomerReturns;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;
using Codes = GoymenERP.Modules.Inventory.Application.InventoryLotTraceCodesV1;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>ALS-D174: the origin and the declared quality of a received lot, and the stock that waits for them.</summary>
public sealed partial class InventoryStore : IInventoryLotTraceReadPortV1
{
    internal const string SetLotTraceCommand = "inventory.lot-trace.set.v1";
    internal const string ReleaseLotTraceCommand = "inventory.lot-trace.release.v1";
    private const string LotTraceEntityType = "Inventory.LotTrace";
    internal static JsonSerializerOptions TraceJson => Json;
    private const string ReceivedWithGoods = "Mal kabulde kaydedildi.";

    internal async Task<InventoryLotTraceResultV1> SetLotTraceAsync(SetInventoryLotTraceV1 request, InventoryCommandMetadata metadata, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!InventoryLotTraceV1.IsValid(request.OriginCountryCode, request.DeclaredQuality, request.TraceHold))
            throw TraceError(400, Codes.ValidationFailed);
        return await LotTraceCommandAsync(SetLotTraceCommand, request.CompanyId, request.LotId, request.ExpectedLotTraceVersion, request.Reason, request,
            metadata, async (history, reason) =>
            {
                var current = history.LastOrDefault();
                var held = Labels(current);
                if (current?.TraceHold is null && request.TraceHold is not null) held = await HoldLotAsync(request.LotId, metadata, token);
                else if (current?.TraceHold is not null && request.TraceHold is null)
                {
                    // Changing the facts, by way of "documents pending" too, is not the answer of a quality control.
                    if (history.Skip(history.FindLastIndex(row => row.IsRelease) + 1).Any(row => row.TraceHold == InventoryLotTraceV1.QualityControlPending))
                        throw TraceError(409, Codes.ReleaseRequired);
                    await FreeLotAsync(held, metadata, token);
                    held = [];
                }

                return NewTrace(request.LotId, (current?.Version ?? 0) + 1, request.OriginCountryCode, request.DeclaredQuality, request.TraceHold, held,
                    false, reason, metadata);
            }, token);
    }

    internal Task<InventoryLotTraceResultV1> ReleaseLotTraceAsync(ReleaseInventoryLotTraceHoldV1 request, InventoryCommandMetadata metadata, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        return LotTraceCommandAsync(ReleaseLotTraceCommand, request.CompanyId, request.LotId, request.ExpectedLotTraceVersion, request.Reason, request,
            metadata, async (history, reason) =>
            {
                if (history.LastOrDefault() is not { TraceHold: InventoryLotTraceV1.QualityControlPending } current)
                    throw TraceError(409, Codes.NoQualityControl);
                if (history.Any(row => !row.IsRelease && string.Equals(row.RecordedBy, metadata.ActorId, StringComparison.Ordinal)))
                    throw TraceError(409, Codes.SelfRelease);
                await FreeLotAsync(Labels(current), metadata, token);
                return NewTrace(request.LotId, current.Version + 1, current.OriginCountryCode, current.DeclaredQuality, null, [], true, reason, metadata);
            }, token);
    }

    private async Task<InventoryLotTraceResultV1> LotTraceCommandAsync(string command, Guid companyId, Guid lotId, string expectedVersion, string? reasonText,
        object request, InventoryCommandMetadata metadata, Func<List<LotTraceRow>, string, Task<LotTraceRow>> change, CancellationToken token)
    {
        RequireMetadata(metadata);
        RequireResolvedCompany();
        if (companyId == Guid.Empty || lotId == Guid.Empty || reasonText?.Trim() is not { Length: > 0 and <= InventoryLotTraceV1.MaximumReasonLength } reason
            || !long.TryParse(expectedVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var expected)
            || expected.ToString(CultureInfo.InvariantCulture) != expectedVersion)
            throw TraceError(400, Codes.ValidationFailed);
        if (companyId != companyContext.CompanyId) throw TraceError(404, Codes.NotFound);
        var (keyHash, payloadHash) = (GenealogyHash(metadata.IdempotencyKey.Trim()), GenealogyPayloadHash(request));
        try
        {
            var prior = await dbContext.Commands.AsNoTracking().SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, token);
            if (prior is not null)
            {
                if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, metadata.ActorId, StringComparison.Ordinal))
                    throw TraceError(409, Codes.IdempotencyConflict);
                return new(JsonSerializer.Deserialize<InventoryLotTraceStateV1>(prior.ResultJson, Json) ?? throw TraceError(503, Codes.Unavailable), true,
                    prior.CorrelationId);
            }

            if (!await dbContext.Lots.AsNoTracking().AnyAsync(row => row.Id == lotId, token)) throw TraceError(404, Codes.NotFound);
            var history = await dbContext.LotTraces.AsNoTracking().Where(row => row.LotId == lotId).OrderBy(row => row.Version).ToListAsync(token);
            var current = history.LastOrDefault();
            if ((current?.Version ?? 0) != expected) throw TraceError(409, Codes.VersionConflict);
            var next = await change(history, reason);
            var (before, after) = (Trace(lotId, current), Trace(lotId, next));
            dbContext.LotTraces.Add(next);
            dbContext.Commands.Add(new InventoryCommandRow
            {
                CompanyId = companyId,
                CommandName = command,
                IdempotencyKeyHash = keyHash,
                ActorId = metadata.ActorId,
                PayloadHash = payloadHash,
                TargetId = lotId,
                ResultJson = JsonSerializer.Serialize(after, Json),
                CorrelationId = metadata.CorrelationId,
                RecordedAtUtc = next.RecordedAtUtc,
            });
            Audit(metadata, companyId, LotTraceEntityType, lotId, next.IsRelease ? "inventory.lot-trace.released.v1" : "inventory.lot-trace.set.v1",
                next.IsRelease ? "Release" : "Set", current?.Version, next.Version, current is null ? "{}" : JsonSerializer.Serialize(before, Json),
                JsonSerializer.Serialize(after, Json), reason);
            await dbContext.SaveChangesAsync(token);
            return new(after, false, metadata.CorrelationId);
        }
        catch (InventoryStoreException exception)
        {
            throw exception.Code is InventoryStoreCodes.ConcurrentChange or InventoryStoreCodes.DuplicateSource or InventoryStoreCodes.SourceGrainMismatch
                ? TraceError(409, Codes.ConcurrentChange, exception) : exception.Code == InventoryCustomerReturnStockCodesV1.Held
                ? TraceError(409, exception.Code, exception) : TraceError(503, Codes.Unavailable, exception);
        }
        catch (InventoryRuleException exception)
        {
            throw TraceError(409, Codes.InUse, exception);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw TraceError(409, Codes.ConcurrentChange, exception);
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintViolation(exception))
        {
            throw TraceError(409, Codes.ConcurrentChange, exception);
        }
    }

    /// <summary>What the receipt says of its lot. A lot that is already known, or waits, is not received again with other facts.</summary>
    internal async Task StageReceivedLotTraceAsync(Guid lotId, Guid labelId, string? originCountryCode, string? declaredQuality, string? traceHold,
        BlockState initialBlock, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var known = await dbContext.LotTraces.AsNoTracking().Where(row => row.LotId == lotId).OrderByDescending(row => row.Version).FirstOrDefaultAsync(token);
        if (known is not null)
        {
            if (known.TraceHold is not null || traceHold is not null || known.OriginCountryCode != originCountryCode || known.DeclaredQuality != declaredQuality)
                throw Refused(InventoryStoreCodes.LotConflict, "Aynı parti başka menşe, kalite ya da bekletme bilgisiyle yeniden alınamaz.");
            return;
        }

        if (originCountryCode is null && declaredQuality is null && traceHold is null) return;
        dbContext.LotTraces.Add(NewTrace(lotId, 1, originCountryCode, declaredQuality, traceHold,
            traceHold is not null && initialBlock == BlockState.Free ? [labelId] : [], false, ReceivedWithGoods, metadata));
    }

    private LotTraceRow NewTrace(Guid lotId, long version, string? originCountryCode, string? declaredQuality, string? traceHold,
        IReadOnlyCollection<Guid> held, bool isRelease, string reason, InventoryCommandMetadata metadata) => new()
        {
            CompanyId = companyContext.CompanyId,
            LotId = lotId,
            Version = version,
            OriginCountryCode = originCountryCode,
            DeclaredQuality = declaredQuality,
            TraceHold = traceHold,
            HeldLabelIdsJson = JsonSerializer.Serialize(held.Order(), Json),
            IsRelease = isRelease,
            Reason = reason,
            RecordedBy = metadata.ActorId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
            CorrelationId = metadata.CorrelationId,
        };

    /// <summary>Blocks every free kilogram of the lot; goods that somebody was promised, or that are not here, cannot be held.</summary>
    private async Task<IReadOnlyCollection<Guid>> HoldLotAsync(Guid lotId, InventoryCommandMetadata metadata, CancellationToken token)
    {
        var labels = await dbContext.Labels.Where(row => row.LotId == lotId).ToDictionaryAsync(row => row.Id, token);
        var ids = labels.Keys.ToArray();
        var free = (await LotStockAsync(ids, token)).Where(row => row.Block == (int)BlockState.Free).ToArray();
        if (free.Any(row => row.CustodianKind != (int)StockPartyKind.Company || row.CustodianId != companyContext.CompanyId)
            || await dbContext.PhysicalAllocations.AsNoTracking().AnyAsync(row => ids.Contains(row.LabelId) && row.Status == 1, token)
            || await (from bucket in dbContext.TransferBuckets.AsNoTracking()
                      where ids.Contains(bucket.LabelId) && dbContext.TransferDispatches.Any(row => row.TransferId == bucket.TransferId)
                          && !dbContext.TransferDispatchCancellations.Any(row => row.TransferId == bucket.TransferId)
                          && !dbContext.TransferAcceptances.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId)
                          && !dbContext.TransferLossDecisions.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId
                              && row.Decision == ApproveDecision)
                      select bucket).AnyAsync(token))
            throw TraceError(409, Codes.InUse);
        foreach (var row in free) await TurnLotStockAsync(row, labels[row.LabelId], BlockState.Blocked, metadata, token);
        return [.. free.Select(row => row.LabelId).Distinct()];
    }

    /// <summary>Frees what the hold blocked. Goods a customer sent back into the same label stay blocked for their own decision.</summary>
    private async Task FreeLotAsync(IReadOnlyCollection<Guid> held, InventoryCommandMetadata metadata, CancellationToken token)
    {
        if (held.Count == 0) return;
        var ids = held.ToArray();
        var returned = new Dictionary<StockPosition, ReturnedGoods>();
        foreach (var row in await dbContext.CustomerReturnStocks.AsNoTracking().Where(row => ids.Contains(row.LabelId)
            && row.ReturnedKg > row.AcceptedKg + row.SentBackKg).ToListAsync(token))
        {
            var (position, stays) = (await BlockedReturnPositionAsync(row, token), row.Stock.Returned.Minus(row.Stock.Accepted).Minus(row.Stock.SentBack));
            returned[position] = returned.TryGetValue(position, out var others) ? others.Plus(stays) : stays;
        }

        var labels = await dbContext.Labels.Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, token);
        foreach (var row in (await LotStockAsync(ids, token)).Where(row => row.Block == (int)BlockState.Blocked))
            await TurnLotStockAsync(row, labels[row.LabelId], BlockState.Free, metadata, token, returned);
    }

    private async Task<IReadOnlyList<BalanceStorageRow>> LotStockAsync(Guid[] labelIds, CancellationToken token) =>
        [.. (await dbContext.PhysicalBalances.AsNoTracking().Where(row => labelIds.Contains(row.LabelId)).ToListAsync(token))
            .Where(row => row is BalanceRow { QuantityKg: > 0m } or BaseUnitBalanceRow { BaseQuantity: > 0m })
            .OrderBy(row => row.LabelId).ThenBy(row => row.LocationId)];

    private async Task TurnLotStockAsync(BalanceStorageRow row, LabelRow label, BlockState to, InventoryCommandMetadata metadata,
        CancellationToken token, IReadOnlyDictionary<StockPosition, ReturnedGoods>? returned = null)
    {
        var identity = IdentityOnly(label);
        var stock = StoredBalance(row, identity);
        var stays = returned?.GetValueOrDefault(stock.Position);
        // Only kilogram goods come back from a customer.
        if (stays is not null && row is not BalanceRow) throw TraceError(409, InventoryCustomerReturnStockCodesV1.Held);
        var kilograms = row is BalanceRow weighed ? weighed.QuantityKg - (stays?.Kilograms ?? 0m) : 0m;
        if (row is BalanceRow && kilograms <= 0m) return;
        var pieces = stock.Pieces is { } counted ? counted.Value - (stays?.Pieces ?? 0) : 0;
        var target = Position(row.CompanyId, row.OwnerKind, row.OwnerId, row.CustodianKind, row.CustodianId, row.LocationId, identity, (int)to);
        StockMovementLine Line(StockPosition position, StockDirection direction) => row is BaseUnitBalanceRow measured
            ? StockMovementLine.InBaseUnit(position, direction, identity.BaseUnitBinding!, measured.BaseQuantity)
            : new(position, direction, Kilograms.Positive(kilograms), pieces > 0 ? PieceCount.Of(pieces) : null);
        var id = Guid.NewGuid();
        var movement = new StockMovement(id, row.CompanyId, to == BlockState.Blocked ? StockMovementKind.Block : StockMovementKind.Release, timeProvider.GetUtcNow(),
            new StockSourceReference(to == BlockState.Blocked ? InventoryLotTraceV1.BlockSourceKind : InventoryLotTraceV1.ReleaseSourceKind, id),
            [Line(stock.Position, StockDirection.Out), Line(target, StockDirection.In)], CostResult.NotCalculated);
        if (await StageMovementAsync(movement, metadata, recordAudit: true, token) != InventoryWriteOutcome.Recorded)
            throw TraceError(409, Codes.ConcurrentChange);
    }

    /// <summary>
    /// Goods of a waiting lot are not used, sent or freed by anything but the end of the wait. They can still be counted, scrapped,
    /// given back to the supplier or have their receipt undone.
    /// </summary>
    private async Task RequireNoWaitingLotTakenAsync(StockMovement movement, CancellationToken token)
    {
        if (movement.Kind is not (StockMovementKind.Issue or StockMovementKind.TransferDispatch or StockMovementKind.Release)
            || movement.Source.Kind == InventoryLotTraceV1.ReleaseSourceKind) return;
        if (await WaitsForTraceAsync([.. movement.Lines.Where(line => line.Direction == StockDirection.Out).Select(line => line.Position.LabelId).Distinct()], token))
            throw Refused(Codes.Hold, "Belge ya da kalite kontrolü bekleyen parti kullanılamaz.");
    }

    private Task<bool> WaitsForTraceAsync(IReadOnlyCollection<Guid> labelIds, CancellationToken token) =>
        (from label in dbContext.Labels.AsNoTracking()
         where labelIds.Contains(label.Id)
         join trace in dbContext.LotTraces.AsNoTracking() on label.LotId equals trace.LotId
         where trace.TraceHold != null && !dbContext.LotTraces.Any(later => later.LotId == trace.LotId && later.Version > trace.Version)
         select trace).AnyAsync(token);

    public async Task<IReadOnlyList<InventoryLotTraceStateV1>> ReadLotsAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lotIds);
        RequireResolvedCompany();
        var result = new List<InventoryLotTraceStateV1>();
        foreach (var batch in lotIds.Distinct().Order().Chunk(500))
        {
            var known = await dbContext.Lots.AsNoTracking().Where(row => batch.Contains(row.Id)).Select(row => row.Id).ToListAsync(cancellationToken);
            var traces = (await dbContext.LotTraces.AsNoTracking().Where(row => batch.Contains(row.LotId)).ToListAsync(cancellationToken))
                .GroupBy(row => row.LotId).ToDictionary(group => group.Key, group => group.MaxBy(row => row.Version));
            result.AddRange(known.Order().Select(lotId => Trace(lotId, traces.GetValueOrDefault(lotId))));
        }

        return result;
    }

    public async Task<InventoryLabelLotTraceV1?> ReadLabelAsync(Guid labelId, CancellationToken cancellationToken = default)
    {
        RequireResolvedCompany();
        if (!await dbContext.Labels.AsNoTracking().AnyAsync(row => row.Id == labelId, cancellationToken)) return null;
        if (await InventoryLabelAccountClasses.RootsAsync(dbContext, labelId, cancellationToken, throughProduction: true) is not { } roots)
            return new(labelId, false, []);
        var sources = new List<InventoryLotTraceSourceV1>();
        foreach (var batch in roots.Order().Chunk(500))
        {
            var labels = await (from label in dbContext.Labels.AsNoTracking()
                                where batch.Contains(label.Id)
                                join lot in dbContext.Lots.AsNoTracking() on label.LotId equals lot.Id
                                select new { label.Id, label.Code, label.ProductId, label.LotId, lot.HeatNumber, lot.CoilNumber }).ToListAsync(cancellationToken);
            var acceptances = await (from line in dbContext.MovementLines.AsNoTracking()
                                     where batch.Contains(line.LabelId)
                                     join movement in dbContext.Movements.AsNoTracking() on line.MovementId equals movement.Id
                                     where movement.Kind == (int)StockMovementKind.Receipt
                                         && (movement.SourceKind == InventoryGoodsReceiptContractV1.SourceKind
                                             || movement.SourceKind == InventoryUnorderedGoodsReceiptContractV2.SourceKind)
                                     select new { line.LabelId, movement.SourceId }).ToDictionaryAsync(row => row.LabelId, row => row.SourceId, cancellationToken);
            var traces = (await ReadLotsAsync([.. labels.Select(label => label.LotId)], cancellationToken)).ToDictionary(trace => trace.LotId);
            sources.AddRange(labels.Select(label => (label, trace: traces[label.LotId])).Select(row => new InventoryLotTraceSourceV1(row.label.LotId, row.label.Id,
                row.label.Code, row.label.ProductId, row.label.HeatNumber, row.label.CoilNumber,
                acceptances.TryGetValue(row.label.Id, out var acceptance) ? acceptance : null, row.trace.OriginCountryCode, row.trace.DeclaredQuality,
                row.trace.TraceHold, row.trace.LotTraceVersion)));
        }

        return new(labelId, true, [.. sources.OrderBy(source => source.LabelCode, StringComparer.Ordinal)]);
    }

    private static InventoryLotTraceStateV1 Trace(Guid lotId, LotTraceRow? row) => new(lotId, (row?.Version ?? 0).ToString(CultureInfo.InvariantCulture),
        row?.OriginCountryCode, row?.DeclaredQuality, row?.TraceHold);

    private static IReadOnlyCollection<Guid> Labels(LotTraceRow? row) => row is null ? [] : JsonSerializer.Deserialize<Guid[]>(row.HeldLabelIdsJson, Json) ?? [];

    private static InventoryLotTraceException TraceError(int status, string code, Exception? inner = null) => new(status, code, inner);
}
