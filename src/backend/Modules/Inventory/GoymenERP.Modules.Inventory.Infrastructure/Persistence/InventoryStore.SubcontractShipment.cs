using System.Globalization;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

/// <summary>K04-3: the kilograms of a shipment to a subcontractor against its order; the rule is <see cref="SubcontractShipmentExcess"/>.</summary>
public sealed partial class InventoryStore : IInventorySubcontractShipmentReadPortV1
{
    public async Task<InventorySubcontractShipmentV1?> ReadSubcontractShipmentAsync(Guid transferId, Guid subcontractOrderId,
        IReadOnlyCollection<InventorySubcontractOrderMaterialV1> materials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(materials);
        RequireResolvedCompany();
        var transfer = await dbContext.Transfers.AsNoTracking().SingleOrDefaultAsync(row => row.Id == transferId, cancellationToken);
        if (transfer is null) return null;
        if (transfer.QuantityKind != 1 || transfer.Status != (int)InventoryTransferStatus.Planned)
            throw TransferError(409, InventoryTransferCodesV1.TransferStateConflict);
        var labelIds = await dbContext.TransferLines.AsNoTracking().Where(line => line.TransferId == transferId)
            .Select(line => line.LabelId).ToArrayAsync(cancellationToken);
        var balances = await dbContext.Balances.AsNoTracking().Where(balance => labelIds.Contains(balance.LabelId) && balance.QuantityKg > 0m)
            .Select(balance => new { balance.LabelId, balance.QuantityKg, balance.PieceCount }).ToArrayAsync(cancellationToken);
        if (balances.Select(balance => balance.LabelId).Distinct().Count() != labelIds.Length)
            throw TransferError(409, InventoryTransferCodesV1.SourcePositionConflict);
        var pieces = await ShipmentPiecesAsync([.. balances.GroupBy(balance => balance.LabelId).Select(group =>
            (group.Key, group.Sum(balance => balance.QuantityKg), group.Any(balance => balance.PieceCount is not null)))], cancellationToken);
        var products = await EvaluateSubcontractShipmentAsync(subcontractOrderId, materials, pieces, cancellationToken);
        return new(transferId, transfer.Version.ToString(CultureInfo.InvariantCulture), subcontractOrderId, OutcomeOf(products), KgText(products.Sum(row => row.ExcessKg)),
            [.. products.Select(row => new InventorySubcontractShipmentProductV1(row.ProductId, KgText(row.OrderedKg), KgText(row.PreviouslySentKg),
                KgText(row.RemainingKg), KgText(row.SendingKg), KgText(row.ExcessKg)))],
            [.. pieces.OrderBy(piece => piece.LabelId).Select(piece => new InventorySubcontractShipmentLabelV1(piece.LabelId, piece.ProductId,
                KgText(piece.Kilograms), piece.CoilNumber, piece.IsWholeCoil))]);
    }

    /// <summary>Runs under the company's stock lock, so two shipments of one order cannot both count the same remaining kilograms.</summary>
    private async Task RequireSubcontractQuantityAsync(InventoryTransferRow transfer, DispatchInventoryTransferV1 request,
        InventoryTransferOutsideDispatchV1? outside, StockMovement movement, InventoryCommandMetadata metadata, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (request.SubcontractOrderId is not { } orderId)
        {
            if (request.WholeCoilExcess is not null) throw TransferError(400, InventoryTransferCodesV1.ValidationFailed);
            return;
        }

        if (outside is not { Purpose: InventoryTransferDestinationPurposeV1.Subcontractor, OrderMaterials: { } materials })
            throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        var pieces = await ShipmentPiecesAsync([.. movement.Lines.GroupBy(line => line.Position.LabelId).Select(group =>
            (group.Key, group.Sum(line => line.Quantity.Value), group.Any(line => line.Pieces is not null)))], cancellationToken);
        var products = await EvaluateSubcontractShipmentAsync(orderId, materials, pieces, cancellationToken);
        var outcome = OutcomeOf(products);
        if (outcome == InventorySubcontractShipmentOutcomesV1.OrderRevisionRequired)
            throw TransferError(422, InventoryTransferSubcontractCodesV1.ExcessNotAllowed);
        var statement = request.WholeCoilExcess;
        if (outcome == InventorySubcontractShipmentOutcomesV1.WithinOrder)
        {
            // The user approved an excess that is not there any more: what they saw has changed.
            if (statement is not null) throw TransferError(409, InventoryTransferSubcontractCodesV1.ExcessChanged);
            return;
        }

        var reason = statement?.Reason?.Trim();
        if (statement is not { UnavoidableCoilDifference: true, ExcessCanBeKeptApart: true } || string.IsNullOrEmpty(reason)
            || reason.Length > InventoryWholeCoilExcessV1.MaximumReasonLength || reason.Any(char.IsControl))
            throw TransferError(422, InventoryTransferSubcontractCodesV1.ExcessStatementRequired);
        if (!string.Equals(statement.ExcessKg, KgText(products.Sum(row => row.ExcessKg)), StringComparison.Ordinal))
            throw TransferError(409, InventoryTransferSubcontractCodesV1.ExcessChanged);

        foreach (var product in products.Where(row => row.ExcessKg > 0m))
            foreach (var piece in pieces.Where(piece => piece.ProductId == product.ProductId))
                dbContext.TransferCoilExcesses.Add(new InventoryTransferCoilExcessRow
                {
                    CompanyId = transfer.CompanyId, TransferId = transfer.Id, LabelId = piece.LabelId, ProductId = piece.ProductId,
                    SubcontractOrderId = orderId, CoilNumber = piece.CoilNumber!, CoilKg = piece.Kilograms, OrderedKg = product.OrderedKg,
                    PreviouslySentKg = product.PreviouslySentKg, SendingKg = product.SendingKg, ExcessKg = product.ExcessKg, Reason = reason,
                    RecordedAtUtc = now, RecordedBy = metadata.ActorId.Trim(), CorrelationId = metadata.CorrelationId.Trim(),
                });
    }

