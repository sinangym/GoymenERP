using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>AG-010: what is left to order of each line of one request, with the orders bound to it. Read only; no query is accepted.</summary>
    private static void MapRequestSourcing(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet($"{RequestsPath}/{{id:guid}}/sourcing", async (Guid id, HttpContext httpContext,
                [FromServices] IPurchaseRequestSourcingServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
                }

                try
                {
                    return Results.Json(await service.GetRequestSourcingAsync(id, cancellationToken), PurchasingJson.Options);
                }
                catch (PurchasingServiceException exception)
                {
                    return Problem(httpContext, exception, correlation);
                }
            })
            .WithTags("Purchasing")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("GetPurchaseRequestSourcingV1")
            .Produces<PurchaseRequestSourcingViewV1>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
