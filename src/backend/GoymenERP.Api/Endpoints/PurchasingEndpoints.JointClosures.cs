using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>ALS-D167: goods and the service bound to them close together; one person proposes, another approves.</summary>
    private static void MapJointClosures(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OrdersPath + "/{id:guid}/joint-closures").WithTags("Purchasing").RequireAuthorization().RequireCompanyContext();
        group.MapGet("", async (Guid id, HttpContext context, [FromServices] IPurchaseJointClosureServiceV1 service, ICorrelationContext correlation,
            CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.GetJointClosureAsync(id, token), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
        }).WithName("GetPurchaseJointClosureV1").Produces<PurchaseJointClosureViewV1>().ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound().ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict).ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        JointClosureMutation(group.MapPost("", (Guid id, HttpContext context, [FromServices] IPurchaseJointClosureServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) => MutateAsync(context, correlation, PurchaseJointClosureWireV1.ReadRequest,
                (body, metadata) => service.RequestJointClosureAsync(id, body, metadata, token), token))
            .WithName("RequestPurchaseJointClosureV1").Accepts<RequestPurchaseJointClosureV1>("application/json"));
        JointClosureMutation(group.MapPost("/{closureId:guid}/decision", (Guid id, Guid closureId, HttpContext context,
            [FromServices] IPurchaseJointClosureServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseJointClosureWireV1.ReadDecision,
                (body, metadata) => service.DecideJointClosureAsync(id, closureId, body, metadata, token), token))
            .WithName("DecidePurchaseJointClosureV1").Accepts<DecidePurchaseJointClosureV1>("application/json"));
    }

    private static void JointClosureMutation(RouteHandlerBuilder endpoint) => endpoint
        .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseJointClosureResponseV1>()
        .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
        .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
        .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
            PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchasingProblemCodesV1.LineHasAllocations, PurchasingRuleCodes.OrderReceiptPending,
            PurchaseJointClosure.LineNotOpen, PurchaseJointClosure.OtherSideOpen, PurchaseJointClosure.AlreadyPending, PurchaseJointClosure.NotPending,
            PurchaseJointClosure.BalanceChanged, PurchaseJointClosure.SamePerson, PurchaseJointClosure.MaterialUnreturned)
        .ProducesErpUnprocessableEntity(PurchaseJointClosure.NothingSelected)
        .ProducesErpServiceUnavailable(PurchaseJointClosure.MaterialUnknown).ProducesErpAuthenticatedProblems();
}
