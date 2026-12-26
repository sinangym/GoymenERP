using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;

namespace GoymenERP.Modules.Sales.Application;

public sealed partial class SalesCustomerReturnService
{
    /// <summary>
    /// SAT-D554: an invoice for returned shipped goods is approved only up to what the warehouse has definitely accepted and
    /// no earlier approved or finalised return has used; otherwise the whole document waits. Runs inside the approval's own
    /// serializable transaction, so of two approvals at once only one gets the quantity. A return without a shipment link is
    /// the separate correction of goods that never left.
    /// </summary>
    private async Task RequireAcceptedQuantityAsync(Scope scope, Guid customerReturnId, Action<SalesCustomerReturn> decide,
        CancellationToken cancellationToken)
    {
        var target = await returns.FindCustomerReturnAsync(customerReturnId, cancellationToken);
        if (target is null || !target.IsShipmentLinked)
        {
            return;
        }

        // A stale version, a wrong state or a self-approval is refused and recorded by the save itself, not as a quantity.
        try
        {
            decide(Copy(target));
        }
        catch (Exception exception) when (exception is SalesRuleException or SalesVersionConflictException or ArgumentException)
        {
            return;
        }

        var accepted = acceptedReturns is null
            ? null
            : await acceptedReturns.ReadAsync(scope.CompanyId, [.. target.Lines.Select(line => line.ShipmentId).Distinct()],
                cancellationToken);
        if (accepted is null)
        {
            throw new SalesDraftServiceException(503, SalesAcceptedReturnProblemCodesV1.Unreadable);
        }

        var used = (await returns.ListApprovedCustomerReturnsAsync(target.Header.PartyId, cancellationToken))
            .Where(item => item.Id != target.Id && item.IsShipmentLinked)
            .SelectMany(item => item.Lines);
        var taken = used.Concat(target.Lines).GroupBy(line => (line.ShipmentId, line.ProductId, line.UnitId))
            .ToDictionary(group => group.Key, group => group.Sum(line => line.Quantity));
        foreach (var key in target.Lines.Select(line => (line.ShipmentId, line.ProductId, line.UnitId)).Distinct())
        {
            var goods = accepted.Where(item => item.ShipmentId == key.ShipmentId && item.ProductId == key.ProductId).ToArray();
            // Accepted in another unit than the invoice line: never converted or guessed, the document waits.
            if (goods.Any(item => item.UnitId != key.UnitId))
            {
                throw new SalesDraftServiceException(503, SalesAcceptedReturnProblemCodesV1.Unreadable);
            }

            var available = goods.Sum(item => item.Quantity);
            if (taken[key] > available)
            {
                throw new SalesDraftServiceException(409, SalesAcceptedReturnProblemCodesV1.Exceeded,
                    [new("lines", SalesAcceptedReturnProblemCodesV1.Exceeded)]);
            }
        }
    }
}
