using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    /// <summary>AG-080: the financial document of goods already returned to the supplier. No command here moves stock.</summary>
    private static void MapSupplierReturnInvoices(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(PurchaseSupplierReturnInvoiceWireV1.Path).WithTags("Purchasing").RequireAuthorization().RequireCompanyContext();
        ReturnInvoiceRead(group.MapGet("", (Guid? originalInvoiceId, string? status, int? pageIndex, HttpContext context,
            [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            ReadReturnInvoiceAsync(context, correlation, () => service.ListAsync(originalInvoiceId, status, pageIndex ?? 0, token),
                "originalInvoiceId", "status", "pageIndex"))
            .WithName("ListPurchaseSupplierReturnInvoicesV1").Produces<PurchaseSupplierReturnInvoicePageV1>());
        ReturnInvoiceRead(group.MapGet("/candidates", (Guid originalInvoiceId, HttpContext context,
            [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            ReadReturnInvoiceAsync(context, correlation, () => service.CandidatesAsync(originalInvoiceId, token), "originalInvoiceId"))
            .WithName("GetPurchaseSupplierReturnInvoiceCandidatesV1").Produces<PurchaseSupplierReturnInvoiceCandidatesV1>());
        ReturnInvoiceRead(group.MapGet("/awaiting", (int? pageIndex, HttpContext context,
            [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            ReadReturnInvoiceAsync(context, correlation, () => service.AwaitingAsync(pageIndex ?? 0, token), "pageIndex"))
            .WithName("ListPurchaseSupplierReturnsAwaitingInvoiceV1").Produces<PurchaseSupplierReturnAwaitingInvoicePageV1>());
        ReturnInvoiceRead(group.MapGet("/{id:guid}", (Guid id, HttpContext context,
            [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            ReadReturnInvoiceAsync(context, correlation, () => service.ReadAsync(id, token)))
            .WithName("GetPurchaseSupplierReturnInvoiceV1").Produces<PurchaseSupplierReturnInvoiceViewV1>());
        ReturnInvoiceRead(group.MapGet("/{id:guid}/finance-installments", (Guid id, HttpContext context,
            [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service, ICorrelationContext correlation, CancellationToken token) =>
            ReadReturnInvoiceAsync(context, correlation, () => service.InstallmentsAsync(id, token)))
            .WithName("GetPurchaseSupplierReturnInvoiceInstallmentsV1").Produces<PurchaseSupplierReturnInvoiceInstallmentsV1>()
            .ProducesErpConflict([PurchaseSupplierReturnInvoice.StateConflict, PurchaseSupplierReturnInvoice.FinanceRefused]));

        ReturnInvoiceMutation(group.MapPost("", (HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceCreateRequestV1>,
                (request, metadata) => service.CreateAsync(request, metadata, token), token))
            .WithName("CreatePurchaseSupplierReturnInvoiceV1").Accepts<PurchaseSupplierReturnInvoiceCreateRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/pricing", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceVersionRequestV1>,
                (request, metadata) => service.RepriceAsync(id, request, metadata, token), token))
            .WithName("RepricePurchaseSupplierReturnInvoiceV1").Accepts<PurchaseSupplierReturnInvoiceVersionRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/approval", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceVersionRequestV1>,
                (request, metadata) => service.ApproveAsync(id, request, metadata, token), token))
            .WithName("ApprovePurchaseSupplierReturnInvoiceV1").Accepts<PurchaseSupplierReturnInvoiceVersionRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/differences", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceDifferenceRequestV1>,
                (request, metadata) => service.RecordDifferenceAsync(id, request, metadata, token), token))
            .WithName("RecordPurchaseSupplierReturnInvoiceDifferenceV1").Accepts<PurchaseSupplierReturnInvoiceDifferenceRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/finalization", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceFinalizeRequestV1>,
                (request, metadata) => service.FinalizeAsync(id, request, metadata, token), token))
            .WithName("FinalizePurchaseSupplierReturnInvoiceV1").Accepts<PurchaseSupplierReturnInvoiceFinalizeRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/finance-admission", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceFinanceRequestV1>,
                (request, metadata) => service.RetryFinanceAsync(id, request, metadata, token), token))
            .WithName("RetryPurchaseSupplierReturnInvoiceFinanceAdmissionV1").Accepts<PurchaseSupplierReturnInvoiceFinanceRequestV1>("application/json"));
        ReturnInvoiceMutation(group.MapPost("/{id:guid}/cancellation", (Guid id, HttpContext context, [FromServices] IPurchaseSupplierReturnInvoiceServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
            MutateAsync(context, correlation, PurchaseSupplierReturnInvoiceWireV1.Read<PurchaseSupplierReturnInvoiceCancelRequestV1>,
                (request, metadata) => service.CancelAsync(id, request, metadata, token), token))
            .WithName("CancelPurchaseSupplierReturnInvoiceV1").Accepts<PurchaseSupplierReturnInvoiceCancelRequestV1>("application/json"));
    }

    private static async Task<IResult> ReadReturnInvoiceAsync<T>(HttpContext context, ICorrelationContext correlation, Func<Task<T>> read,
        params string[] allowedQuery)
    {
        SetPrivateNoStore(context.Response);
        if (context.Request.Query.Any(item => !allowedQuery.Contains(item.Key, StringComparer.Ordinal) || item.Value.Count != 1))
            return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
        try { return Results.Json(await read(), PurchasingJson.Options); }
        catch (PurchasingServiceException exception) { return Problem(context, exception, correlation); }
    }

    private static void ReturnInvoiceRead(RouteHandlerBuilder endpoint) => endpoint
        .ProducesErpBadRequest("validation_failed").AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
        .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

    private static void ReturnInvoiceMutation(RouteHandlerBuilder endpoint) => endpoint
        .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseSupplierReturnInvoiceCommandResponseV1>()
        .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
        .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
        .ProducesErpConflict([PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
            PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchaseSupplierReturnInvoice.StateConflict,
            PurchaseSupplierReturnInvoice.MakerChecker, PurchaseSupplierReturnInvoice.SourceMismatch, PurchaseSupplierReturnInvoice.OriginalNotAccepted,
            PurchaseSupplierReturnInvoice.AmountsUnavailable, PurchaseSupplierReturnInvoice.AmountsStale, PurchaseSupplierReturnInvoice.EnteredQuantityDiffers,
            PurchaseSupplierReturnInvoice.InstallmentsFixed, PurchaseSupplierReturnInvoice.ReviewRequired, PurchaseSupplierReturnInvoice.OfficialMismatch])
        .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
}
