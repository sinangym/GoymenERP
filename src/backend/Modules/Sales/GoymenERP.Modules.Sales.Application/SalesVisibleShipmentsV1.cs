using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Application;

/// <summary>
/// AG-006: the shipped shares an actor may see, with a "there is more" of the same narrowed set. Logistics cuts its answer before Sales
/// can say whose the orders are; for an own-only actor a cut answer would both hide their later shares and tell that others exist.
/// So a cut answer is read again by the actor's own orders. A complete first answer needs no second read.
/// </summary>
internal static class SalesVisibleShipmentsV1
{
    /// <summary>Technical bound: the newest own orders one read covers; beyond it the answer says "there is more".</summary>
    internal const int MaximumOrders = 2000;

    public static async Task<SalesInvoiceableShipmentAnswerV1?> ReadAsync(ISalesInvoiceableShipmentReadPortV1 owner,
        ISalesDocumentVisibilityStoreV1? store, RecordVisibilityV1 visibility, Guid? companyAccountId, CancellationToken cancellationToken)
    {
        const int limit = SalesDispatchApiV1.MaximumCandidateShares;
        var first = await owner.ReadInvoiceableShipmentsAsync(new SalesInvoiceableShipmentQueryV1(companyAccountId, limit), cancellationToken);
        if (visibility.Kind == RecordVisibilityKindV1.All || first is not { Outcome: SalesDispatchReadOutcomeV1.Found, HasMore: true })
        {
            return first;
        }

        var orders = visibility.Kind == RecordVisibilityKindV1.Own
            ? await (store ?? throw new SalesDraftServiceException(503, "service_unavailable"))
                .ListVisibleOrderIdsAsync(visibility, MaximumOrders + 1, cancellationToken)
            : [];
        var hasMore = orders.Count > MaximumOrders;
        var shares = new List<SalesInvoiceableShipmentV1>();
        foreach (var batch in orders.Take(MaximumOrders).Chunk(SalesInvoiceableShipmentQueryV1.MaximumOrderIds))
        {
            var answer = await owner.ReadInvoiceableShipmentsAsync(
                new SalesInvoiceableShipmentQueryV1(companyAccountId, limit, batch), cancellationToken);
            if (answer is not { Outcome: SalesDispatchReadOutcomeV1.Found, Shares: not null } || answer.CompanyId != first.CompanyId
                || answer.InvoicedState != first.InvoicedState || answer.Shares.Any(share => share is null))
            {
                return answer is { Outcome: SalesDispatchReadOutcomeV1.Found } ? null : answer;
            }

            shares.AddRange(answer.Shares.Where(share => batch.Contains(share.SalesOrderId)));
            hasMore |= answer.HasMore;
        }

        // The owner's own order over the whole narrowed set, oldest approval first, cut once.
        shares = [.. shares.OrderBy(share => share.ApprovedAtUtc).ThenBy(share => share.DispatchNoteId).ThenBy(share => share.NoteLineNo)];
        return first with { Shares = [.. shares.Take(limit)], HasMore = hasMore || shares.Count > limit };
    }
}
