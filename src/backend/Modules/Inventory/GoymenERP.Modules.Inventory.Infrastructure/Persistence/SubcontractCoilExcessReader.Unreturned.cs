using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>ALS-D167: what of a subcontract order is still outside, found from the goods themselves and not from the figures of the order.</summary>
public sealed partial class SubcontractCoilExcessReader
{
    private const int MaximumLabels = 5000;

    public async Task<UnreturnedSubcontractMaterialAnswerV1> ReadUnreturnedAsync(Guid companyId, Guid serviceOrderId, CancellationToken cancellationToken = default)
    {
        if (companyId == Guid.Empty || serviceOrderId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) return Unavailable();
        try
        {
            if (await ReadUnreturnedCoreAsync(serviceOrderId, cancellationToken) is not { } items) return Unavailable();
            return new(items.Count == 0 ? UnreturnedSubcontractMaterialOutcomeV1.None : UnreturnedSubcontractMaterialOutcomeV1.Found, serviceOrderId, items);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable();
        }

        UnreturnedSubcontractMaterialAnswerV1 Unavailable() => new(UnreturnedSubcontractMaterialOutcomeV1.Unavailable, serviceOrderId, null);
    }

    private async Task<IReadOnlyList<UnreturnedSubcontractMaterialV1>?> ReadUnreturnedCoreAsync(Guid orderId, CancellationToken token)
    {
        // The labels that left on the order and everything split, merged or made from them.
        var family = (await Departures().Where(row => row.OrderId == orderId).Select(row => row.LabelId).Distinct().ToListAsync(token)).ToHashSet();
        var edges = new List<Edge>();
        for (var added = family.ToArray(); added.Length > 0;)
        {
            if (family.Count > MaximumLabels) return null;
            var found = new List<Edge>();
            foreach (var batch in added.Chunk(1000))
                found.AddRange(await (from input in context.LabelTransformationInputs.AsNoTracking()
                    where batch.Contains(input.LabelId)
                    join output in context.LabelTransformationOutputs.AsNoTracking() on input.TransformationId equals output.TransformationId
                    join header in context.LabelTransformations.AsNoTracking() on input.TransformationId equals header.Id
                    select new Edge(header.Id, header.Kind, header.RecordedAtUtc, input.LabelId, output.LabelId)).ToListAsync(token));
            edges.AddRange(found);
            added = [.. found.Select(edge => edge.OutputId).Distinct().Where(family.Add)];
        }

        var labels = family.ToArray();
        var transformations = edges.Select(edge => edge.TransformationId).Distinct().ToArray();
        var departures = new List<Departure>();
        var held = new List<Held>();
        foreach (var batch in labels.Chunk(1000))
        {
            departures.AddRange(await Departures().Where(row => batch.Contains(row.LabelId)).ToListAsync(token));
            held.AddRange(await HeldAsync(batch, token));
        }

        var shared = new HashSet<Guid>();
        foreach (var batch in transformations.Chunk(1000))
            shared.UnionWith(await context.LabelTransformationInputs.AsNoTracking().Where(input => batch.Contains(input.TransformationId)
                && !labels.Contains(input.LabelId)).Select(input => input.TransformationId).Distinct().ToListAsync(token));

        var items = new List<UnreturnedSubcontractMaterialV1>();
        foreach (var goods in held)
        {
            var origin = OriginOf(goods.LabelId, DateTimeOffset.MaxValue, []);
            if (origin.Transfers.Count == 0) continue;
            items.Add(new(goods.PartyId, goods.TransferId ?? origin.Transfers.OrderByDescending(row => row.RecordedAtUtc).First().TransferId, goods.Place,
                goods.LabelId, goods.LabelCode, goods.ProductId, goods.QuantityKg is { } kilograms ? Kilograms.Of(kilograms).ToString() : null,
                ((StockPartyKind)goods.OwnerKind).ToString(), goods.OwnerId,
                edges.Any(edge => edge.OutputId == goods.LabelId && edge.Kind == (int)InventoryLabelTransformationKind.Manufacturing), origin.IsShared));
        }

        return [.. items.OrderBy(item => item.TransferId).ThenBy(item => item.LabelCode, StringComparer.Ordinal).ThenBy(item => item.LabelId)];

        // The last time the label left us before that moment decides; a label that never left on its own is where its sources are from.
        Origin OriginOf(Guid labelId, DateTimeOffset before, HashSet<Guid> visited)
        {
            if (!visited.Add(labelId)) return new([], false);
            if (departures.Where(row => row.LabelId == labelId && row.RecordedAtUtc <= before).MaxBy(row => row.RecordedAtUtc) is { } last)
                return last.OrderId == orderId ? new([last], false) : new([], true);
            var sources = edges.Where(edge => edge.OutputId == labelId).ToArray();
            var origins = sources.Select(edge => OriginOf(edge.InputId, edge.RecordedAtUtc, visited)).ToArray();
            return new([.. origins.SelectMany(origin => origin.Transfers)],
                origins.Any(origin => origin.IsShared) || sources.Any(edge => shared.Contains(edge.TransformationId)));
        }
    }