    private async Task<IReadOnlyList<SubcontractProductShipment>> EvaluateSubcontractShipmentAsync(Guid orderId,
        IReadOnlyCollection<InventorySubcontractOrderMaterialV1> materials, IReadOnlyCollection<SubcontractShipmentPiece> pieces,
        CancellationToken cancellationToken)
    {
        // Everything that left on the order counts, goods that came back too; only a cancelled dispatch never left.
        var sent = await (from dispatch in dbContext.TransferDispatches.AsNoTracking()
                          where dispatch.SubcontractOrderId == orderId
                              && !dbContext.TransferDispatchCancellations.Any(row => row.TransferId == dispatch.TransferId)
                          join line in dbContext.TransferDispatchLines.AsNoTracking() on dispatch.TransferId equals line.TransferId
                          join planned in dbContext.TransferLines.AsNoTracking() on new { line.TransferId, line.LineId } equals new { planned.TransferId, planned.LineId }
                          join label in dbContext.Labels.AsNoTracking() on planned.LabelId equals label.Id
                          select new { label.ProductId, line.StoredActualKg }).ToArrayAsync(cancellationToken);
        if (sent.Any(row => row.StoredActualKg is null)) throw TransferError(503, InventoryTransferCodesV1.Unavailable);
        try
        {
            return SubcontractShipmentExcess.Evaluate([.. materials.Select(row => new SubcontractProductKilograms(row.ProductId, row.QuantityKg))],
                [.. sent.Select(row => new SubcontractProductKilograms(row.ProductId, row.StoredActualKg!.Value))], pieces);
        }
        catch (InventoryRuleException exception)
        {
            throw TransferError(503, InventoryTransferCodesV1.Unavailable, exception);
        }
    }

    private async Task<SubcontractShipmentPiece[]> ShipmentPiecesAsync(IReadOnlyCollection<(Guid LabelId, decimal Kilograms, bool CountsPieces)> stock,
        CancellationToken cancellationToken)
    {
        var ids = stock.Select(row => row.LabelId).ToArray();
        var labels = await dbContext.Labels.AsNoTracking().Where(label => ids.Contains(label.Id))
            .Select(label => new { label.Id, label.ProductId, label.CoilNumber }).ToDictionaryAsync(label => label.Id, cancellationToken);
        return [.. stock.Select(row => labels.TryGetValue(row.LabelId, out var label)
            ? new SubcontractShipmentPiece(row.LabelId, label.ProductId, row.Kilograms, label.CoilNumber, row.CountsPieces)
            : throw TransferError(404, InventoryTransferCodesV1.LabelNotFound))];
    }

    private static string OutcomeOf(IReadOnlyCollection<SubcontractProductShipment> products) =>
        products.All(row => row.ExcessKg == 0m) ? InventorySubcontractShipmentOutcomesV1.WithinOrder
            : products.All(row => row.ExcessKg == 0m || row.IsUnavoidable) ? InventorySubcontractShipmentOutcomesV1.UnavoidableCoilDifference
            : InventorySubcontractShipmentOutcomesV1.OrderRevisionRequired;

    private static string KgText(decimal kilograms) => Kilograms.Of(kilograms).ToString();
}
