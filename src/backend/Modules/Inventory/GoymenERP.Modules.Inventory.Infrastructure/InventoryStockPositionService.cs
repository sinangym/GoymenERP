using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Allocations;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;

namespace GoymenERP.Modules.Inventory.Infrastructure;

internal sealed record InventoryActiveAllocationRecord(
    string OwnerKind,
    Guid OwnerId,
    string CustodianKind,
    Guid CustodianId,
    Guid LocationId,
    string Block,
    decimal RemainingKg,
    Guid AllocationId = default,
    string? DemandKind = null,
    Guid? DemandId = null,
    Guid? DemandLineId = null,
    int? RemainingPieces = null);

internal sealed record InventoryStockPositionRecord(
    long Version,
    MaterialLabel Label,
    MaterialLot Lot,
    IReadOnlyList<StockBalance> Balances,
    IReadOnlyList<InventoryActiveAllocationRecord> ActiveAllocations,
    IReadOnlyList<int?>? BalancePieceCounts = null);

/// <summary>
/// YOL-D144 (KLN-D119): the piece side of one stock position, from the recorded piece counts only. <c>NotTracked</c>: no
/// balance of the label records pieces (a kg-only label). <c>Tracked</c>: every balance records pieces and every active
/// allocation holds pieces, so all four counts are known. <c>Incomplete</c>: the label tracks pieces only on some balances
/// (all counts unknown) or an active allocation holds no piece count (physical and blocked known, allocated and available
/// unknown). Nothing is converted from kilograms and nothing is guessed.
/// </summary>
internal sealed record InventoryStockPositionPieces(
    string State,
    int? PhysicalPieces,
    int? BlockedPieces,
    int? AllocatedPieces,
    int? AvailablePieces);

internal sealed record InventoryStockPositionWindow(
    IReadOnlyList<InventoryStockPositionRecord> Records,
    bool HasMore,
    InventoryStockPositionPosition? LastPosition = null);

internal sealed record InventoryStockPositionPosition(string LabelCode, Guid LabelId);

internal sealed record InventoryStockPositionReadQuery(
    string Q,
    int Limit,
    Guid? ProductId,
    Guid? LocationId,
    InventoryLabelClassificationV1? Classification,
    StockPartyKind? OwnerKind,
    Guid? OwnerId,
    Guid? ProductFamilyId,
    decimal? ThicknessMm,
    decimal? ThicknessMinMm,
    decimal? ThicknessMaxMm,
    decimal? WidthMm,
    decimal? WidthMinMm,
    decimal? WidthMaxMm,
    InventoryStockPositionPosition? After,
    decimal? LengthMm = null,
    decimal? LengthMinMm = null,
    decimal? LengthMaxMm = null);

internal interface IInventoryStockPositionCursorCodec
{
    bool IsAvailable { get; }
    string Protect(Guid companyId, string actorId, InventoryStockPositionReadQuery query,
        InventoryStockPositionPosition position);
    InventoryStockPositionPosition Unprotect(Guid companyId, string actorId,
        InventoryStockPositionReadQuery query, string cursor);
}

internal interface IInventoryStockPositionReader
{
    Task<InventoryStockPositionWindow> SearchAsync(
        Guid companyId,
        InventoryStockPositionReadQuery query,
        CancellationToken cancellationToken);
}

