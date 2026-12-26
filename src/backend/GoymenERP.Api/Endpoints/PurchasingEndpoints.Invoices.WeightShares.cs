using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>ALS-D162: the weight of a partly invoiced piece receipt. The answer needs the match permission, the decision the difference approval.</summary>
    private static void MapIncomingInvoiceWeightShares(RouteGroupBuilder group)
    {
        InvoiceWorkspaceRead(group.MapGet("/pending-weights", async (HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.ReadPendingWeightsAsync(token), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
        }).WithName("ListPendingPurchaseInvoiceWeightsV1").Produces<PurchaseInvoicePendingWeightsV1>());
        InvoiceWorkspaceRead(group.MapGet("/{id:guid}/weight-shares", async (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.ReadWeightSharesAsync(id, token), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
        }).WithName("GetPurchaseInvoiceWeightSharesV1").Produces<PurchaseInvoiceWeightSharesViewV1>());
        WeightMutation(group.MapPost("/{id:guid}/weight-shares/answer", (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseInvoiceWeightShareWireV1.ReadAnswer,
                async (request, metadata) => await service.AnswerWeightAsync(id, request, metadata, token), token))
            .WithName("AnswerPurchaseInvoiceWeightShareV1").Accepts<PurchaseInvoiceWeightAnswerRequestV1>("application/json"));
        WeightMutation(group.MapPost("/{id:guid}/weight-shares/decision", (Guid id, HttpContext context,
            [FromServices] IPurchaseIncomingInvoiceWorkflowV1 service, ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseInvoiceWeightShareWireV1.ReadDecision,
                async (request, metadata) => await service.DecideWeightAsync(id, request, metadata, token), token))
            .WithName("DecidePurchaseInvoiceWeightShareV1").Accepts<PurchaseInvoiceWeightDecisionRequestV1>("application/json"));
    }

    private static void WeightMutation(RouteHandlerBuilder endpoint) => endpoint
        .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseInvoiceWeightShareCommandResponseV1>()
        .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
        .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
        .ProducesErpConflict([PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
            PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchaseIncomingInvoice.MakerChecker,
            PurchaseInvoiceWeightLedger.NotAsked, PurchaseInvoiceWeightLedger.ApprovalNotPending, PurchaseInvoiceWeightLedger.ExceedsReceipt,
            PurchaseInvoiceWeightLedger.UsedByReturnInvoice, PurchaseInvoiceWeightLedger.UsedByFinalReturnInvoice,
            PurchaseInvoiceWeightLedger.EqualShareUnknown, PurchaseInvoiceWeightLedger.ContradictsEqualShare])
        .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
}
