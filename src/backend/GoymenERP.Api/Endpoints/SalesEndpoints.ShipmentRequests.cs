using System.Text;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-109 (DEC-SAL-003, K-04): the versioned shipment request routes of a Sales order line over
/// <see cref="ISalesShipmentRequestService"/>. The draft routes' wire rules apply: one canonical <c>Idempotency-Key</c>, JSON only,
/// the strict body, the replay headers, another company's order 404 and every 401/403/404/503 code-less. A request above the
/// line's quantity is the recorded 422 <c>sales_shipment_request_exceeds_line</c>. A request never moves stock.
/// </summary>
public static partial class SalesEndpoints
{
    private static void MapShipmentRequestEndpoints(IEndpointRouteBuilder endpoints)
    {
        var drafts = endpoints.MapGroup("/api/v1/sales/drafts")
            .WithTags("Sales")
            .RequireAuthorization()
            .RequireCompanyContext();

        MapShipmentRequestCommand(drafts, "/{id:guid}/lines/{lineId:guid}/shipment-requests", "CreateSalesShipmentRequestV1",
            async (service, id, lineId, _, json, metadata, cancellationToken) =>
                await service.RequestAsync(id, lineId, SalesShipmentRequestJson.ReadCreate(json), metadata, cancellationToken))
            .Accepts<CreateSalesShipmentRequestRequest>("application/json");

        MapShipmentRequestCommand(drafts, "/{id:guid}/lines/{lineId:guid}/shipment-requests/{requestId:guid}/revisions",
            "ReviseSalesShipmentRequestV1",
            async (service, id, lineId, requestId, json, metadata, cancellationToken) =>
                await service.ReviseAsync(id, lineId, requestId, SalesShipmentRequestJson.ReadRevise(json), metadata, cancellationToken))
            .Accepts<ReviseSalesShipmentRequestRequest>("application/json");

        MapShipmentRequestCommand(drafts, "/{id:guid}/lines/{lineId:guid}/shipment-requests/{requestId:guid}/remainder-withdrawal",
            "WithdrawSalesShipmentRequestRemainderV1",
            async (service, id, lineId, requestId, json, metadata, cancellationToken) =>
                await service.WithdrawRemainderAsync(id, lineId, requestId, SalesShipmentRequestJson.ReadWithdraw(json), metadata,
                    cancellationToken))
            .Accepts<WithdrawSalesShipmentRequestRemainderRequest>("application/json");

        drafts.MapGet("/{id:guid}/shipment-requests", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesShipmentRequestService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetOrderRequestsAsync(id, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithName("GetSalesShipmentRequestsV1")
            .Produces<SalesOrderShipmentRequestsResponse>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static RouteHandlerBuilder MapShipmentRequestCommand(RouteGroupBuilder drafts, string pattern, string name,
        Func<ISalesShipmentRequestService, Guid, Guid, Guid, string, SalesCommandMetadata, CancellationToken,
            Task<SalesShipmentRequestCommandResult>> command)
    {
        var route = drafts.MapPost(pattern, async (
            Guid id,
            Guid lineId,
            HttpContext httpContext,
            [FromServices] ISalesShipmentRequestService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, SalesDraftProblemCodesV1.CommandMetadataInvalid, correlation);
            }

            if (!httpContext.Request.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            var requestId = httpContext.Request.RouteValues.TryGetValue("requestId", out var raw)
                && Guid.TryParse(raw?.ToString(), out var parsed) ? parsed : Guid.Empty;
            string json;
            using (var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8))
            {
                json = await reader.ReadToEndAsync(cancellationToken);
            }

            try
            {
                var result = await command(service, id, lineId, requestId, json,
                    new SalesCommandMetadata(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow),
                    cancellationToken);
                if (result.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                }

                return Results.Json(result.Line, SalesDraftJson.Options, statusCode: SalesShipmentRequestApiV1.CommandStatus);
            }
            catch (JsonException)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithName(name)
            .WithIdempotencyContract(SalesShipmentRequestApiV1.CommandStatus, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Produces<SalesLineShipmentRequestsView>(SalesShipmentRequestApiV1.CommandStatus)
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(SalesDraftProblemCodesV1.VersionConflict, SalesDraftProblemCodesV1.StateConflict,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch, SalesDraftProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", SalesShipmentRequestProblemCodesV1.ExceedsLine,
                SalesShipmentRequestProblemCodesV1.QuantityInvalid, SalesShipmentRequestProblemCodesV1.AboveDetermination,
                SalesShipmentRequestProblemCodesV1.AddressTooLong,
                SalesShipmentRequestProblemCodesV1.Unchanged,
                // A6: the line's unit changed since the request (the ledger never converts).
                SalesContractCommitmentProblemCodesV1.UnitMismatch)
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        route.ProducesErpAuthenticatedProblems();
        return route;
    }
}
