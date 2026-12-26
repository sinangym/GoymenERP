using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>ALS-D9: an approved order is revised by one person's proposal and another's approval; until then it stays as approved.</summary>
    private static void MapOrderRevisions(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OrdersPath + "/{id:guid}/revisions").WithTags("Purchasing").RequireAuthorization().RequireCompanyContext();
        group.MapGet("", async (Guid id, HttpContext context, [FromServices] IPurchaseOrderRevisionServiceV1 service, ICorrelationContext correlation,
            CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.GetOrderRevisionsAsync(id, token), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
        }).WithName("GetPurchaseOrderRevisionsV1").Produces<PurchaseOrderRevisionsViewV1>().ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        OrderRevisionMutation(group.MapPost("", (Guid id, HttpContext context, [FromServices] IPurchaseOrderRevisionServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) => MutateAsync(context, correlation, PurchaseOrderRevisionWireV1.ReadRequest,
                (body, metadata) => service.RequestOrderRevisionAsync(id, body, metadata, token), token))
            .WithName("RequestPurchaseOrderRevisionV1").Accepts<RequestPurchaseOrderRevisionV1>("application/json"));
        OrderRevisionMutation(group.MapPost("/{revisionId:guid}/decision", (Guid id, Guid revisionId, HttpContext context,
            [FromServices] IPurchaseOrderRevisionServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseOrderRevisionWireV1.ReadDecision,
                (body, metadata) => service.DecideOrderRevisionAsync(id, revisionId, body, metadata, token), token))
            .WithName("DecidePurchaseOrderRevisionV1").Accepts<DecidePurchaseOrderRevisionV1>("application/json"));
    }

    private static void OrderRevisionMutation(RouteHandlerBuilder endpoint) => endpoint
        .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseOrderRevisionResponseV1>()
        .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
        .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
        .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
            PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchaseOrder.RevisionLineNotOpen, PurchaseOrder.RevisionLineInvoiced,
            PurchaseOrder.RevisionPending, PurchaseOrder.RevisionNotPending, PurchaseOrder.RevisionOrderChanged, PurchaseOrder.RevisionSamePerson)
        .ProducesErpUnprocessableEntity("validation_failed", PurchaseOrder.RevisionNothingChanged, PurchaseOrder.RevisionNeedsLineApproval,
            PurchaseOrder.RevisionCurrencyRequired, PurchaseOrder.RevisionRateRequired, PurchasingProblemCodesV1.UnsupportedCurrency)
        .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
}
