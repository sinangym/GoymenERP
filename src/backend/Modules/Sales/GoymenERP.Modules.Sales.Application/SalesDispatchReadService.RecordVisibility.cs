using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006 (Q-14): a dispatch note belongs to whoever sees an order one of its lines ships, whoever issued it. Its issuer is Logistics'
/// own fact, is not in the port and opens nothing here.
/// </summary>
public sealed partial class SalesDispatchReadService
{
    /// <summary>Technical bound: how many pages without a visible note one request reads before it answers an empty page with a cursor.</summary>
    private const int MaximumSkippedPages = 20;

    /// <summary>AG-006: the "all sales records" name (see <see cref="SalesDraftServiceBindings.RecordsAllReadPermission"/>).</summary>
    internal string RecordsAllReadPermission { get; init; } = SalesDraftServiceBindings.ProposedRecordsAllRead;

    private async Task<SalesDispatchNotePageAnswerV1> ReadNotePageAsync(ReadScope scope, string? permission, SalesDispatchNotePageQueryV1 query,
        CancellationToken cancellationToken)
    {
        var owner = dispatchNotes ?? throw DispatchUnavailable();
        SalesDispatchNotePageAnswerV1? answer;
        try
        {
            answer = await owner.ListSalesDispatchNotesAsync(query,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw DispatchUnavailable();
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (answer is null)
        {
            throw DispatchUnavailable();
        }

        switch (answer.Outcome)
        {
            case SalesDispatchReadOutcomeV1.Found:
                break;
            case SalesDispatchReadOutcomeV1.InvalidCursor:
                throw new SalesDraftServiceException(400, SalesDraftProblemCodesV1.InvalidCursor);
            case SalesDispatchReadOutcomeV1.Denied:
                throw new SalesDraftServiceException(403, "forbidden");
            default:
                throw DispatchUnavailable();
        }

        if (answer.CompanyId != scope.CompanyId || answer.Notes is null || answer.Notes.Count > query.PageSize
            || answer.NextCursor is { Length: 0 }
            || answer.Notes.Any(note => note is null || note.Lines is null || note.Lines.Count == 0 || note.Lines.Any(line => line is null)))
        {
            throw DispatchUnavailable();
        }

        return answer;
    }

    private async Task<IReadOnlyList<SalesDispatchNoteV1>> VisibleNotesAsync(ReadScope scope, string? permission,
        IReadOnlyList<SalesDispatchNoteV1> notes, RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return notes;
        }

        var seen = await VisibleOrdersAsync(scope, permission, notes.SelectMany(note => note.Lines).Select(line => line.SalesOrderId),
            visibility, cancellationToken);
        return [.. notes.Where(note => note.Lines.Any(line => seen.Contains(line.SalesOrderId)))];
    }

    /// <summary>One note by its id: a hidden note is 404 like a missing one.</summary>
    private async Task RequireVisibleNoteAsync(ReadScope scope, string? permission, Guid dispatchNoteId, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityAsync(scope, cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return;
        }

        var owner = dispatchNotes ?? throw DispatchUnavailable();
        IReadOnlyList<Guid>? orderIds;
        try
        {
            orderIds = await owner.FindDispatchNoteOrdersAsync(dispatchNoteId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw DispatchUnavailable();
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        if (orderIds is null)
        {
            throw DispatchUnavailable();
        }

        if ((await VisibleOrdersAsync(scope, permission, orderIds, visibility, cancellationToken)).Count == 0)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }
    }

    private async Task<IReadOnlySet<Guid>> VisibleOrdersAsync(ReadScope scope, string? permission, IEnumerable<Guid> orderIds,
        RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        if (visibility.Kind == RecordVisibilityKindV1.All)
        {
            return orderIds.ToHashSet();
        }

        IReadOnlySet<Guid> seen;
        try
        {
            seen = await SalesDocumentVisibilityV1.AmongAsync(documentVisibility, visibility, [.. orderIds.Distinct()],
                (store, ids) => store.VisibleOrdersAsync(ids, visibility, cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await RequireStillAsync(scope, permission, cancellationToken);
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        await RequireStillAsync(scope, permission, cancellationToken);
        return seen;
    }

    private async Task<RecordVisibilityV1> RecordVisibilityAsync(ReadScope scope, CancellationToken cancellationToken)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.CompanyId, scope.ActorId,
            cancellationToken);
        return Matches(scope.CompanyId, scope.ActorId) ? visibility : throw new SalesDraftServiceException(403, "forbidden");
    }

    private async Task RequireSameVisibilityAsync(ReadScope scope, RecordVisibilityV1 expected, CancellationToken cancellationToken)
    {
        if (await RecordVisibilityAsync(scope, cancellationToken) != expected)
        {
            throw new SalesDraftServiceException(403, "forbidden");
        }
    }
}
