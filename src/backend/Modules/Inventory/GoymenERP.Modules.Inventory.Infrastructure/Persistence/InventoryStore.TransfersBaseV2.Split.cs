using System.Text.Json;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    // Only the existing reverse-dispatch owner calls this under its physical validation lock.
    // It stages a repack, never a second transfer movement, save, transaction or command.
    private async Task<(LabelRow Label, Guid? Transformation)> StageBaseReversePieceAsync(BaseTransferFrame frame,
        InventoryTransferLineRow line, InventoryCommandMetadata metadata, DateTimeOffset occurredAt, CancellationToken token)
    {
        var binding = BaseTransferBinding(line);
        var ids = await BaseDescendantsAsync(line.LabelId, binding, token);
        var positions = await dbContext.PhysicalBalances.Where(x => ids.Contains(x.LabelId)).ToListAsync(token);
        var positive = positions.Where(x => x is BaseUnitBalanceRow { BaseQuantity: > 0m }).Cast<BaseUnitBalanceRow>()
            .Where(x => x.LocationId == frame.Header.SourceLocationId && x.CustodianKind == frame.Header.SourceCustodianKind
                && x.CustodianId == frame.Header.SourceCustodianId).ToArray();
        if (positions.Any(x => x is not BaseUnitBalanceRow row || row.UnitId != binding.UnitId || row.UnitProfileId != binding.ProfileId
                || row.UnitProfileVersion != binding.ProfileVersion || row.QuantityScale != binding.Scale)
            || positive.Length == 0)
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        var quantity = line.PlannedBaseQuantity!.Value;
        var total = positive.Sum(x => x.BaseQuantity);
        if (quantity > total) throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        if (await HoldsReturnAsync(ids, token)) throw TransferError(409, InventoryCustomerReturnStockCodesV1.Held);
        if (await WaitsForTraceAsync(ids, token)) throw TransferError(409, InventoryLotTraceCodesV1.Hold);
        if (await dbContext.PhysicalAllocations.AnyAsync(x => ids.Contains(x.LabelId)
                && x.Status == (int)Domain.Allocations.StockAllocationStatus.Active, token))
            throw TransferError(409, InventoryTransferCodesV1.ActiveAllocationConflict);
        var labels = await dbContext.Labels.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
        var root = labels[line.LabelId];
        if (!await BaseRepackVersionGapAsync(root.Id, line.ExpectedLabelVersion, root.Version, binding, token))
            throw TransferError(409, InventoryTransferCodesV1.LabelVersionConflict);
        foreach (var position in positive)
        {
            var label = labels[position.LabelId];
            if (ReadBaseUnitBinding(label) != binding || label.ProductId != root.ProductId || label.LotId != root.LotId
                || label.ProductVersion != root.ProductVersion || label.HeatNumber != root.HeatNumber || label.CoilNumber != root.CoilNumber)
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        }
        if (positive.Select(x => x.LabelId).Distinct().Count() == 1 && quantity == total)
        {
            var whole = labels[positive[0].LabelId];
            var creator = whole.Id == line.LabelId ? null : await dbContext.LabelTransformationOutputs.AsNoTracking()
                .SingleOrDefaultAsync(x => x.LabelId == whole.Id, token);
            if (whole.Id != line.LabelId && creator is null) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            return (whole, creator?.TransformationId);
        }
        if (positive.Select(x => x.LabelId).Distinct().Count() != positive.Length
            || positive.Select(x => new { x.OwnerKind, x.OwnerId, x.CustodianKind, x.CustodianId, x.LocationId, x.ProductId, x.Block }).Distinct().Count() != 1)
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        Guid? transformation = null;
        BaseUnitBalanceRow current;
        LabelRow currentLabel;
        if (positive.Length > 1)
        {
            var merged = StageBaseRepack(positive, labels, [total], InventoryLabelTransformationKind.Merge, binding, metadata, occurredAt);
            (currentLabel, current) = merged.Outputs[0]; transformation = merged.Id;
        }
        else { current = positive[0]; currentLabel = labels[current.LabelId]; }
        if (quantity < total)
        {
            var split = StageBaseRepack([current], new Dictionary<Guid, LabelRow> { [currentLabel.Id] = currentLabel },
                [quantity, total - quantity], InventoryLabelTransformationKind.Split, binding, metadata, occurredAt);
            (currentLabel, _) = split.Outputs[0]; transformation = split.Id;
        }
        else if (transformation is null && currentLabel.Id != line.LabelId)
        {
            var creator = await dbContext.LabelTransformationOutputs.AsNoTracking()
                .SingleOrDefaultAsync(x => x.LabelId == currentLabel.Id, token)
                ?? throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            transformation = creator.TransformationId;
        }
        return (currentLabel, transformation);
    }

    private (Guid Id, (LabelRow Label, BaseUnitBalanceRow Balance)[] Outputs) StageBaseRepack(BaseUnitBalanceRow[] positions,
        IReadOnlyDictionary<Guid, LabelRow> labels, decimal[] amounts, InventoryLabelTransformationKind kind,
        StockBaseUnitBindingV1 binding, InventoryCommandMetadata metadata, DateTimeOffset occurredAt)
    {
        var baseline = labels[positions[0].LabelId];
        var baselinePosition = positions[0];
        var inherited = InventoryLabelTransformation.InheritedProductionStatus(positions.Select(x => GenealogyLabel(labels[x.LabelId])));
        var sources = positions.Select(x => new InventoryLabelTransformationSource(GenealogyLabel(labels[x.LabelId]),
            StoredBalance(x, IdentityOnly(labels[x.LabelId])).Position, StockPhysicalQuantityV1.InBaseUnit(binding, x.BaseQuantity), labels[x.LabelId].Version)).ToArray();
        var outputs = amounts.Select(amount =>
        {
            var id = Guid.NewGuid();
            // A new physical barcode identity; no company counter, price, conversion or naming policy is inferred.
            var label = MaterialLabel.Restore(id, binding.CompanyId, id.ToString("N"), baseline.ProductId, baseline.LotId,
                baseline.ProductVersion!, JsonSerializer.Deserialize<string[]>(baseline.RequiredDocumentsJson, Json)!, baseline.HeatNumber, baseline.CoilNumber,
                [], [], baseUnitBinding: binding);
            if (inherited is { } status) label.MarkProductionStatus(status);
            return new InventoryLabelTransformationOutput(label, Position(binding.CompanyId, baselinePosition.OwnerKind, baselinePosition.OwnerId,
                baselinePosition.CustodianKind, baselinePosition.CustodianId, baselinePosition.LocationId, label, baselinePosition.Block),
                StockPhysicalQuantityV1.InBaseUnit(binding, amount));
        }).ToArray();
        var id = Guid.NewGuid();
        var transformation = new InventoryLabelTransformation(id, binding.CompanyId, kind, occurredAt, sources, outputs,
            "Gerçek ters transfer payı için fiziksel etiket ayrımı");
        var now = timeProvider.GetUtcNow();
        dbContext.LabelTransformations.Add(new() { Id = id, CompanyId = binding.CompanyId, Kind = (int)kind, OccurredAtUtc = occurredAt,
            Reason = transformation.Reason, PayloadHash = GenealogyPayloadHash(new { id, source = sources.Select(x => new { x.Label.Id, x.ExpectedVersion }),
                output = outputs.Select(x => new { x.Label.Id, x.PhysicalQuantity.Value }), unit = binding }),
            RecordedAtUtc = now, RecordedBy = metadata.ActorId, CorrelationId = metadata.CorrelationId });
        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i]; var label = labels[source.Label.Id];
            positions[i].BaseQuantity = 0m; label.Version = checked(label.Version + 1); label.UpdatedAtUtc = now;
            dbContext.LabelTransformationInputs.Add(new() { CompanyId = binding.CompanyId, TransformationId = id, Sequence = i + 1,
                LabelId = source.Label.Id, LabelVersion = source.ExpectedVersion, QuantityKind = 2, BaseQuantity = source.PhysicalQuantity.Value,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale });
        }
        var result = new List<(LabelRow, BaseUnitBalanceRow)>();
        for (var i = 0; i < outputs.Length; i++)
        {
            var output = outputs[i];
            var label = new LabelRow { Id = output.Label.Id, CompanyId = binding.CompanyId, Code = output.Label.Code,
                ProductId = baseline.ProductId, ProductVersion = baseline.ProductVersion, LotId = baseline.LotId,
                HeatNumber = baseline.HeatNumber, CoilNumber = baseline.CoilNumber, RequiredDocumentsJson = baseline.RequiredDocumentsJson,
                ProductionStatus = inherited is { } status ? (int)status : null, StockQuantityKind = 2, StockUnitId = binding.UnitId,
                StockUnitProfileId = binding.ProfileId, StockUnitProfileVersion = binding.ProfileVersion, StockQuantityScale = binding.Scale,
                Version = 1, CreatedAtUtc = now, UpdatedAtUtc = now };
            var balance = new BaseUnitBalanceRow { Id = Guid.NewGuid(), CompanyId = binding.CompanyId, LabelId = label.Id, ProductId = label.ProductId,
                OwnerKind = baselinePosition.OwnerKind, OwnerId = baselinePosition.OwnerId, CustodianKind = baselinePosition.CustodianKind,
                CustodianId = baselinePosition.CustodianId, LocationId = baselinePosition.LocationId, Block = baselinePosition.Block,
                BaseQuantity = output.PhysicalQuantity.Value, UnitId = binding.UnitId, UnitProfileId = binding.ProfileId,
                UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale };
            dbContext.Labels.Add(label); dbContext.PhysicalBalances.Add(balance);
            dbContext.LabelTransformationOutputs.Add(new() { CompanyId = binding.CompanyId, TransformationId = id, Sequence = i + 1,
                LabelId = label.Id, LabelVersion = 1, QuantityKind = 2, BaseQuantity = output.PhysicalQuantity.Value,
                UnitId = binding.UnitId, UnitProfileId = binding.ProfileId, UnitProfileVersion = binding.ProfileVersion, QuantityScale = binding.Scale });
            result.Add((label, balance));
        }
        Audit(metadata, binding.CompanyId, "Inventory.LabelTransformation", id, "inventory.label-transformation.recorded.v1", kind.ToString(), null, 1,
            "{}", JsonSerializer.Serialize(new { id, sources = sources.Select(x => x.Label.Id), outputs = outputs.Select(x => x.Label.Id) }, Json), transformation.Reason);
        return (id, result.ToArray());
    }

    private async Task<Guid[]> BaseDescendantsAsync(Guid root, StockBaseUnitBindingV1 binding, CancellationToken token)
    {
        var seen = new HashSet<Guid> { root }; var frontier = new[] { root };
        while (frontier.Length > 0)
        {
            var transformations = await dbContext.LabelTransformationInputs.AsNoTracking().Where(x => frontier.Contains(x.LabelId))
                .Select(x => x.TransformationId).Distinct().ToArrayAsync(token);
            var headers = await dbContext.LabelTransformations.AsNoTracking().Where(x => transformations.Contains(x.Id)).ToArrayAsync(token);
            var inputs = await dbContext.LabelTransformationInputs.AsNoTracking().Where(x => transformations.Contains(x.TransformationId)).ToArrayAsync(token);
            var outputs = await dbContext.LabelTransformationOutputs.AsNoTracking().Where(x => transformations.Contains(x.TransformationId)).ToArrayAsync(token);
            if (headers.Length != transformations.Length || inputs.Any(x => !seen.Contains(x.LabelId))
                || outputs.Any(x => seen.Contains(x.LabelId))
                || headers.Any(header => header.Kind == (int)InventoryLabelTransformationKind.Split
                    ? inputs.Count(x => x.TransformationId == header.Id) != 1 || outputs.Count(x => x.TransformationId == header.Id) < 2
                    : header.Kind != (int)InventoryLabelTransformationKind.Merge || inputs.Count(x => x.TransformationId == header.Id) < 2 || outputs.Count(x => x.TransformationId == header.Id) != 1)
                || inputs.Any(x => x.QuantityKind != 2 || x.StoredQuantityKg is not null || x.BaseQuantity is not > 0m
                    || x.UnitId != binding.UnitId || x.UnitProfileId != binding.ProfileId || x.UnitProfileVersion != binding.ProfileVersion || x.QuantityScale != binding.Scale)
                || outputs.Any(x => x.QuantityKind != 2 || x.StoredQuantityKg is not null || x.BaseQuantity is not > 0m
                    || x.UnitId != binding.UnitId || x.UnitProfileId != binding.ProfileId || x.UnitProfileVersion != binding.ProfileVersion || x.QuantityScale != binding.Scale)
                || transformations.Any(id => inputs.Where(x => x.TransformationId == id).Sum(x => x.BaseQuantity) != outputs.Where(x => x.TransformationId == id).Sum(x => x.BaseQuantity)))
                throw TransferError(503, InventoryTransferCodesV1.Unavailable);
            frontier = outputs.Select(x => x.LabelId).Where(seen.Add).ToArray();
        }
        return seen.ToArray();
    }

    private async Task<bool> BaseRepackVersionGapAsync(Guid label, long from, long through, StockBaseUnitBindingV1 binding, CancellationToken token)
    {
        if (through < from) return false;
        if (through == from) return true;
        var inputs = await dbContext.LabelTransformationInputs.AsNoTracking().Where(x => x.LabelId == label && x.LabelVersion >= from && x.LabelVersion < through).ToArrayAsync(token);
        return inputs.LongLength == through - from && inputs.Select(x => x.LabelVersion).Distinct().LongCount() == through - from
            && inputs.All(x => x.QuantityKind == 2 && x.StoredQuantityKg is null && x.BaseQuantity > 0m
                && x.UnitId == binding.UnitId && x.UnitProfileId == binding.ProfileId && x.UnitProfileVersion == binding.ProfileVersion && x.QuantityScale == binding.Scale);
    }

    private static InventoryTransferLineRow BasePhysicalLine(InventoryTransferLineRow source, Guid label, long version) => new()
    {
        CompanyId = source.CompanyId, TransferId = source.TransferId, LineId = source.LineId, Sequence = source.Sequence,
        QuantityKind = source.QuantityKind, LabelId = label, ExpectedLabelVersion = version, StoredPlannedKg = source.StoredPlannedKg,
        PlannedBaseQuantity = source.PlannedBaseQuantity, UnitId = source.UnitId, UnitProfileId = source.UnitProfileId,
        UnitProfileVersion = source.UnitProfileVersion, QuantityScale = source.QuantityScale
    };

    private async Task ValidateBasePhysicalDispatchAsync(InventoryTransferLineRow plan, InventoryTransferDispatchLineRow actual, CancellationToken token)
    {
        if (actual.PhysicalLabelId is not { } label || actual.PhysicalExpectedLabelVersion is not > 0 || actual.SplitTransformationId is not { } transformation)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var binding = BaseTransferBinding(plan);
        var descendants = await BaseDescendantsAsync(plan.LabelId, binding, token);
        var output = await dbContext.LabelTransformationOutputs.AsNoTracking().SingleOrDefaultAsync(x => x.TransformationId == transformation && x.LabelId == label, token);
        if (label == plan.LabelId || !descendants.Contains(label) || output is null || output.QuantityKind != 2 || output.StoredQuantityKg is not null
            || output.UnitId != binding.UnitId || output.UnitProfileId != binding.ProfileId || output.UnitProfileVersion != binding.ProfileVersion
            || output.QuantityScale != binding.Scale || output.BaseQuantity < actual.ActualBaseQuantity
            || output.LabelVersion > actual.PhysicalExpectedLabelVersion.Value)
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
    }

}
