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
/// <item><b>Hazır</b>: the allocation owner's active physical allocations of the line in their own unit
/// (<see cref="ISalesOrderAllocationReadPortV3"/>, validated, named by Settings and stated by <see cref="SalesOrderReadyAllocationV1"/>
/// exactly as the shipment report). S17 (Sinan, 20 Dec 2026, KARARLAR.md on claude/pano-kararlar-20261219 @ 3fa2db1f): "Hazır miktar
/// tahsisin kendi birimiyle gösterilir; adet, metre ve kg ayrı kalır, birimler toplanmaz." — one entry per unit, never converted,
/// never summed. An order the owner refuses, or whose unit Settings does not know, is Unreadable; an owner or unit catalogue that
/// is not composed, fails or answers malformed (another company or order included) is Unavailable — never zero. The remainder
/// stands either way.</item>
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
                var (readyState, quantities) = readyAvailable
                    ? SalesOrderReadyAllocationV1.Line(ready, line.Id)
                    : (SalesOrderReadyAllocationV1.Unavailable, null);
                return new SalesDraftLineShipmentStatusV1(line.Id, line.LineNo, line.OrderUnit.UnitId, line.OrderUnit.UnitCode,
                    remainingState, open, reason, readyState,
                    quantities?.Select(quantity => new SalesDraftLineReadyQuantityV1(quantity.UnitId, quantity.UnitCode, quantity.Quantity,
                        quantity.Count)).ToArray());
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
    /// The allocation owner's answer for this order under the draft read's fence, named by Settings: (lines, true) when read — a
    /// null line map is an order that cannot be stated per unit (the owner refuses it, or Settings does not know one of its units:
    /// Unreadable); (null, false) when the owner or the unit catalogue is not composed, fails or the owner answers malformed
    /// (Unavailable). Never an assumed zero.
    /// </summary>
    private async Task<(IReadOnlyDictionary<Guid, IReadOnlyList<SalesOrderReadyQuantityV1>>? Lines, bool Available)> ReadyAllocationsAsync(
        Scope scope, string? permission, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        if (readyAllocations is null || unitIdentities is null)
        {
            return (null, false);
        }

        SalesOrderAllocationReadAnswerV3? answer;
        try
        {
            answer = await GuardedAsync(scope, permission, () => readyAllocations.ReadOrderAllocationsAsync(draft.Id, cancellationToken),
                cancellationToken);
        }
        catch (InvalidOperationException)
        {
            // The owner cannot state this order's allocations per line and unit: unknown, not zero. The fence already ran again
            // after the failed read (GuardedAsync).
            return (null, true);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or SalesDraftServiceException))
        {
            return (null, false);
        }

        if (SalesOrderReadyAllocationV1.Validate(answer, scope.CompanyId, draft.Id) is not { } held)
        {
            return (null, false);
        }

        try
        {
            // The unit codes are Settings' (company-independent identities); an unknown unit leaves the order Unreadable.
            return (await SalesOrderReadyAllocationV1.NameAsync(held, unitIdentities, cancellationToken), true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return (null, false);
        }
    }
}
