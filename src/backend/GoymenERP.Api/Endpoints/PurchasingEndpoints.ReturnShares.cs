using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>ALS-D170: which part of a supplier return was invoiced goods, written by one person from the documents and approved by another.</summary>
    private static void MapReturnShares(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OrdersPath + "/{id:guid}/return-shares").WithTags("Purchasing").RequireAuthorization().RequireCompanyContext();
        group.MapGet("", async (Guid id, HttpContext context, [FromServices] IPurchaseReturnShareServiceV1 service, ICorrelationContext correlation,
            CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try { return Results.Json(await service.GetReturnSharesAsync(id, token), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
        }).WithName("GetPurchaseReturnSharesV1").Produces<PurchaseReturnSharesViewV1>().ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        ReturnShareMutation(group.MapPost("", (Guid id, HttpContext context, [FromServices] IPurchaseReturnShareServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) => MutateAsync(context, correlation, PurchaseReturnShareWireV1.ReadRequest,
                (body, metadata) => service.RequestReturnShareAsync(id, body, metadata, token), token))
            .WithName("RequestPurchaseReturnShareV1").Accepts<RequestPurchaseReturnShareV1>("application/json"));
        ReturnShareMutation(group.MapPost("/{claimId:guid}/decision", (Guid id, Guid claimId, HttpContext context,
            [FromServices] IPurchaseReturnShareServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseReturnShareWireV1.ReadDecision,
                (body, metadata) => service.DecideReturnShareAsync(id, claimId, body, metadata, token), token))
            .WithName("DecidePurchaseReturnShareV1").Accepts<DecidePurchaseReturnShareV1>("application/json"));
    }

    private static void ReturnShareMutation(RouteHandlerBuilder endpoint) => endpoint
        .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseReturnShareResponseV1>()
        .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
        .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
        .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
            PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchaseReturnShares.AlreadyKnown, PurchaseReturnShares.Pending,
            PurchaseReturnShares.NotPending, PurchaseReturnShares.Changed, PurchaseReturnShares.SamePerson, PurchaseReturnShares.ReturnInvoiced)
        .ProducesErpUnprocessableEntity("validation_failed", PurchaseReturnShares.Exceeds, PurchaseReturnShares.EvidenceMissing)
        .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
}
