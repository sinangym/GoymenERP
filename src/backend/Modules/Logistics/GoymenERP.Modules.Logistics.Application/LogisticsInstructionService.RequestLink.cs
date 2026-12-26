using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Logistics.Application;

/// <summary>
/// S29 recorded request–shipment link. Each new instruction line is either opened for one Sales shipment
/// request of the same company, order and order line, or explicitly declared an independent shipment; when the order line has an
/// open request and the line names neither, the command is refused (409 <c>order_line_state</c>,
/// <c>lines[i].salesShipmentRequestId</c> = <c>shipment_request_required</c>) — never a silent guess. A request of another company,
/// order, order line or unit is <c>shipment_request_mismatch</c>. A request is open while its quantity is above what Logistics
/// already shipped on lines linked to it (the consumer subtracts what IT shipped, the port's contract).
/// <para>
/// Without the Sales port (not composed) no request can be verified: a named request is 503 <c>sales_provider_unavailable</c>,
/// an independent declaration or an unmarked line is accepted (nothing to choose from). A failing port is 503; a malformed answer is
/// 503 <c>reference_provider_invalid</c>.
/// </para>
/// </summary>
public sealed partial class LogisticsInstructionService
{
    public const string ShipmentRequestRequiredCode = "shipment_request_required";
    public const string ShipmentRequestMismatchCode = "shipment_request_mismatch";

    private async Task<LoadingRequestLink[]> ResolveRequestLinksAsync(Scope scope, CreateLoadingInstructionRequest request,
        CancellationToken cancellationToken)
    {
        var links = new LoadingRequestLink[request.Lines.Count];
        if (shipmentRequests is null)
        {
            for (var index = 0; index < links.Length; index++)
            {
                var line = request.Lines[index];
                links[index] = line.SalesShipmentRequestId is not null
                    ? throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.SalesProviderUnavailable)
                    : line.IndependentShipment == true ? LoadingRequestLink.Independent : LoadingRequestLink.None;
            }

            return links;
        }

        var items = await ReadRequestsAsync(scope, [.. request.Lines.Select(line => line.SourceOrderId).Distinct()], cancellationToken);
        var shipped = items.Count == 0 ? null
            : await store.ReadRequestLinkedShippedAsync([.. items.Select(item => item.RequestId).Distinct()], cancellationToken);
        bool IsOpen(SalesShipmentRequestPortItemV1 item) => OpenOf(item, shipped) > 0m;

        for (var index = 0; index < links.Length; index++)
        {
            var line = request.Lines[index];
            var field = $"lines[{index}].salesShipmentRequestId";
            if (line.SalesShipmentRequestId is { } requestId)
            {
                var item = items.FirstOrDefault(candidate => candidate.RequestId == requestId);
                if (item is null || item.OrderId != line.SourceOrderId || item.OrderLineId != line.SourceOrderLineId
                    || item.UnitId != line.UnitId)
                {
                    throw new LogisticsInstructionServiceException(409, LogisticsProblemCodesV1.OrderLineState,
                        [new(field, ShipmentRequestMismatchCode)]);
                }

                links[index] = LoadingRequestLink.ToRequest(requestId);
            }
            else if (line.IndependentShipment == true)
            {
                links[index] = LoadingRequestLink.Independent;
            }
            else if (items.Any(item => item.OrderId == line.SourceOrderId && item.OrderLineId == line.SourceOrderLineId && IsOpen(item)))
            {
                throw new LogisticsInstructionServiceException(409, LogisticsProblemCodesV1.OrderLineState,
                    [new(field, ShipmentRequestRequiredCode)]);
            }
            else
            {
                links[index] = LoadingRequestLink.None;
            }
        }

        return links;
    }

    /// <summary>The open requests of the given orders with their open quantity; null when the Sales port is not composed.</summary>
    private async Task<IReadOnlyList<(SalesShipmentRequestPortItemV1 Item, decimal Open)>?> ReadOpenRequestsAsync(Scope scope,
        IReadOnlyList<Guid> orderIds, CancellationToken cancellationToken)
    {
        if (shipmentRequests is null)
        {
            return null;
        }

        var items = await ReadRequestsAsync(scope, orderIds, cancellationToken);
        var shipped = items.Count == 0 ? null
            : await store.ReadRequestLinkedShippedAsync([.. items.Select(item => item.RequestId).Distinct()], cancellationToken);
        return [.. items.Select(item => (Item: item, Open: OpenOf(item, shipped))).Where(request => request.Open > 0m)];
    }

    /// <summary>S29: the open quantity as exact canonical text (Ö2: at most 3 decimals, trailing zeros dropped, never "1000.000").</summary>
    public static string OpenText(decimal open) => open.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Open = the request's quantity − what Logistics shipped on lines linked to it (the whole quantity when unknown).</summary>
    private static decimal OpenOf(SalesShipmentRequestPortItemV1 item, IReadOnlyDictionary<Guid, decimal>? shipped) =>
        Math.Max(0m, item.Quantity - (shipped is not null && shipped.TryGetValue(item.RequestId, out var linked) ? linked : 0m));

    private async Task<List<SalesShipmentRequestPortItemV1>> ReadRequestsAsync(Scope scope, IReadOnlyList<Guid> orderIds,
        CancellationToken cancellationToken)
    {
        var items = new List<SalesShipmentRequestPortItemV1>();
        foreach (var orderId in orderIds)
        {
            IReadOnlyList<SalesShipmentRequestPortItemV1> answer;
            try
            {
                answer = await GuardedAsync(scope, bindings.CreatePermission,
                    () => shipmentRequests!.ReadOrderShipmentRequestsAsync(orderId, cancellationToken), cancellationToken);
            }
            catch (LogisticsInstructionServiceException)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.SalesProviderUnavailable);
            }

            if (answer is null || answer.Any(item => item is null || item.CompanyId != scope.CompanyId || item.OrderId != orderId
                    || item.RequestId == Guid.Empty || item.OrderLineId == Guid.Empty || item.Quantity < 0m))
            {
                throw new LogisticsInstructionServiceException(503, LogisticsProblemCodesV1.ReferenceProviderInvalid);
            }

            items.AddRange(answer);
        }

        return items;
    }
}
