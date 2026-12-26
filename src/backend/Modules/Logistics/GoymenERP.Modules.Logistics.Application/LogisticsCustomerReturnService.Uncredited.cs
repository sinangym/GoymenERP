using System.Globalization;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Modules.Logistics.Application;

public sealed partial class LogisticsCustomerReturnService
{
    private const int UncreditedPageSize = 200;

    public async Task<UncreditedReturnEntriesViewV1> ListUncreditedEntriesAsync(CancellationToken cancellationToken = default)
    {
        var scope = await scopes.RequireAsync(bindings.ReadPermission, cancellationToken);
        var found = await FaultFencedAsync(
            () => GuardedAsync(scope, bindings.ReadPermission,
                () => store.ListEnteredAsync(UncreditedPageSize + 1, cancellationToken), cancellationToken),
            () => scopes.RequireStillAsync(scope, bindings.ReadPermission, cancellationToken));
        if (found.Any(entry => entry.Return.CompanyId != scope.CompanyId))
            throw new LogisticsCustomerReturnServiceException(503, LogisticsCustomerReturnCodesV1.SourceInvalid);
        var page = found.Take(UncreditedPageSize).ToArray();
        // One sales question per shipment, product and unit: the entries of one key are credited together, so the question counts
        // every entered return of the shipment, also those beyond this page. Only accepted goods are ever credited (SAT-D554).
        var subcontract = page.Where(entry => entry.IsSubcontractDelivery).Select(entry => entry.Return.SourceShipmentId).ToHashSet();
        var products = page.GroupBy(entry => entry.Return.SourceShipmentId).ToDictionary(group => group.Key, group => group.First().ProductId);
        var entered = page.Length == 0
            ? []
            : (await GuardedAsync(scope, bindings.ReadPermission,
                () => store.ListByShipmentsAsync([.. products.Keys], cancellationToken), cancellationToken))
                .Where(item => item.CompanyId == scope.CompanyId && item.Status == CustomerReturnStatus.Approved).ToArray();
        var stock = entered.Length == 0 || returnedStock is null
            ? null
            : await GuardedAsync(scope, bindings.ReadPermission,
                () => returnedStock.ReadAsync(scope.CompanyId, entered, cancellationToken), cancellationToken);
        LogisticsSalesReturnCreditKeyV1 Key(CustomerReturn item) => new(item.SourceShipmentId, products[item.SourceShipmentId], item.UnitId);
        // A key with one return whose stock is unknown is not asked: its accepted total would be too small.
        var queries = stock is null
            ? []
            : entered.GroupBy(Key).Where(group => !subcontract.Contains(group.Key.ShipmentId) && group.All(item => stock.ContainsKey(item.Id)))
                .Select(group => new LogisticsSalesReturnCreditQueryV1(group.Key.ShipmentId, group.Key.ProductId, group.Key.UnitId,
                    group.Sum(item => stock[item.Id].Accepted)))
                .Where(query => query.AcceptedQuantity > 0m).ToArray();
        var asked = queries.Select(query => new LogisticsSalesReturnCreditKeyV1(query.ShipmentId, query.ProductId, query.UnitId)).ToHashSet();
        var credits = queries.Length == 0 || salesCredits is null
            ? null
            : await GuardedAsync(scope, bindings.ReadPermission,
                () => salesCredits.ReadAsync(scope.CompanyId, queries, cancellationToken), cancellationToken);

        // Null: nothing is waiting for a credit any more.
        string? Status(CustomerReturn item)
        {
            if (stock is null || !stock.TryGetValue(item.Id, out var goods)) return LogisticsSalesReturnCreditStatusesV1.Unknown;
            if (goods.Waiting > 0m) return LogisticsSalesReturnCreditStatusesV1.AwaitingInspection;
            if (goods.Accepted <= 0m)
                return goods.RemainingRejected > 0m ? LogisticsSalesReturnCreditStatusesV1.RejectedGoods : null;
            if (subcontract.Contains(item.SourceShipmentId)) return LogisticsSalesReturnCreditStatusesV1.SubcontractDelivery;
            if (credits is null || !asked.Contains(Key(item))) return LogisticsSalesReturnCreditStatusesV1.Unknown;
            return !credits.TryGetValue(Key(item), out var credit) ? LogisticsSalesReturnCreditStatusesV1.NoDocument
                : credit.Credited ? null : credit.Status;
        }

        var items = new List<UncreditedReturnEntryViewV1>(page.Length);
        foreach (var entry in page)
        {
            var item = entry.Return;
            if (Status(item) is not { } status) continue;
            items.Add(new(item.Id, entry.CustomerPartyId, entry.ProductId, item.SourceOrderId, item.SourceShipmentId,
                item.Quantity.Value.ToString(CultureInfo.InvariantCulture), item.Quantity.Unit.ToString(),
                item.DecidedAtUtc ?? item.RequestedAtUtc, status));
        }

        var waiting = await FaultFencedAsync(
            () => GuardedAsync(scope, bindings.ReadPermission,
                () => store.ListHeldAsync(UncreditedPageSize + 1, cancellationToken), cancellationToken),
            () => scopes.RequireStillAsync(scope, bindings.ReadPermission, cancellationToken));
        if (waiting.Any(entry => entry.Return.CompanyId != scope.CompanyId))
            throw new LogisticsCustomerReturnServiceException(503, LogisticsCustomerReturnCodesV1.SourceInvalid);
        var now = timeProvider.GetUtcNow();
        var held = waiting.Take(UncreditedPageSize).Select(entry =>
        {
            var item = entry.Return;
            return new HeldReturnEntryViewV1(item.Id, entry.CustomerPartyId, entry.ProductId, item.SourceOrderId, item.SourceShipmentId,
                item.Quantity.Value.ToString(CultureInfo.InvariantCulture), item.Quantity.Unit.ToString(), item.Status.ToString(),
                item.OccurredAtUtc, Math.Max(0, (now - item.OccurredAtUtc).Days), item.HeldLocation,
                item.Status == CustomerReturnStatus.Rejected ? item.DecisionNote : null, item.HeldResponsible);
        }).ToArray();

        return new(items, found.Count > UncreditedPageSize, held, waiting.Count > UncreditedPageSize);
    }
}