internal sealed class InventoryStockPositionService(
    ICompanyContext company,
    ICurrentUser user,
    IErpAuthorityRevalidationService authority,
    IInventoryStockPositionReader? reader,
    IInventoryStockPositionCursorCodec? cursors = null,
    IInventoryStockProductFilterV1? productFilter = null) : IInventoryStockPositionsV1
{
    private const int MaximumTypedFilterCandidateWindow = 1000;
    private const int TypedFilterCandidateBatchSize = 100;

    public async Task<InventoryStockPositionsV1> SearchAsync(
        InventoryStockPositionQueryV1 query,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(null, cancellationToken);
        var normalizedQ = query?.Q?.Trim();
        var normalizedOwnerKind = query?.OwnerKind?.Trim();
        if (query is null || query.Limit is < 1 or > 100 || normalizedQ?.Length > MaterialLabel.MaximumCodeLength
            || query.ProductId == Guid.Empty || query.LocationId == Guid.Empty || query.OwnerId == Guid.Empty
            || query.ProductFamilyId == Guid.Empty
            || (query.OwnerId.HasValue != !string.IsNullOrEmpty(normalizedOwnerKind))
            || query.Classification is { } classification && !Enum.IsDefined(classification)
            || !TryOwnerKind(normalizedOwnerKind, out var ownerKind)
            || !ValidTypedProductFilter(query))
        {
            throw Error(400, InventoryStockPositionCodesV1.InvalidQuery);
        }

        var source = reader ?? throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        var readQuery = new InventoryStockPositionReadQuery(
            normalizedQ ?? string.Empty,
            query.Limit,
            query.ProductId,
            query.LocationId,
            query.Classification,
            ownerKind,
            query.OwnerId,
            query.ProductFamilyId,
            query.ThicknessMm,
            query.ThicknessMinMm,
            query.ThicknessMaxMm,
            query.WidthMm,
            query.WidthMinMm,
            query.WidthMaxMm,
            null,
            query.LengthMm,
            query.LengthMinMm,
            query.LengthMaxMm);
        if (query.Cursor is not null)
        {
            if (string.IsNullOrWhiteSpace(query.Cursor))
            {
                throw Error(400, InventoryStockPositionCodesV1.InvalidQuery);
            }
            if (cursors is not { IsAvailable: true })
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }

            readQuery = readQuery with
            {
                After = cursors.Unprotect(scope.CompanyId, scope.ActorId, readQuery, query.Cursor),
            };
        }

        if (query.HasTypedProductFilter)
        {
            return await SearchTypedAsync(query, readQuery, source, scope, cancellationToken);
        }

        var window = await ReadWindowAsync(source, readQuery, scope, cancellationToken);
        string? nextCursor = null;
        if (window.HasMore)
        {
            if (window.LastPosition is null || cursors is not { IsAvailable: true })
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }

            nextCursor = cursors.Protect(scope.CompanyId, scope.ActorId, readQuery, window.LastPosition);
        }

        return new InventoryStockPositionsV1(
            [.. window.Records.Select(record => View(record, scope.CompanyId))],
            window.HasMore,
            nextCursor);
    }

    private async Task<InventoryStockPositionsV1> SearchTypedAsync(
        InventoryStockPositionQueryV1 query,
        InventoryStockPositionReadQuery readQuery,
        IInventoryStockPositionReader source,
        Scope scope,
        CancellationToken cancellationToken)
    {
        var filter = productFilter ?? throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        var matches = new List<InventoryStockPositionV1>(query.Limit);
        var scanned = 0;
        InventoryStockPositionPosition? lastProcessed = readQuery.After;
        var hasContinuation = false;
        var cursorBindingQuery = readQuery;
        var scanQuery = readQuery with { Limit = TypedFilterCandidateBatchSize };

        while (matches.Count < query.Limit && scanned < MaximumTypedFilterCandidateWindow)
        {
            var window = await ReadWindowAsync(source, scanQuery, scope, cancellationToken);
            if (window.Records.Count == 0)
            {
                if (window.HasMore) throw Error(503, InventoryStockPositionCodesV1.Unavailable);
                return new(matches, false);
            }

            var views = window.Records.Select(record => View(record, scope.CompanyId)).ToArray();
            var selections = views
                .Where(item => !string.IsNullOrWhiteSpace(item.ProductVersion))
                .Select(item => new InventoryStockProductSelectionV1(
                    item.LabelId, item.ProductId, item.ProductVersion!))
                .ToArray();
            var matched = selections.Length == 0
                ? new HashSet<Guid>()
                : await FencedAsync(
                    () => filter.MatchAsync(new(
                        scope.CompanyId,
                        scope.ActorId,
                        selections,
                        new(query.ProductFamilyId, query.ThicknessMm, query.ThicknessMinMm,
                            query.ThicknessMaxMm, query.WidthMm, query.WidthMinMm, query.WidthMaxMm,
                            query.LengthMm, query.LengthMinMm, query.LengthMaxMm)),
                        cancellationToken),
                    scope,
                    cancellationToken);
            if (matched.Any(labelId => labelId == Guid.Empty
                    || selections.All(selection => selection.LabelId != labelId)))
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }

            for (var index = 0; index < views.Length; index++)
            {
                var item = views[index];
                scanned++;
                lastProcessed = new(item.LabelCode, item.LabelId);
                if (matched.Contains(item.LabelId)) matches.Add(item);

                var unprocessedInWindow = index + 1 < views.Length;
                if (matches.Count == query.Limit || scanned == MaximumTypedFilterCandidateWindow)
                {
                    hasContinuation = unprocessedInWindow || window.HasMore;
                    break;
                }
            }

            if (matches.Count == query.Limit || scanned == MaximumTypedFilterCandidateWindow)
            {
                break;
            }
            if (!window.HasMore)
            {
                return new(matches, false);
            }
            if (window.LastPosition is null || window.LastPosition == scanQuery.After)
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }
            scanQuery = scanQuery with { After = window.LastPosition };
        }

        string? nextCursor = null;
        if (hasContinuation)
        {
            if (lastProcessed is null || cursors is not { IsAvailable: true })
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }
            nextCursor = cursors.Protect(scope.CompanyId, scope.ActorId, cursorBindingQuery, lastProcessed);
        }
        return new(matches, hasContinuation, nextCursor);
    }

    private Task<InventoryStockPositionWindow> ReadWindowAsync(
        IInventoryStockPositionReader source,
        InventoryStockPositionReadQuery query,
        Scope scope,
        CancellationToken cancellationToken) => FencedAsync(
            () => source.SearchAsync(scope.CompanyId, query, cancellationToken),
            scope,
            cancellationToken);

    internal static InventoryStockPositionV1 View(InventoryStockPositionRecord record, Guid companyId)
    {
        var label = record.Label;
        if (record.Version <= 0 || label.CompanyId != companyId || record.Lot.CompanyId != companyId
            || record.Lot.Id != label.LotId || record.Lot.ProductId != label.ProductId
            || record.Balances.Count == 0
            || record.Balances.Any(balance => balance.Position.CompanyId != companyId
                || balance.Position.LabelId != label.Id || balance.Position.ProductId != label.ProductId))
        {
            throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        }

        try
        {
            _ = StockLedger.FromStoredBalances(record.Balances);
        }
        catch (InventoryRuleException exception)
        {
            throw Error(503, InventoryStockPositionCodesV1.Unavailable, exception);
        }

        var nonZero = record.Balances.Where(balance => balance.Quantity.Value != 0m).ToArray();
        if (nonZero.Length == 0)
        {
            throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        }

        var place = nonZero[0].Position;
        var free = nonZero.Where(balance => balance.Position.Block == BlockState.Free)
            .Sum(balance => balance.Quantity.Value);
        var blocked = nonZero.Where(balance => balance.Position.Block == BlockState.Blocked)
            .Sum(balance => balance.Quantity.Value);

        foreach (var allocation in record.ActiveAllocations)
        {
            if (allocation.RemainingKg <= 0m
                || allocation.Block != nameof(BlockState.Free)
                || allocation.OwnerKind != place.Owner.Kind.ToString()
                || allocation.OwnerId != place.Owner.Id
                || allocation.CustodianKind != place.Custodian.Kind.ToString()
                || allocation.CustodianId != place.Custodian.Id
                || allocation.LocationId != place.LocationId)
            {
                throw Error(503, InventoryStockPositionCodesV1.Unavailable);
            }
        }

        var allocated = record.ActiveAllocations.Sum(allocation => allocation.RemainingKg);
        if (allocated > free)
        {
            throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        }

        return new InventoryStockPositionV1(
            companyId,
            label.Id,
            record.Version.ToString(CultureInfo.InvariantCulture),
            label.Code,
            label.ProductId,
            label.ProductVersion,
            label.Classification?.ToString(),
            new InventoryLotV1(record.Lot.Id, record.Lot.HeatNumber, record.Lot.CoilNumber),
            label.HeatNumber,
            label.CoilNumber,
            label.DocumentStatus.ToString(),
            place.Owner.Kind.ToString(),
            place.Owner.Id,
            place.Custodian.Kind.ToString(),
            place.Custodian.Id,
            place.LocationId,
            Kilograms.Of(free + blocked).ToString(),
            Kilograms.Of(free).ToString(),
            Kilograms.Of(blocked).ToString(),
            Kilograms.Of(allocated).ToString(),
            Kilograms.Of(free - allocated).ToString());
    }

    /// <summary>
    /// YOL-D144: the piece counts of the position <see cref="View"/> reports, from the same captured record. The free pieces
    /// no active allocation holds are the allocation create's own rule (<see cref="StockAllocation.UnreservedPieces"/>,
    /// KLN-D119); physical = free + blocked as for kilograms. A record without captured piece counts, or with a negative or
    /// misaligned count, is a broken capture (503), never a kg-only label.
    /// </summary>
    internal static InventoryStockPositionPieces Pieces(InventoryStockPositionRecord record)
    {
        if (record.BalancePieceCounts is not { } counts || counts.Count != record.Balances.Count
            || counts.Any(count => count < 0))
        {
            throw Error(503, InventoryStockPositionCodesV1.Unavailable);
        }

        var stocked = record.Balances.Select((balance, index) => (balance, pieces: counts[index]))
            .Where(item => item.balance.Quantity.Value != 0m).ToArray();
        if (stocked.All(item => item.pieces is null))
        {
            return new(InventoryReadyStockPieceStatesV1.NotTracked, null, null, null, null);
        }

        if (stocked.Any(item => item.pieces is null))
        {
            return new(InventoryReadyStockPieceStatesV1.Incomplete, null, null, null, null);
        }

        var free = PieceCount.Zero;
        var blocked = PieceCount.Zero;
        foreach (var (balance, pieces) in stocked)
        {
            if (balance.Position.Block == BlockState.Free) free += PieceCount.Of(pieces!.Value);
            else blocked += PieceCount.Of(pieces!.Value);
        }

        var physical = (free + blocked).Value;
        if (record.ActiveAllocations.Any(allocation => allocation.RemainingPieces is null))
        {
            return new(InventoryReadyStockPieceStatesV1.Incomplete, physical, blocked.Value, null, null);
        }

        var allocated = PieceCount.Zero;
        foreach (var allocation in record.ActiveAllocations)
        {
            allocated += PieceCount.Of(allocation.RemainingPieces!.Value);
        }

        return new(InventoryReadyStockPieceStatesV1.Tracked, physical, blocked.Value, allocated.Value,
            StockAllocation.UnreservedPieces(free, allocated).Value);
    }

    private async Task<T> FencedAsync<T>(Func<Task<T>> read, Scope scope, CancellationToken cancellationToken)
    {
        T result;
        try
        {
            result = await read();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            await RequireAsync(scope, cancellationToken);
            if (exception is InventoryStockPositionException)
            {
                throw;
            }

            throw Error(503, InventoryStockPositionCodesV1.Unavailable, exception);
        }

        await RequireAsync(scope, cancellationToken);
        return result;
    }

    private async Task<Scope> RequireAsync(Scope? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId))
        {
            throw Error(expected is null ? 401 : 403, expected is null
                ? InventoryStockPositionCodesV1.Unauthenticated
                : InventoryStockPositionCodesV1.Forbidden);
        }

        if (!company.IsResolved)
        {
            throw Error(403, InventoryStockPositionCodesV1.Forbidden);
        }

        var scope = new Scope(company.CompanyId, user.UserId);
        if (expected is not null && expected != scope)
        {
            throw Error(403, InventoryStockPositionCodesV1.Forbidden);
        }

        foreach (var permission in new[] { ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead })
        {
            RequireIdentity(scope);
            PermissionScope grant;
            try
            {
                grant = await authority.RevalidatePermissionScopeAsync(permission, scope.CompanyId, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                RequireIdentity(scope);
                throw Error(503, InventoryStockPositionCodesV1.Unavailable, exception);
            }

            cancellationToken.ThrowIfCancellationRequested();
            RequireIdentity(scope);
            if (!grant.IsGranted || !grant.IsCompanyWide)
            {
                throw Error(403, InventoryStockPositionCodesV1.Forbidden);
            }
        }

        return scope;
    }

    private void RequireIdentity(Scope scope)
    {
        if (!company.IsResolved || company.CompanyId != scope.CompanyId || scope.CompanyId == Guid.Empty
            || !user.IsAuthenticated || user.UserId != scope.ActorId || !user.CanAccessCompany(scope.CompanyId))
        {
            throw Error(403, InventoryStockPositionCodesV1.Forbidden);
        }
    }

    private static InventoryStockPositionException Error(int status, string code, Exception? exception = null) =>
        new(status, code, exception);

    private static bool TryOwnerKind(string? value, out StockPartyKind? kind)
    {
        kind = null;
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (!Enum.TryParse<StockPartyKind>(value, ignoreCase: false, out var parsed)
            || !Enum.IsDefined(parsed)
            || !string.Equals(value, parsed.ToString(), StringComparison.Ordinal))
        {
            return false;
        }

        kind = parsed;
        return true;
    }

    private static bool ValidTypedProductFilter(InventoryStockPositionQueryV1 query) =>
        ValidMeasure(query.ThicknessMm)
        && ValidMeasure(query.ThicknessMinMm)
        && ValidMeasure(query.ThicknessMaxMm)
        && ValidMeasure(query.WidthMm)
        && ValidMeasure(query.WidthMinMm)
        && ValidMeasure(query.WidthMaxMm)
        && ValidMeasure(query.LengthMm)
        && ValidMeasure(query.LengthMinMm)
        && ValidMeasure(query.LengthMaxMm)
        && !(query.LengthMm.HasValue && (query.LengthMinMm.HasValue || query.LengthMaxMm.HasValue))
        && (!query.LengthMinMm.HasValue || !query.LengthMaxMm.HasValue
            || query.LengthMinMm <= query.LengthMaxMm)
        && !(query.ThicknessMm.HasValue
            && (query.ThicknessMinMm.HasValue || query.ThicknessMaxMm.HasValue))
        && !(query.WidthMm.HasValue && (query.WidthMinMm.HasValue || query.WidthMaxMm.HasValue))
        && (!query.ThicknessMinMm.HasValue || !query.ThicknessMaxMm.HasValue
            || query.ThicknessMinMm <= query.ThicknessMaxMm)
        && (!query.WidthMinMm.HasValue || !query.WidthMaxMm.HasValue
            || query.WidthMinMm <= query.WidthMaxMm);

    private static bool ValidMeasure(decimal? value)
    {
        if (!value.HasValue) return true;
        if (value <= 0m) return false;
        var bits = decimal.GetBits(value.Value);
        var scale = (bits[3] >> 16) & 0x7F;
        return scale <= 3;
    }

    private sealed record Scope(Guid CompanyId, string ActorId);
}
