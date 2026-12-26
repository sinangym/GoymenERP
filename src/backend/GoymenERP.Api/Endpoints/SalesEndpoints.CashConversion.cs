using System.Text;
using System.Text.Json;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// SAT-D538 (Soru 12): the conversion of an approved credit order to cash and the read of the recorded conversion. The
/// source-owned service enforces the order header edit name <c>sales.orders.header.write</c> (SAT-D538: whoever may edit the order converts it; the read: <c>sales.drafts.read</c>),
/// version/state/reason/idempotency and the Logistics vehicle reading inside the save. The route owns only the strict HTTP
/// envelope (the user closure's, with the reason) and never derives a vehicle state, a role or a payment term.
/// </summary>
public static partial class SalesEndpoints
{
    private static void MapCashConversionEndpoints(RouteGroupBuilder drafts)
    {
        drafts.MapPost("/{id:guid}/cash-conversion", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesDraftService service,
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

            SalesDraftCashConversionRequest body;
            try
            {
                using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
                body = SalesDraftJson.ReadCashConversion(await reader.ReadToEndAsync(cancellationToken));
            }
            catch (JsonException)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                var response = await service.ConvertDraftToCashAsync(id, body,
                    new SalesCommandMetadata(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow),
                    cancellationToken);
                if (response.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, response.OriginalCorrelationId);
                }

                return Results.Json(response, SalesDraftJson.Options, statusCode: SalesDraftApiV1.StateCommandStatus);
            }
            catch (SalesDraftServiceException exception)
            {
                if (exception.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, exception.OriginalCorrelationId
                        ?? throw new InvalidOperationException("Replayed refusal without its original correlation."));
                }

                return DraftProblem(exception, correlation);
            }
        })
            .WithName("ConvertSalesOrderDraftToCashV1")
            .WithIdempotencyContract(SalesDraftApiV1.StateCommandStatus, StatusCodes.Status409Conflict)
            .Accepts<SalesDraftCashConversionRequest>("application/json")
            .Produces<SalesOrderDraftResponse>(SalesDraftApiV1.StateCommandStatus)
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(SalesDraftProblemCodesV1.VersionConflict, SalesDraftProblemCodesV1.StateConflict,
                SalesDraftProblemCodesV1.CashConversionVehicleInTransit, SalesDraftProblemCodesV1.CashConversionAlreadyCash,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch,
                SalesDraftProblemCodesV1.ConcurrentChange, GoymenERP.BuildingBlocks.Concurrency.SalesOrderLineSerializationLockContractV1.BusyCode)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable(SalesDraftProblemCodesV1.CashConversionVehicleStateUnavailable,
                SalesDraftProblemCodesV1.CashConversionTermsUnavailable)
            .ProducesErpAuthenticatedProblems();

        drafts.MapGet("/{id:guid}/cash-conversion", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesDraftService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetDraftCashConversionAsync(id, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("GetSalesOrderDraftCashConversionV1")
            .Produces<SalesOrderDraftCashConversionResponse>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
