using System.Globalization;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// H-8 / YOL-D143 (Sinan, Issue #1189 7873662869): the Sipariş 360 "Gerçekleşme / İrsaliye" tab's "hazır" and "açık kalan" per order
/// line — the same two figures as the report centre's "Sevkiyat raporu" (<see cref="ReadShipmentReportAsync"/> and the host's
/// shipment source), for one order, under the draft read (<c>sales.drafts.read</c>, the delivery-progress read's name and fence; the
/// order's source plan already shows the same allocation kilograms under it). Read-only in every module.
/// <list type="bullet">
/// <item><b>Açık kalan</b>: API-41's own per-order computation (<see cref="MeasureOrderAsync"/> over the order's own group keys,
/// the Logistics owner's batch read <see cref="ShipmentsAsync"/>, the SAT-D130 tolerance read once per business date) — the
/// remainder the open-order report and the shipment report answer for the line. A line API-41 leaves out of the report has
/// nothing open ("0"); a line it cannot measure carries its reason; an order outside the report's open scope has no figure.</item>
/// <item><b>Hazır</b>: the allocation owner's active physical allocation kilograms of the line
/// (<see cref="ISalesOrderAllocationReadPortV1"/>, validated and stated by <see cref="SalesOrderReadyAllocationV1"/> exactly as the
/// shipment report). An order the owner cannot answer in kilograms is Unreadable; an owner that is not composed, fails or answers
/// malformed (another company or order included) is Unavailable — never zero. The remainder stands either way.</item>
/// <item><b>Company</b>: the order is read under the tenant filter (another company's is 404) and the owners are asked only for it;
/// every owner read is fenced before and after (the draft read name, the same actor and company).</item>
/// </list>
/// </summary>
public sealed partial class SalesDraftService
{
    public async Task<SalesOrderDraftShipmentStatusResponse> GetDraftShipmentStatusAsync(Guid draftId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var permission = bindings.ReadPermission;
        var scope = await RequireAsync(permission, cancellationToken);
        if (draftId == Guid.Empty)
        {
            throw new SalesDraftServiceException(404, "not_found");
        }

        SalesOrderDraft? draft;
        try
        {
            draft = await GuardedAsync(scope, permission, () => store.FindDraftAsync(draftId, cancellationToken), cancellationToken);
        }
        catch (SalesDraftStoreException exception)
        {
            throw Store(exception);
        }

        if (draft is null)
        {
            // Another company's order is null under the tenant filter: 404, and no owner is asked.
            throw new SalesDraftServiceException(404, "not_found");
        }

        if (draft.CompanyId != scope.CompanyId)
        {
            // Defence in depth: a restored order of another company is never answered (nor any owner asked for it).
            throw new SalesDraftServiceException(503, "service_unavailable");
        }

        var remaining = await OpenRemaindersAsync(scope, permission, draft, cancellationToken);
        var (ready, readyAvailable) = await ReadyAllocationsAsync(scope, permission, draft, cancellationToken);
        return new SalesOrderDraftShipmentStatusResponse(draft.Version.ToString(CultureInfo.InvariantCulture),
            [.. draft.Lines.OrderBy(line => line.LineNo).Select(line =>
            {
                var (remainingState, open, reason) = remaining is null
                    ? (SalesDraftShipmentRemainingStatesV1.NotOpen, null, null)
                    : remaining[line.Id];
                var (readyState, kg, count) = readyAvailable
                    ? SalesOrderReadyAllocationV1.Line(ready, line.Id)
                    : (SalesOrderReadyAllocationV1.Unavailable, null, null);
                return new SalesDraftLineShipmentStatusV1(line.Id, line.LineNo, line.OrderUnit.UnitId, line.OrderUnit.UnitCode,
                    remainingState, open, reason, readyState, kg, count);
            })]);
    }

    /// <summary>
    /// API-41's own measurement of this one order: null when the order is outside the open-order report's scope (the store's
    /// open-status rule: the open state, and internally approved or once approved); else every current line's state — measured
    /// (with the remainder; "0" for a line API-41 leaves out of the report) or unmeasured (with the reason).
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, (string State, string? Remaining, string? Reason)>?> OpenRemaindersAsync(Scope scope,
        string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (draft.State != SalesDraftState.Draft
            || draft.ApprovalState != InternalApprovalState.Approved && draft.ArchivedRevisions.Count == 0)
        {
            return null;
        }

        // The order's own API-41 group keys (the measured revision's customer, each line's product and order unit): every current
        // line is in exactly one of them, as in the report's group scan.
        var (account, party, _) = BasisCustomer(draft);
        var measures = draft.Lines
            .Select(line => new SalesOpenOrderGroupKey(account, party, line.Product.ProductId, line.OrderUnit.UnitId))
            .Distinct()
            .Select(key => new GroupMeasure(new SalesOpenOrderGroupScope(key, 1)))
            .ToArray();
        var run = new OpenOrderRun(scope, permission, null, new SalesOpenOrderReportFilter(null, null, null));
        var answers = await ShipmentsAsync(run, [draft], cancellationToken);
        await MeasureOrderAsync(run, measures, draft, answers, cancellationToken);

        var result = draft.Lines.ToDictionary(line => line.Id,
            _ => (SalesDraftShipmentRemainingStatesV1.Measured, (string?)"0", (string?)null));
        foreach (var measure in measures)
        {
            foreach (var line in measure.Lines)
            {
                result[line.Line.Id] = (SalesDraftShipmentRemainingStatesV1.Measured, QuantityText(line.Remaining), null);
            }

            foreach (var line in measure.Unmeasured)
            {
                result[line.LineId] = (SalesDraftShipmentRemainingStatesV1.Unmeasured, null, line.Reason.ToString());
            }
        }

        return result;
    }

    /// <summary>
    /// The allocation owner's answer for this order under the draft read's fence: (lines, true) when read — a null line map is an
    /// order the owner cannot answer in kilograms (Unreadable); (null, false) when the owner is not composed, fails or answers
    /// malformed (Unavailable). Never an assumed zero.
    /// </summary>
    private async Task<(IReadOnlyDictionary<Guid, SalesOrderLineAllocationV1>? Lines, bool Available)> ReadyAllocationsAsync(Scope scope,
        string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (allocations is null)
        {
            return (null, false);
        }

        SalesOrderAllocationReadAnswerV1? answer;
        try
        {
            answer = await GuardedAsync(scope, permission, () => allocations.ReadOrderAllocationsAsync(draft.Id, cancellationToken),
                cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The owner cannot represent this order's allocations in kilograms (an active base-unit allocation): unknown, not zero.
            // The fence already ran again after the failed read (GuardedAsync).
            return (null, true);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return (null, false);
        }

        return SalesOrderReadyAllocationV1.Lines(answer, scope.CompanyId, draft.Id) is { } lines ? (lines, true) : (null, false);
    }
}
