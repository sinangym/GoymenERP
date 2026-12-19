using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// AG-110 Option 3: the Sales answer to <see cref="ISalesShipmentRequestHoldReadPortV1"/> over the Sales order store (tenant
/// filtered, read-only). The hold is the same reading the shipment request command uses
/// (<see cref="SalesShipmentRequestLine.HoldOf"/>), so Sales and Logistics never disagree on why a line waits. Any store problem is
/// answered as <see cref="SalesShipmentRequestHoldOutcomeV1.Unreadable"/> (fail-closed for the consumer), never thrown as "open".
/// </summary>
public sealed class SalesShipmentRequestHoldReadPort(ICompanyContext companyContext, ISalesOrderDraftStore orders)
    : ISalesShipmentRequestHoldReadPortV1
{
    public async Task<SalesShipmentRequestHoldAnswerV1> ReadOrderLineHoldsAsync(Guid orderId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || orderId == Guid.Empty)
        {
            return SalesShipmentRequestHoldAnswerV1.NotFound(companyContext.CompanyId, orderId);
        }

        var companyId = companyContext.CompanyId;
        try
        {
            var draft = await orders.FindDraftAsync(orderId, cancellationToken);
            if (draft is null)
            {
                return SalesShipmentRequestHoldAnswerV1.NotFound(companyId, orderId);
            }

            if (draft.CompanyId != companyId)
            {
                return SalesShipmentRequestHoldAnswerV1.Unreadable(companyId, orderId);
            }

            return new SalesShipmentRequestHoldAnswerV1(SalesShipmentRequestHoldOutcomeV1.Found, companyId, orderId,
                [.. draft.Lines.Select(line =>
                {
                    var hold = SalesShipmentRequestLine.HoldOf(draft, line);
                    return new SalesShipmentRequestLineHoldV1(line.Id, line.OrderUnit.UnitId, hold.ToString(),
                        hold == SalesShipmentRequestHold.None ? line.Quantity.Value : null);
                })]);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is SalesDraftStoreException or InvalidOperationException)
        {
            return SalesShipmentRequestHoldAnswerV1.Unreadable(companyId, orderId);
        }
    }
}
