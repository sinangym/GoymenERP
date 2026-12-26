using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Costing;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence;

public sealed partial class InventoryStore
{
    /// <summary>What goods of ours cost when they left us; <see cref="Source"/> is null for goods merged there from several.</summary>
    /// <param name="Shares">URT-D129: later price differences that wait with the goods, each with the kilograms of its label in one kilogram of these.</param>
    internal sealed record OutsideCost(ExactCostRatio Unit, MovementCostStampRow? Source, IReadOnlyList<(OutsideInvoiceShareReader.Share Share, ExactCostRatio PerKg)> Shares)
    {
        internal ExactCostRatio UnitWithShares => Shares.Aggregate(Unit, (sum, item) => sum.Add(item.Share.PerKg.Multiply(item.PerKg)));
    }

    /// <summary>
    /// Goods of ours that somebody else keeps are in no average, but they stay ours: they come back with the cost they left with. A label
    /// split there has the cost of the one it came from, a merged one that of its parts by weight. Null, never a guess, when a part left
    /// without a cost or was made there.
    /// </summary>
    internal static async Task<OutsideCost?> OutsideCostAsync(InventoryDbContext dbContext, Guid labelId, Guid currency, CancellationToken token, int depth = 0)
    {
        if (depth > 50) return null;
        var left = await (from movement in dbContext.Movements.AsNoTracking()
            join line in dbContext.MovementLines.AsNoTracking() on movement.Id equals line.MovementId
            join stamp in dbContext.MovementCostStamps.AsNoTracking()
                on new { line.CompanyId, line.MovementId, line.LineNumber } equals new { stamp.CompanyId, stamp.MovementId, stamp.LineNumber }
            where movement.Kind == (int)StockMovementKind.TransferDispatch && line.LabelId == labelId && stamp.CurrencyId == currency
                && line.CustodianKind == (int)StockPartyKind.Company && line.CustodianId == line.CompanyId
            orderby stamp.RecordedAtUtc descending
            select stamp).FirstOrDefaultAsync(token);
        if (left is not null)
        {
            if (left.Status != (int)InventoryMovementCostStampStatusV1.Known) return null;
            // A difference that came before the goods left again is in the average they left at.
            return new(StampUnit(left), left, await SharesOfAsync(left.RecordedAtUtc));
        }

        var parts = await (from output in dbContext.LabelTransformationOutputs.AsNoTracking()
            join repacking in dbContext.LabelTransformations.AsNoTracking() on output.TransformationId equals repacking.Id
            join input in dbContext.LabelTransformationInputs.AsNoTracking() on output.TransformationId equals input.TransformationId
            where output.LabelId == labelId
            orderby input.LabelId
            select new { repacking.Kind, input.LabelId, input.StoredQuantityKg }).ToListAsync(token);
        if (parts.Count == 0 || parts.Any(part => part.Kind == (int)InventoryLabelTransformationKind.Manufacturing || part.StoredQuantityKg is not > 0m)) return null;
        var (kilograms, value) = (0m, ExactCostRatio.Of(0m));
        OutsideCost? cost = null;
        var shares = new List<(OutsideInvoiceShareReader.Share, ExactCostRatio)>();
        foreach (var part in parts)
        {
            if ((cost = await OutsideCostAsync(dbContext, part.LabelId, currency, token, depth + 1)) is null) return null;
            kilograms += part.StoredQuantityKg!.Value;
            value = value.Add(cost.Unit.Multiply(part.StoredQuantityKg.Value));
            shares.AddRange(cost.Shares.Select(item => (item.Share, item.PerKg.Multiply(part.StoredQuantityKg.Value))));
        }

        return new(value.Divide(kilograms), parts.Count == 1 ? cost!.Source : null,
            [.. shares.Select(item => (item.Item1, item.Item2.Divide(kilograms))), .. await SharesOfAsync(null)]);

        async Task<IReadOnlyList<(OutsideInvoiceShareReader.Share, ExactCostRatio)>> SharesOfAsync(DateTimeOffset? after) =>
            currency != SettingsCurrencyIdentitiesV1.TurkishLira ? []
            : [.. (await OutsideInvoiceShareReader.ReadAsync(dbContext, labelId, after, token)).Select(share => (share, ExactCostRatio.Of(1m)))];
    }

    /// <summary>
    /// The cost per kilogram these goods have now that they come back, are lost or are processed: what they left with and their part of the
    /// price differences that came meanwhile. That part is taken once; goods found there on top of what was sent take nothing more.
    /// </summary>
    private ExactCostRatio TakeOutsideCost(OutsideCost cost, Guid movementId, int lineNumber, decimal kilograms)
    {
        var value = cost.Unit.Multiply(kilograms);
        foreach (var shares in cost.Shares.GroupBy(item => item.Share.Row.SourceEventId + "/" + item.Share.Row.LabelId))
        {
            var share = shares.First().Share;
            var part = shares.Aggregate(ExactCostRatio.Of(0m), (sum, item) => sum.Add(item.Share.PerKg.Multiply(item.PerKg).Multiply(kilograms)));
            if (part.CompareTo(share.Open) * share.PerKg.Sign > 0) part = share.Open;
            if (part.Sign == 0) continue;
            dbContext.OutsideInvoiceShareTakes.Add(new OutsideInvoiceShareTakeRow
            {
                CompanyId = share.Row.CompanyId, SourceEventId = share.Row.SourceEventId, LabelId = share.Row.LabelId, MovementId = movementId,
                LineNumber = lineNumber, AmountRatioJson = OutsideInvoiceShareReader.Write(part),
            });
            value = value.Add(part);
        }

        return value.Divide(kilograms);
    }

    /// <summary>The returned goods joined an average in this version of it: cancelling the invoice later has to know.</summary>
    private void KeepReturnedShares(Guid movementId, int lineNumber, long poolVersion)
    {
        foreach (var take in dbContext.OutsideInvoiceShareTakes.Local.Where(row => row.MovementId == movementId && row.LineNumber == lineNumber))
            take.PoolVersion = poolVersion;
    }

    /// <summary>A processing there that is taken back returns its material, and with it what the material had taken.</summary>
    private async Task GiveBackOutsideCostAsync(Guid issueMovementId, Guid movementId, int lineNumber, CancellationToken token) =>
        dbContext.OutsideInvoiceShareTakes.AddRange((await dbContext.OutsideInvoiceShareTakes.AsNoTracking().Where(row => row.MovementId == issueMovementId)
            .ToListAsync(token)).Select(row => new OutsideInvoiceShareTakeRow
            {
                CompanyId = row.CompanyId, SourceEventId = row.SourceEventId, LabelId = row.LabelId, MovementId = movementId, LineNumber = lineNumber,
                AmountRatioJson = OutsideInvoiceShareReader.Write(OutsideInvoiceShareReader.Read(row.AmountRatioJson).Multiply(-1m)),
            }));
}
