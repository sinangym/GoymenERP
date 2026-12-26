using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    /// <summary>
    /// SAT-D564: what is different between the ordered product and the label the user wants to load instead. It carries no price. Reserving the
    /// label is the ordinary create command with <c>choosesDifferentProduct</c>, which checks everything again.
    /// </summary>
    private static void MapDifferentProductEndpoint(RouteGroupBuilder group) =>
        group.MapGet(InventoryDifferentProductApiV1.Path, async (
                Guid salesOrderId,
                Guid salesOrderLineId,
                Guid labelId,
                HttpContext httpContext,
                InventoryPhysicalAllocationHostService service,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                if (httpContext.Request.Query.Count != 3 || httpContext.Request.Query.Any(parameter => parameter.Value.Count != 1))
                    return AllocationProblem(StatusCodes.Status400BadRequest, InventoryAllocationCodesV1.ValidationFailed, correlation);
                try
                {
                    return await service.CompareDifferentProductAsync(salesOrderId, salesOrderLineId, labelId, cancellationToken) is { } answer
                        ? Results.Ok(answer) : AllocationProblem(StatusCodes.Status404NotFound, null, correlation);
                }
                catch (InventoryPhysicalAllocationHostException exception)
                {
                    return AllocationProblem(exception.Status, exception.Code, correlation);
                }
                catch (InventoryAllocationException exception)
                {
                    return AllocationProblem(exception.Status, exception.Code, correlation);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            })
            .WithName(InventoryDifferentProductApiV1.GetOperationId)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .Produces<InventoryDifferentProductV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(InventoryAllocationCodesV1.ValidationFailed)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryAllocationCodesV1.InsufficientFreeStock)
            .ProducesErpUnprocessableEntity(InventoryAllocationCodesV1.InvalidReference)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
}
