using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>YOL-D144: the count of base-unit stocked labels (outside the kilogram stock-position read).</summary>
internal interface IInventoryBaseUnitStockLabelCounter
{
    Task<int> CountBaseUnitStockLabelsAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>
/// YOL-D144 (Sinan, S-18 / E-23): the ready-stock report read. It walks the SAME capture the stock-position screen reads
/// (<see cref="IInventoryStockPositionReader"/>, label-code order, labels with a non-zero balance only — KLN-D146) and builds
/// each row with the screen's own component rule (<see cref="InventoryStockPositionService.View"/>) and piece rule
/// (<see cref="InventoryStockPositionService.Pieces"/>), so its numbers equal the screen's. No authority is measured here (the
/// report centre measures the screen's two read permissions before and after); the context company is checked before and
/// after the reads. A broken capture or any store failure is <c>Unavailable</c> (never a partial list); more labels than
/// <see cref="IInventoryReadyStockReportReadPortV1.MaximumLabels"/> is <c>TooManyLabels</c> (never cut).
/// </summary>
internal sealed class InventoryReadyStockReportReadPortV1(
    ICompanyContext company,
    IInventoryStockPositionReader? reader,
    IInventoryBaseUnitStockLabelCounter? baseUnits) : IInventoryReadyStockReportReadPortV1
{
    /// <summary>Technical read window of one capture (not a business bound).</summary>
    internal const int WindowSize = 500;

    public async Task<InventoryReadyStockReportV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
        if (reader is null || baseUnits is null) return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
        var labels = new List<InventoryReadyStockLabelV1>();
        int baseUnitLabels;
        try
        {
            InventoryStockPositionPosition? after = null;
            while (true)
            {
                var window = await reader.SearchAsync(companyId, Query(after), cancellationToken);
                if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
                foreach (var record in window.Records)
                {
                    if (labels.Count == IInventoryReadyStockReportReadPortV1.MaximumLabels)
                        return Answer(InventoryReadyStockReportOutcomeV1.TooManyLabels, companyId);
                    labels.Add(Label(record, companyId));
                }

                if (!window.HasMore) break;
                if (window.Records.Count == 0 || window.LastPosition is null || window.LastPosition == after)
                    return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
                after = window.LastPosition;
            }

            baseUnitLabels = await baseUnits.CountBaseUnitStockLabelsAsync(companyId, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // A store failure, a read conflict between captures or a broken stored invariant: never a partial list.
            return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
        }

        if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
        if (baseUnitLabels < 0 || labels.Select(label => label.Position.LabelId).Distinct().Count() != labels.Count)
            return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
        return new(InventoryReadyStockReportOutcomeV1.Found, companyId, labels, Totals(labels), baseUnitLabels);
    }

    private bool InContext(Guid companyId) => company.IsResolved && company.CompanyId != Guid.Empty && company.CompanyId == companyId;

    private static InventoryReadyStockReportV1 Answer(InventoryReadyStockReportOutcomeV1 outcome, Guid companyId) =>
        new(outcome, companyId, [], null, 0);

    private static InventoryStockPositionReadQuery Query(InventoryStockPositionPosition? after) =>
        new(string.Empty, WindowSize, null, null, null, null, null, null, null, null, null, null, null, null, after);

    internal static InventoryReadyStockLabelV1 Label(InventoryStockPositionRecord record, Guid companyId)
    {
        var position = InventoryStockPositionService.View(record, companyId);
        var pieces = InventoryStockPositionService.Pieces(record);
        var allocations = record.ActiveAllocations.Select(allocation =>
        {
            var sales = string.Equals(allocation.DemandKind, InventoryAllocationDemandKindsV1.SalesOrderLine, StringComparison.Ordinal);
            if (allocation.AllocationId == Guid.Empty
                || (allocation.DemandKind is null) != (allocation.DemandId is null)
                || allocation.DemandId == Guid.Empty || allocation.DemandLineId == Guid.Empty
                || (sales && (allocation.DemandId is null || allocation.DemandLineId is null)))
            {
                throw new InventoryStockPositionException(503, InventoryStockPositionCodesV1.Unavailable);
            }

            return new InventoryReadyStockAllocationV1(allocation.AllocationId, Kilograms.Of(allocation.RemainingKg).ToString(),
                allocation.RemainingPieces, allocation.DemandKind, sales ? allocation.DemandId : null, sales ? allocation.DemandLineId : null);
        }).ToArray();
        return new(position, pieces.State, pieces.PhysicalPieces, pieces.BlockedPieces, pieces.AllocatedPieces, pieces.AvailablePieces,
            allocations);
    }

    /// <summary>The four cards: plain sums of the listed rows' own components (kilograms over all, pieces over Tracked only).</summary>
    internal static InventoryReadyStockTotalsV1 Totals(IReadOnlyList<InventoryReadyStockLabelV1> labels)
    {
        static decimal Kg(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var tracked = labels.Where(label => label.PieceState == InventoryReadyStockPieceStatesV1.Tracked).ToArray();
        return new(
            Kilograms.Of(labels.Sum(label => Kg(label.Position.PhysicalKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Kg(label.Position.BlockedPhysicalKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Kg(label.Position.ActiveAllocationKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Kg(label.Position.AvailableKg))).ToString(),
            tracked.Length,
            labels.Count(label => label.PieceState == InventoryReadyStockPieceStatesV1.Incomplete),
            checked(tracked.Sum(label => label.PhysicalPieces!.Value)),
            checked(tracked.Sum(label => label.BlockedPieces!.Value)),
            checked(tracked.Sum(label => label.AllocatedPieces!.Value)),
            checked(tracked.Sum(label => label.AvailablePieces!.Value)));
    }
}
