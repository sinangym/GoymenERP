using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>
/// AG-006 (Q-14, ROL-D60): the one gate every Logistics read and command shares. An instruction, and everything made from it (load,
/// dispatch note, weighing, plan excess, return), is seen by who prepared it and by whoever sees an order on it; the Sales and
/// Purchasing owners answer the order half. "All" is a name of Logistics's own, so a warehouse role never needs a Sales permission.
/// Seeing is reading only: it confers no command. An actor who sees all is never asked further; an own-only actor without the
/// composed owners is unavailable, never shown; a hidden record is a missing one.
/// </summary>
public sealed class LogisticsRecordVisibilityV1(IErpAuthorityRevalidationService? authority, ILogisticsRecordOwnerReadV1? owners = null,
    ISalesDocumentVisibilityStoreV1? salesOrders = null, IPurchasingDocumentVisibilityStoreV1? purchaseOrders = null)
{
    /// <summary>Proposed, not catalogued: until it is, nothing is narrowed. It is catalogued together with the Sales and Purchasing names.</summary>
    public const string ProposedRecordsAllRead = "logistics.records.all.read";

    private const int MaximumPagesPerRead = 20;
    private const int IdBatch = 500;

    internal string RecordsAllReadPermission { get; init; } = ProposedRecordsAllRead;

    /// <summary>The bound "all" name, for a reader that measures somebody else than the caller (the approval follow-up).</summary>
    public string AllRecordsName => RecordsAllReadPermission;

    public Task<RecordVisibilityV1> MeasureAsync(Guid companyId, string actorId, CancellationToken token)
    {
        if (authority is not null) return RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, companyId, actorId, token);
        return ErpPermissions.IsKnown(RecordsAllReadPermission) ? throw Unavailable() : Task.FromResult(RecordVisibilityV1.NotActivated);
    }

    public async Task<bool> SeesInstructionAsync(Guid companyId, string actorId, Guid instructionId, CancellationToken token)
    {
        var visibility = await MeasureAsync(companyId, actorId, token);
        return SeesAll(visibility) || (await VisibleInstructionsAsync(visibility, [instructionId], token)).Contains(instructionId);
    }

    public Task<bool> SeesDispatchNoteAsync(Guid companyId, string actorId, Guid dispatchNoteId, CancellationToken token) =>
        SeesThroughAsync(companyId, actorId, owner => owner.InstructionOfDispatchNoteAsync(dispatchNoteId, token), token);

    public Task<bool> SeesPlanExcessAsync(Guid companyId, string actorId, Guid exceptionId, CancellationToken token) =>
        SeesThroughAsync(companyId, actorId, owner => owner.InstructionOfPlanExcessAsync(exceptionId, token), token);

    public Task<bool> SeesWeighingDifferenceAsync(Guid companyId, string actorId, Guid recordId, CancellationToken token) =>
        SeesThroughAsync(companyId, actorId, owner => owner.InstructionOfWeighingDifferenceAsync(recordId, token), token);

    public async Task<bool> SeesSalesOrdersAsync(Guid companyId, string actorId, IReadOnlyCollection<Guid> orderIds, CancellationToken token)
    {
        var visibility = await MeasureAsync(companyId, actorId, token);
        if (SeesAll(visibility)) return true;
        var seen = await VisibleSalesOrdersAsync(visibility, orderIds, token);
        return orderIds.All(seen.Contains);
    }

    public static bool SeesAll(RecordVisibilityV1 visibility) => visibility.Kind == RecordVisibilityKindV1.All;

    /// <summary>The asked instructions the actor prepared or sees through an order on them. Not for a visibility that sees all.</summary>
    public async Task<IReadOnlySet<Guid>> VisibleInstructionsAsync(RecordVisibilityV1 visibility, IReadOnlyCollection<Guid> ids,
        CancellationToken token)
    {
        if (visibility.Kind != RecordVisibilityKindV1.Own || ids.Count == 0) return new HashSet<Guid>();
        var owner = owners ?? throw Unavailable();
        var found = new Dictionary<Guid, LogisticsRecordOwnerV1>();
        foreach (var batch in ids.Distinct().Chunk(IdBatch))
            foreach (var (id, value) in await ReadAsync(() => owner.InstructionOwnersAsync(batch, token))) found[id] = value;
        var seen = found.Where(pair => visibility.Sees(pair.Value.CreatedBy)).Select(pair => pair.Key).ToHashSet();
        var orders = await VisibleSalesOrdersAsync(visibility,
            [.. found.Where(pair => !seen.Contains(pair.Key)).SelectMany(pair => pair.Value.SalesOrderIds)], token);
        seen.UnionWith(found.Where(pair => pair.Value.SalesOrderIds.Any(orders.Contains)).Select(pair => pair.Key));
        return seen;
    }

    public Task<IReadOnlySet<Guid>> VisibleSalesOrdersAsync(RecordVisibilityV1 visibility, IReadOnlyCollection<Guid> ids,
        CancellationToken token) => VisibleOrdersAsync(visibility, ids, salesOrders is { } port
            ? batch => port.VisibleOrdersAsync(batch, visibility, token) : null);

    public Task<IReadOnlySet<Guid>> VisiblePurchaseOrdersAsync(RecordVisibilityV1 visibility, IReadOnlyCollection<Guid> ids,
        CancellationToken token) => VisibleOrdersAsync(visibility, ids, purchaseOrders is { } port
            ? batch => port.VisibleOrdersAsync(batch, visibility, token) : null);

    /// <summary>
    /// One page of a list whose order half another module owns: hidden rows are left out and the next source pages fill the page, never
    /// asking for more than still fits, so no row is skipped or repeated. After <see cref="MaximumPagesPerRead"/> source pages the
    /// answer may be short; its cursor goes on. A scope that changed meanwhile releases nothing (403).
    /// </summary>
    public async Task<(IReadOnlyList<T> Items, string? NextCursor)> ReadPageAsync<T>(Guid companyId, string actorId, int pageSize, string? cursor,
        Func<int, string?, Task<(IReadOnlyList<T> Items, string? NextCursor)>> read, Func<T, Guid> key,
        Func<RecordVisibilityV1, IReadOnlyCollection<Guid>, CancellationToken, Task<IReadOnlySet<Guid>>> visible, CancellationToken token)
    {
        var visibility = await MeasureAsync(companyId, actorId, token);
        IReadOnlyList<T> items;
        string? next;
        if (SeesAll(visibility))
        {
            (items, next) = await read(pageSize, cursor);
        }
        else
        {
            var kept = new List<T>(pageSize);
            next = cursor;
            for (var page = 0; page < MaximumPagesPerRead; page++)
            {
                (var rows, next) = await read(pageSize - kept.Count, next);
                var seen = await visible(visibility, [.. rows.Select(key).Distinct()], token);
                kept.AddRange(rows.Where(row => seen.Contains(key(row))));
                if (next is null || kept.Count >= pageSize) break;
            }

            items = kept;
        }

        return await MeasureAsync(companyId, actorId, token) == visibility
            ? (items, next)
            : throw new LogisticsInstructionServiceException(403, "forbidden");
    }

    private async Task<bool> SeesThroughAsync(Guid companyId, string actorId, Func<ILogisticsRecordOwnerReadV1, Task<Guid?>> instructionOf,
        CancellationToken token)
    {
        var visibility = await MeasureAsync(companyId, actorId, token);
        if (SeesAll(visibility)) return true;
        if (visibility.Kind != RecordVisibilityKindV1.Own) return false;
        var owner = owners ?? throw Unavailable();
        return await ReadAsync(() => instructionOf(owner)) is { } id && (await VisibleInstructionsAsync(visibility, [id], token)).Contains(id);
    }

    private static async Task<IReadOnlySet<Guid>> VisibleOrdersAsync(RecordVisibilityV1 visibility, IReadOnlyCollection<Guid> ids,
        Func<IReadOnlyCollection<Guid>, Task<IReadOnlySet<Guid>>>? port)
    {
        var seen = new HashSet<Guid>();
        if (visibility.Kind != RecordVisibilityKindV1.Own || ids.Count == 0) return seen;
        if (port is null) throw Unavailable();
        foreach (var batch in ids.Distinct().Chunk(IdBatch)) seen.UnionWith(await ReadAsync(() => port(batch)));
        return seen;
    }

    private static async Task<T> ReadAsync<T>(Func<Task<T>> read)
    {
        try { return await read(); }
        catch (Exception exception) when (exception is not (OperationCanceledException or LogisticsInstructionServiceException))
        { throw Unavailable(); }
    }

    private static LogisticsInstructionServiceException Unavailable() => new(503, "service_unavailable");
}
