using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    private static readonly HashSet<string> AwaitingReceiptQueryNames = new(["pageSize", "cursor"], StringComparer.Ordinal);

    /// <summary>
    /// The goods-receipt queue ("kabul bekleyenler"): the approved orders' still-open lines, paged in SQL, under the existing
    /// <c>purchasing.orders.read</c>. Read only; no amount; only <c>pageSize</c> (1–100, default 50) and <c>cursor</c> are accepted.
    /// </summary>
    private static void MapAwaitingReceipt(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet($"{OrdersPath}/awaiting-receipt", async (int? pageSize, string? cursor, HttpContext httpContext,
                [FromServices] IPurchasingAwaitingReceiptServiceV1 service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                if (!IsListQueryValid(httpContext, AwaitingReceiptQueryNames, pageSize, cursor, null))
                {
                    return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
                }

                try
                {
                    return Results.Json(await service.ListAwaitingReceiptAsync(pageSize ?? 50, cursor, cancellationToken),
                        PurchasingJson.Options);
                }
                catch (PurchasingServiceException exception)
                {
                    return Problem(httpContext, exception, correlation);
                }
            })
            .WithTags("Purchasing")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("ListPurchaseOrderLinesAwaitingReceiptV1")
            .Produces<PurchaseAwaitingReceiptListResponseV1>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