    /// <summary>Every label that left one of our places for an outside party and was not called back.</summary>
    private IQueryable<Departure> Departures() =>
        from dispatch in context.TransferDispatches.AsNoTracking()
        where !context.TransferDispatchCancellations.Any(row => row.TransferId == dispatch.TransferId)
        join transfer in context.Transfers.AsNoTracking() on dispatch.TransferId equals transfer.Id
        where transfer.SourceCustodianKind == (int)StockPartyKind.Company && transfer.DestinationCustodianKind == (int)StockPartyKind.Counterparty
        join line in context.TransferLines.AsNoTracking() on transfer.Id equals line.TransferId
        join left in context.TransferDispatchLines.AsNoTracking() on new { line.TransferId, line.LineId } equals new { left.TransferId, left.LineId }
        select new Departure
        {
            TransferId = dispatch.TransferId, OrderId = dispatch.SubcontractOrderId, LabelId = left.PhysicalLabelId ?? line.LabelId,
            RecordedAtUtc = dispatch.RecordedAtUtc,
        };

    private async Task<IReadOnlyList<Held>> HeldAsync(Guid[] labels, CancellationToken token)
    {
        var there = await (from balance in context.Balances.AsNoTracking()
            where labels.Contains(balance.LabelId) && balance.CustodianKind == (int)StockPartyKind.Counterparty && balance.QuantityKg > 0m
            join label in context.Labels.AsNoTracking() on balance.LabelId equals label.Id
            select new { balance.LabelId, label.Code, label.ProductId, balance.CustodianId, balance.OwnerKind, balance.OwnerId, QuantityKg = (decimal?)balance.QuantityKg }).ToListAsync(token);
        there.AddRange(await (from balance in context.Set<BaseUnitBalanceRow>().AsNoTracking()
            where labels.Contains(balance.LabelId) && balance.CustodianKind == (int)StockPartyKind.Counterparty && balance.BaseQuantity > 0m
            join label in context.Labels.AsNoTracking() on balance.LabelId equals label.Id
            select new { balance.LabelId, label.Code, label.ProductId, balance.CustodianId, balance.OwnerKind, balance.OwnerId, QuantityKg = (decimal?)null }).ToListAsync(token));
        var moving = await (from bucket in context.TransferBuckets.AsNoTracking()
            where labels.Contains(bucket.LabelId)
                && !context.TransferDispatchCancellations.Any(row => row.TransferId == bucket.TransferId)
                && !context.TransferAcceptances.Any(row => row.TransferId == bucket.TransferId && row.LineId == bucket.LineId)
            join transfer in context.Transfers.AsNoTracking() on bucket.TransferId equals transfer.Id
            where transfer.SourceCustodianKind == (int)StockPartyKind.Counterparty || transfer.DestinationCustodianKind == (int)StockPartyKind.Counterparty
            join label in context.Labels.AsNoTracking() on bucket.LabelId equals label.Id
            select new
            {
                bucket.LabelId, label.Code, label.ProductId, bucket.OwnerKind, bucket.OwnerId, bucket.StoredQuantityKg, bucket.TransferId,
                transfer.SourceCustodianKind, transfer.SourceCustodianId, transfer.DestinationCustodianKind, transfer.DestinationCustodianId,
            }).ToListAsync(token);
        return [.. there.GroupBy(row => (row.LabelId, row.Code, row.ProductId, row.CustodianId, row.OwnerKind, row.OwnerId)).Select(group =>
                new Held(group.Key.LabelId, group.Key.Code, group.Key.ProductId, group.Key.CustodianId, group.Key.OwnerKind, group.Key.OwnerId,
                    group.All(row => row.QuantityKg is not null) ? group.Sum(row => row.QuantityKg) : null, null, UnreturnedSubcontractMaterialPlaceV1.AtSubcontractor)),
            .. moving.GroupBy(row => (row.LabelId, row.Code, row.ProductId, row.OwnerKind, row.OwnerId, row.TransferId)).Select(group =>
            {
                var row = group.First();
                var back = row.DestinationCustodianKind == (int)StockPartyKind.Company;
                return new Held(row.LabelId, row.Code, row.ProductId, back ? row.SourceCustodianId : row.DestinationCustodianId, row.OwnerKind, row.OwnerId,
                    group.All(item => item.StoredQuantityKg is not null) ? group.Sum(item => item.StoredQuantityKg) : null, row.TransferId,
                    back ? UnreturnedSubcontractMaterialPlaceV1.OnTheWayBack : UnreturnedSubcontractMaterialPlaceV1.OnTheWayOut);
            })];
    }

    private sealed record Edge(Guid TransformationId, int Kind, DateTimeOffset RecordedAtUtc, Guid InputId, Guid OutputId);

    private sealed record Origin(IReadOnlyList<Departure> Transfers, bool IsShared);

    private sealed record Held(Guid LabelId, string LabelCode, Guid ProductId, Guid PartyId, int OwnerKind, Guid OwnerId, decimal? QuantityKg,
        Guid? TransferId, UnreturnedSubcontractMaterialPlaceV1 Place);

    private sealed class Departure
    {
        public Guid TransferId { get; init; }
        public Guid? OrderId { get; init; }
        public Guid LabelId { get; init; }
        public DateTimeOffset RecordedAtUtc { get; init; }
    }
}
