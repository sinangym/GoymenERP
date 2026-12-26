using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Inventory.Infrastructure;

/// <summary>One active allocation of a base-unit label as stored (its position, its unit binding and its remaining quantity).</summary>
internal sealed record InventoryBaseUnitActiveAllocationRecord(
    Guid AllocationId,
    string OwnerKind,
    Guid OwnerId,
    string CustodianKind,
    Guid CustodianId,
    Guid LocationId,
    string Block,
    Guid UnitId,
    Guid UnitProfileId,
    long UnitProfileVersion,
    int QuantityScale,
    decimal RemainingQuantity,
    string? DemandKind,
    Guid? DemandId,
    Guid? DemandLineId);

/// <summary>
/// One stocked base-unit label: the label detail's base-unit physical record (<see cref="InventoryLabelPhysicalRecordV2"/>, its
/// non-zero balances) and the label's active allocations, captured under one label version.
/// </summary>
internal sealed record InventoryBaseUnitStockRecord(
    InventoryLabelPhysicalRecordV2 Physical,
    IReadOnlyList<InventoryBaseUnitActiveAllocationRecord> ActiveAllocations);

internal sealed record InventoryBaseUnitStockWindow(
    IReadOnlyList<InventoryBaseUnitStockRecord> Records,
    bool HasMore,
    InventoryStockPositionPosition? LastPosition);

/// <summary>
/// A cheap company-wide observation of every label of the company: how many there are and the sum of their versions. Every stock
/// or allocation write bumps its label's version and versions never go down, so an unchanged fingerprint before and after a
/// windowed read proves no label changed in between.
/// </summary>
internal sealed record InventoryReadyStockFingerprint(long Labels, long VersionSum);

/// <summary>YOL-D144: the base-unit side of the ready-stock read and its cross-window consistency guard.</summary>
internal interface IInventoryReadyStockReader
{
    /// <summary>Stocked base-unit labels (a non-zero base-unit balance), label-code order, after <paramref name="after"/>.</summary>
    Task<InventoryBaseUnitStockWindow> SearchBaseUnitStockAsync(Guid companyId, InventoryStockPositionPosition? after, int limit,
        CancellationToken cancellationToken);

    Task<InventoryReadyStockFingerprint> ReadStockFingerprintAsync(Guid companyId, CancellationToken cancellationToken);
}

