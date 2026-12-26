using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    private static void MapUnorderedPhysicalReceipts(RouteGroupBuilder group)
    {
        const string line = "/{acceptanceId:guid}/lines/{acceptanceLineId:guid}";
        group.MapGet(line + "/physical-options", async (Guid acceptanceId, Guid acceptanceLineId, HttpContext http,
            [FromServices] IPurchaseUnorderedPhysicalReceiptServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.GetOptionsAsync(acceptanceId, acceptanceLineId, token), PurchasingJson.Options); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("GetPurchaseUnorderedPhysicalReceiptOptionsV1").Produces<PurchaseUnorderedPhysicalReceiptOptionsV1>()
            .ProducesErpBadRequest("validation_failed").ProducesErpCodeLessNotFound().ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost(line + "/physical-receipt", (Guid acceptanceId, Guid acceptanceLineId, HttpContext http,
            [FromServices] IPurchaseUnorderedPhysicalReceiptServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return CreateAsync<RecordPurchaseUnorderedPhysicalReceiptV1, PurchaseUnorderedPhysicalReceiptWriteV1>(http, correlation,
                PurchaseServiceOrderJsonV1.Read<RecordPurchaseUnorderedPhysicalReceiptV1>,
                async (request, metadata) =>
                {
                    var receipt = await service.RecordAsync(acceptanceId, acceptanceLineId, request, metadata, token);
                    if (receipt.IsReplay) ApplyReplayHeaders(http, receipt.OriginalCorrelationId);
                    return receipt;
                },
                _ => $"{UnorderedAcceptancesPath}/{acceptanceId:D}/lines/{acceptanceLineId:D}/physical-options", token);
        }).WithName("RecordPurchaseUnorderedPhysicalReceiptV1").Accepts<RecordPurchaseUnorderedPhysicalReceiptV1>("application/json")
            .WithIdempotencyContract(PurchasingApiV1.CreatedStatus, 409).Produces<PurchaseUnorderedPhysicalReceiptWriteV1>(PurchasingApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpUnprocessableEntity("validation_failed", PurchaseGoodsReceiptCodesV1.CostClassUnavailable)
            .ProducesErpConflict(PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.SameKeyPayloadMismatch)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}
