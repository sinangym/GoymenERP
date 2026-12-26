using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-031 (ALS-D140, ALS-D141): what each line of an order waits for, the preparer's choice of a service or expense line's
/// kind, and one approval step of one line. Closed (409) while the company's setting is off; the whole-order approval is then used.</summary>
public static partial class PurchasingEndpoints
{
    private static void MapOrderLineApprovals(RouteGroupBuilder group)
    {
        group.MapGet("/{id:guid}/line-approvals", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderLineApprovalsAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderLineApprovalsV1")
            .Produces<PurchaseOrderLineApprovalsView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/approval-kind", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchaseOrderLineApprovalJsonV1.ReadClassify,
                (body, metadata) => service.ClassifyOrderLineAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("ClassifyPurchaseOrderLineV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ClassifyPurchaseOrderLineRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderNotPreparer, PurchasingProblemCodesV1.OrderMakerUnknown,
                PurchasingProblemCodesV1.OrderLineApprovalDisabled, PurchasingProblemCodesV1.OrderLineApproverUndefined,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderLineApprovalKindInvalid)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/decision", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchaseOrderLineApprovalJsonV1.ReadDecide,
                (body, metadata) => service.DecideOrderLineAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("DecidePurchaseOrderLineV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<DecidePurchaseOrderLineRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderRejected, PurchasingProblemCodesV1.OrderSameActor, PurchasingProblemCodesV1.OrderMakerUnknown,
                PurchasingProblemCodesV1.OrderExchangeRateRequired, PurchasingProblemCodesV1.RequestState,
                PurchasingProblemCodesV1.RequestLineOverSourced, PurchasingProblemCodesV1.OrderLineApprovalDisabled,
                PurchasingProblemCodesV1.OrderLineApproverUndefined, PurchasingProblemCodesV1.OrderLineNoOtherApprover,
                PurchasingProblemCodesV1.OrderLineServiceStarted,
                PurchasingProblemCodesV1.OrderLineApprovalKindRequired,
                PurchasingProblemCodesV1.OrderLineApprovalLimitMissing, PurchasingProblemCodesV1.OrderLineApprovalAmountUnknown,
                PurchasingProblemCodesV1.OrderLineApprovalStepMismatch, PurchasingProblemCodesV1.OrderLineApprovalSameActor,
                PurchasingProblemCodesV1.OrderLineAlreadyDecided, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderRejectionReasonRequired,
                PurchasingProblemCodesV1.OrderRejectionReasonTooLong, PurchasingProblemCodesV1.TheoreticalKilogramsMissing)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }
}