/// <summary>
/// YOL-D144: the ready-stock report read. Kilogram labels: it walks the SAME capture the stock-position
/// screen reads (<see cref="IInventoryStockPositionReader"/>, label-code order, labels with a non-zero balance only — KLN-D146)
/// and builds each row with the screen's own component rule (<see cref="InventoryStockPositionService.View"/>) and piece rule
/// (<see cref="InventoryStockPositionService.Pieces"/>), so its numbers equal the screen's. Base-unit labels (pieces, metres…):
/// it walks the stocked base-unit labels the same way and builds each row in the label's own unit with the label detail's
/// physical rule (<see cref="InventoryLabelDetailService.PhysicalView"/>) and the base-unit allocation writer's rule (active
/// allocations on the free position; available = free − allocated); the unit code is Settings' unit identity
/// (<see cref="ISettingsUnitIdentityCatalogV1"/>, no permission, company-independent). Nothing is converted between units.
/// No authority is measured here (the report centre measures the screen's two read permissions before and after); the context
/// company is checked before and after the reads. A company-wide label fingerprint is read before the first window and after the
/// last one: if any label changed in between, the answer is <c>Unavailable</c> (the user reruns) — windows are never stitched
/// across a write. A broken capture or any store failure is <c>Unavailable</c> (never a partial list); more labels than
/// <see cref="IInventoryReadyStockReportReadPortV1.MaximumLabels"/> is <c>TooManyLabels</c> (never cut).
/// </summary>
internal sealed class InventoryReadyStockReportReadPortV1(
    ICompanyContext company,
    IInventoryStockPositionReader? reader,
    IInventoryReadyStockReader? stock,
    ISettingsUnitIdentityCatalogV1? units) : IInventoryReadyStockReportReadPortV1
{
    /// <summary>Technical read window of one capture (not a business bound).</summary>
    internal const int WindowSize = 500;

    public async Task<InventoryReadyStockReportV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
        if (reader is null || stock is null) return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
        var labels = new List<InventoryReadyStockLabelV1>();
        var baseUnitLabels = new List<InventoryReadyStockBaseUnitLabelV1>();
        try
        {
            var before = await stock.ReadStockFingerprintAsync(companyId, cancellationToken);
            if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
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

            var baseRecords = new List<InventoryBaseUnitStockRecord>();
            after = null;
            while (true)
            {
                var window = await stock.SearchBaseUnitStockAsync(companyId, after, WindowSize, cancellationToken);
                if (!InContext(companyId)) return Answer(InventoryReadyStockReportOutcomeV1.Denied, companyId);
                foreach (var record in window.Records)
                {
                    if (labels.Count + baseRecords.Count == IInventoryReadyStockReportReadPortV1.MaximumLabels)
                        return Answer(InventoryReadyStockReportOutcomeV1.TooManyLabels, companyId);
                    baseRecords.Add(record);
                }

                if (!window.HasMore) break;
                if (window.Records.Count == 0 || window.LastPosition is null || window.LastPosition == after)
                    return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
                after = window.LastPosition;
            }

            var codes = new Dictionary<Guid, string>();
            foreach (var unitId in baseRecords.Select(record => record.Physical.Label.BaseUnitBinding?.UnitId ?? Guid.Empty).Distinct())
            {
                // The unit's code is Settings' identity; an unknown or kilogram identity is a broken binding, never a guess.
                var identity = units is null || unitId == Guid.Empty ? null : await units.ReadAsync(unitId, cancellationToken);
                if (identity is null || identity.UnitId != unitId || identity.IsKilogram || string.IsNullOrWhiteSpace(identity.Code))
                    return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
                codes[unitId] = identity.Code;
            }

            baseUnitLabels.AddRange(baseRecords.Select(record =>
                BaseUnitLabel(record, companyId, codes[record.Physical.Label.BaseUnitBinding!.UnitId])));

            // P3-1: one consistent picture across the windows — any label written meanwhile makes the whole answer unavailable.
            if (await stock.ReadStockFingerprintAsync(companyId, cancellationToken) != before)
                return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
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
        var ids = labels.Select(label => label.Position.LabelId).Concat(baseUnitLabels.Select(label => label.LabelId)).ToArray();
        if (ids.Distinct().Count() != ids.Length) return Answer(InventoryReadyStockReportOutcomeV1.Unavailable, companyId);
        // AG-038 (DEC-STK-001, URT-D22): own and third-party stock are totalled apart and never added together.
        var own = labels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.Own).ToArray();
        var thirdParty = labels.Where(label => label.Ownership != InventoryReadyStockOwnershipsV1.Own).ToArray();
        var ownBase = baseUnitLabels.Where(label => label.Ownership == InventoryReadyStockOwnershipsV1.Own).ToArray();
        var thirdPartyBase = baseUnitLabels.Where(label => label.Ownership != InventoryReadyStockOwnershipsV1.Own).ToArray();
        return new(InventoryReadyStockReportOutcomeV1.Found, companyId, labels, Totals(own), baseUnitLabels, BaseUnitTotals(ownBase),
            Totals(thirdParty), BaseUnitTotals(thirdPartyBase));
    }

    private bool InContext(Guid companyId) => company.IsResolved && company.CompanyId != Guid.Empty && company.CompanyId == companyId;

    private static InventoryReadyStockReportV1 Answer(InventoryReadyStockReportOutcomeV1 outcome, Guid companyId) =>
        new(outcome, companyId, [], null, [], [], null, []);

    private static InventoryStockPositionReadQuery Query(InventoryStockPositionPosition? after) =>
        new(string.Empty, WindowSize, null, null, null, null, null, null, null, null, null, null, null, null, after);

    internal static InventoryReadyStockLabelV1 Label(InventoryStockPositionRecord record, Guid companyId)
    {
        var position = InventoryStockPositionService.View(record, companyId);
        var pieces = InventoryStockPositionService.Pieces(record);
        var allocations = record.ActiveAllocations.Select(allocation =>
        {
            var (salesOrder, salesLine) = Demand(allocation.AllocationId, allocation.DemandKind, allocation.DemandId, allocation.DemandLineId);
            return new InventoryReadyStockAllocationV1(allocation.AllocationId, Kilograms.Of(allocation.RemainingKg).ToString(),
                allocation.RemainingPieces, allocation.DemandKind, salesOrder, salesLine);
        }).ToArray();
        return new(position, pieces.State, pieces.PhysicalPieces, pieces.BlockedPieces, pieces.AllocatedPieces, pieces.AvailablePieces,
            allocations, Ownership(position.OwnerKind, position.OwnerId, companyId));
    }

    /// <summary>
    /// AG-038 (DEC-STK-001): own stock is the context company's own goods only (<c>Company</c> kind and its own id); a customer,
    /// fason or emanet owner (<c>Counterparty</c>) or another group company is third-party (being in the group is no right to it).
    /// </summary>
    internal static string Ownership(string ownerKind, Guid ownerId, Guid companyId) =>
        ownerKind == nameof(StockPartyKind.Company) && ownerId == companyId
            ? InventoryReadyStockOwnershipsV1.Own
            : InventoryReadyStockOwnershipsV1.ThirdParty;

    /// <summary>
    /// One base-unit label in its own unit. Physical/free/blocked: the label detail's base-unit physical rule (one physical place,
    /// the label's own binding on every balance). Allocated: the active allocations, each on the label's free position with the
    /// label's own binding and a positive remaining quantity at the unit's scale — the allocation writer's rule
    /// (<c>UnreservedBaseAllocationQuantity</c>); available = free − allocated. Any other shape is a broken capture (503).
    /// </summary>
    internal static InventoryReadyStockBaseUnitLabelV1 BaseUnitLabel(InventoryBaseUnitStockRecord record, Guid companyId, string unitCode)
    {
        var physical = record.Physical;
        var label = physical.Label;
        var binding = label.BaseUnitBinding ?? throw Broken();
        var view = InventoryLabelDetailService.PhysicalView(physical, companyId, label.Id);
        var stocked = physical.Balances.Where(balance => balance.PhysicalQuantity.Value != 0m).ToArray();
        if (view.QuantityKind != "BaseUnit" || view.UnitId != binding.UnitId || stocked.Length == 0) throw Broken();
        var place = stocked[0].Position;
        var free = stocked.Where(balance => balance.Position.Block == BlockState.Free).Sum(balance => balance.PhysicalQuantity.Value);
        var blocked = stocked.Where(balance => balance.Position.Block == BlockState.Blocked).Sum(balance => balance.PhysicalQuantity.Value);
        var allocated = 0m;
        var allocations = new List<InventoryReadyStockBaseUnitAllocationV1>(record.ActiveAllocations.Count);
        foreach (var allocation in record.ActiveAllocations)
        {
            if (allocation.RemainingQuantity <= 0m || allocation.Block != nameof(BlockState.Free)
                || allocation.OwnerKind != place.Owner.Kind.ToString() || allocation.OwnerId != place.Owner.Id
                || allocation.CustodianKind != place.Custodian.Kind.ToString() || allocation.CustodianId != place.Custodian.Id
                || allocation.LocationId != place.LocationId || allocation.UnitId != binding.UnitId
                || allocation.UnitProfileId != binding.ProfileId || allocation.UnitProfileVersion != binding.ProfileVersion
                || allocation.QuantityScale != binding.Scale)
                throw Broken();
            _ = StockPhysicalQuantityV1.InBaseUnit(binding, allocation.RemainingQuantity);
            allocated = checked(allocated + allocation.RemainingQuantity);
            var (salesOrder, salesLine) = Demand(allocation.AllocationId, allocation.DemandKind, allocation.DemandId, allocation.DemandLineId);
            allocations.Add(new(allocation.AllocationId, Text(allocation.RemainingQuantity), allocation.DemandKind, salesOrder, salesLine));
        }

        if (allocated > free) throw Broken();
        return new(companyId, label.Id, physical.Version.ToString(CultureInfo.InvariantCulture), label.Code, label.ProductId, place.LocationId,
            binding.UnitId, unitCode, Text(free + blocked), Text(blocked), Text(allocated), Text(free - allocated), allocations,
            place.Owner.Kind.ToString(), place.Owner.Id, Ownership(place.Owner.Kind.ToString(), place.Owner.Id, companyId));
    }

    /// <summary>The sales order (and line) of a sales order line allocation; another demand keeps only its kind.</summary>
    private static (Guid? Order, Guid? Line) Demand(Guid allocationId, string? kind, Guid? demandId, Guid? demandLineId)
    {
        var sales = string.Equals(kind, InventoryAllocationDemandKindsV1.SalesOrderLine, StringComparison.Ordinal);
        if (allocationId == Guid.Empty || (kind is null) != (demandId is null) || demandId == Guid.Empty || demandLineId == Guid.Empty
            || (sales && (demandId is null || demandLineId is null)))
            throw Broken();
        return sales ? (demandId, demandLineId) : (null, null);
    }

    private static InventoryStockPositionException Broken() => new(503, InventoryStockPositionCodesV1.Unavailable);

    private static string Text(decimal quantity) => quantity.ToString("0.############################", CultureInfo.InvariantCulture);

    private static decimal Number(string text) => decimal.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);

    /// <summary>The four cards: plain sums of the listed rows' own components (kilograms over all, pieces over Tracked only).</summary>
    internal static InventoryReadyStockTotalsV1 Totals(IReadOnlyList<InventoryReadyStockLabelV1> labels)
    {
        var tracked = labels.Where(label => label.PieceState == InventoryReadyStockPieceStatesV1.Tracked).ToArray();
        return new(
            Kilograms.Of(labels.Sum(label => Number(label.Position.PhysicalKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Number(label.Position.BlockedPhysicalKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Number(label.Position.ActiveAllocationKg))).ToString(),
            Kilograms.Of(labels.Sum(label => Number(label.Position.AvailableKg))).ToString(),
            tracked.Length,
            labels.Count(label => label.PieceState == InventoryReadyStockPieceStatesV1.Incomplete),
            checked(tracked.Sum(label => label.PhysicalPieces!.Value)),
            checked(tracked.Sum(label => label.BlockedPieces!.Value)),
            checked(tracked.Sum(label => label.AllocatedPieces!.Value)),
            checked(tracked.Sum(label => label.AvailablePieces!.Value)));
    }

    /// <summary>The base-unit cards: per unit, plain sums of that unit's rows only (different units are never added).</summary>
    internal static IReadOnlyList<InventoryReadyStockBaseUnitTotalsV1> BaseUnitTotals(IReadOnlyList<InventoryReadyStockBaseUnitLabelV1> labels) =>
        labels.GroupBy(label => (label.UnitId, label.UnitCode))
            .OrderBy(unit => unit.Key.UnitCode, StringComparer.Ordinal).ThenBy(unit => unit.Key.UnitId)
            .Select(unit => new InventoryReadyStockBaseUnitTotalsV1(unit.Key.UnitId, unit.Key.UnitCode, unit.Count(),
                Text(unit.Sum(label => Number(label.Physical))), Text(unit.Sum(label => Number(label.Blocked))),
                Text(unit.Sum(label => Number(label.Allocated))), Text(unit.Sum(label => Number(label.Available)))))
            .ToArray();
}
