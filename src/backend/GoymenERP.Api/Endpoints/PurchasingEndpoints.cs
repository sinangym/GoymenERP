using System.Text;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// The purchasing routes (PUR-4a; the Sales draft / Logistics routes' shape): purchase requests
/// (POST create → 201 + Location, GET list, GET detail, POST submission → 200, A1-1's POST approval / rejection
/// → 200 under <c>purchasing.requests.approve</c>, and A1-1b's POST withdrawal → 200 under
/// <c>purchasing.requests.withdraw</c>) and purchase orders (POST
/// create → 201 + Location, GET list, GET detail, A2a-2's GET totals, POST approval → 200, and A1-3's GET cancel-impact / POST cancellation → 200
/// under <c>purchasing.orders.cancel</c>), and A2a-1's GET references/currencies (the purchasing order operation's currency
/// candidates, under <c>purchasing.orders.create</c>). The route reads nothing but the
/// server context and the wire body; <see cref="IPurchasingService"/> decides, with a fresh central
/// measurement of the Purchasing permission at every fence (#276). The same attempt again answers the same
/// status with the replay headers (ADR-011 §4); a recorded terminal refusal (409) replays with the same
/// headers (§7). Problems carry <c>code</c>, <c>correlationId</c> and field <c>errors</c>; platform
/// 401/403/404 and every 503 stay code-less. No receipt, kantar or stock route (PUR-4b + Inventory T09).
/// </summary>
public static partial class PurchasingEndpoints
{
    public const string RequestsPath = PurchasingApiV1.RequestsPath;
    public const string OrdersPath = PurchasingApiV1.OrdersPath;
    private const string IdempotencyHeaderName = PurchasingApiV1.IdempotencyHeader;
    private const int MaximumIdempotencyKeyLength = 128;
    private const int MaximumCursorLength = 8192;
    private const int MaximumStatusLength = 32;
    private static readonly HashSet<string> RequestListQueryNames = new(["pageSize", "cursor", "status"], StringComparer.Ordinal);
    private static readonly HashSet<string> OrderListQueryNames = new(["pageSize", "cursor", "status", "supplierPartyId"], StringComparer.Ordinal);

    public static IEndpointRouteBuilder MapPurchasingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        MapRequests(endpoints);
        MapRequestSourcing(endpoints);
        MapAwaitingReceipt(endpoints);
        MapOrders(endpoints);
        MapSupplierConfirmations(endpoints);
        MapSupplierRevisions(endpoints);
        MapMixedOrders(endpoints);
        MapJointClosures(endpoints);
        MapOrderRevisions(endpoints);
        MapReturnShares(endpoints);
        MapIncomingInvoices(endpoints);
        MapSupplierReturnInvoices(endpoints);
        MapInvoiceImports(endpoints);
        MapCurrencyCandidates(endpoints);
        MapGoodsReceiptLabels(endpoints);
        MapUnorderedAcceptances(endpoints);
        return endpoints;
    }

    /// <summary>
    /// A2a-1 (TEK-01): the currencies whose Settings money profile answers <c>purchasing.order.v1</c>, for the order form's picker.
    /// No query is accepted; an owner that has no approved profile for the operation is a code-less 503 (fail-closed).
    /// </summary>
    private static void MapCurrencyCandidates(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(PurchasingApiV1.CurrencyCandidatesPath, async (HttpContext httpContext, [FromServices] IPurchasingService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                if (httpContext.Request.Query.Count != 0)
                {
                    return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
                }

                try
                {
                    return Results.Json(await service.GetCurrencyCandidatesAsync(cancellationToken), PurchasingJson.Options);
                }
                catch (PurchasingServiceException exception)
                {
                    return Problem(httpContext, exception, correlation);
                }
            })
            .WithTags("Purchasing")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("GetPurchasingCurrencyCandidatesV1")
            .Produces<PurchasingCurrencyCandidatesResponseV1>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapRequests(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(RequestsPath)
            .WithTags("Purchasing")
            .RequireAuthorization()
            .RequireCompanyContext();
        group.MapPurchaseRequestListExport();

        group.MapPost("/", (HttpContext httpContext, [FromServices] IPurchasingService service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            CreateAsync(httpContext, correlation, PurchasingJson.ReadCreateRequest,
                (body, metadata) => service.CreateRequestAsync(body, metadata, cancellationToken),
                response => $"{RequestsPath}/{response.Detail.Request.Id:D}", cancellationToken))
            .WithName("CreatePurchaseRequestV1")
            .WithIdempotencyContract(PurchasingApiV1.CreatedStatus, StatusCodes.Status409Conflict)
            .Accepts<CreatePurchaseRequestRequest>("application/json")
            .Produces<PurchaseRequestResponse>(PurchasingApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.UnsupportedUnit, PurchasingProblemCodesV1.UnsupportedProduct)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/", async ([FromQuery] int? pageSize, [FromQuery] string? cursor, [FromQuery] string? status, HttpContext httpContext,
            [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!IsListQueryValid(httpContext, RequestListQueryNames, pageSize, cursor, status))
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetRequestListAsync(new PurchaseRequestListQuery(pageSize ?? 50, cursor, status), cancellationToken),
                    PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseRequestsV1")
            .Produces<PurchaseRequestListResponse>()
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetRequestDetailAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseRequestV1")
            .Produces<PurchaseRequestDetailView>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/submission", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadSubmit,
                (body, metadata) => service.SubmitRequestAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("SubmitPurchaseRequestV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<SubmitPurchaseRequestRequest>("application/json")
            .Produces<PurchaseRequestResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.RequestNotDraft,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/approval", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadApproveRequest,
                (body, metadata) => service.ApproveRequestAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("ApprovePurchaseRequestV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ApprovePurchaseRequestRequest>("application/json")
            .Produces<PurchaseRequestResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.RequestDecisionState,
                PurchasingProblemCodesV1.RequestSameActor, PurchasingProblemCodesV1.RequestMakerUnknown,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/rejection", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadRejectRequest,
                (body, metadata) => service.RejectRequestAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("RejectPurchaseRequestV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RejectPurchaseRequestRequest>("application/json")
            .Produces<PurchaseRequestResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.RequestDecisionState,
                PurchasingProblemCodesV1.RequestSameActor, PurchasingProblemCodesV1.RequestMakerUnknown,
                PurchasingProblemCodesV1.RequestHasApprovedOrder, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.RequestRejectionReasonRequired,
                PurchasingProblemCodesV1.RequestRejectionReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/withdrawal", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadWithdrawRequest,
                (body, metadata) => service.WithdrawRequestAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("WithdrawPurchaseRequestV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<WithdrawPurchaseRequestRequest>("application/json")
            .Produces<PurchaseRequestResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.RequestDecisionState,
                PurchasingProblemCodesV1.RequestNotPreparer, PurchasingProblemCodesV1.RequestMakerUnknown,
                PurchasingProblemCodesV1.RequestHasApprovedOrder, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.RequestWithdrawalReasonRequired,
                PurchasingProblemCodesV1.RequestWithdrawalReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapOrders(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OrdersPath)
            .WithTags("Purchasing")
            .RequireAuthorization()
            .RequireCompanyContext();
        group.MapPurchaseOrderListExport();

        group.MapPost("/", (HttpContext httpContext, [FromServices] IPurchasingService service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            CreateAsync(httpContext, correlation, PurchasingJson.ReadCreateOrder,
                (body, metadata) => service.CreateOrderAsync(body, metadata, cancellationToken),
                response => $"{OrdersPath}/{response.Detail.Order.Id:D}", cancellationToken))
            .WithName("CreatePurchaseOrderV1")
            .WithIdempotencyContract(PurchasingApiV1.CreatedStatus, StatusCodes.Status409Conflict)
            .Accepts<CreatePurchaseOrderRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(PurchasingProblemCodesV1.AccountState, PurchasingProblemCodesV1.RequestState, PurchasingProblemCodesV1.VersionConflict,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.DocumentNumberFormatMissing)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.UnsupportedUnit, PurchasingProblemCodesV1.UnsupportedProduct,
                PurchasingProblemCodesV1.UnsupportedCurrency)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/", async ([FromQuery] int? pageSize, [FromQuery] string? cursor, [FromQuery] string? status,
            [FromQuery] Guid? supplierPartyId, HttpContext httpContext,
            [FromServices] IPurchasingOrderReadServiceV1 service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!IsListQueryValid(httpContext, OrderListQueryNames, pageSize, cursor, status, supplierPartyId))
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderListAsync(
                        new PurchaseOrderListQuery(pageSize ?? 50, cursor, status, supplierPartyId), cancellationToken),
                    PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrdersV1")
            .Produces<PurchaseOrderReadListResponseV1>()
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingOrderReadServiceV1 service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetOrderDetailAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderV1")
            .Produces<PurchaseOrderReadDetailViewV1>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // A2a-2 (plan API-20; ALS-D74): the order's totals — line amounts, VAT per line from the Settings item-type default and gross;
        // withholding follows Sales S5 (ALS-D78). Read-only under purchasing.orders.read; amounts only with the price read (PRS-02).
        group.MapGet("/{id:guid}/totals", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderTotalsAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderTotalsV1")
            .Produces<PurchaseOrderTotalsView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/approval", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchaseMixedOrderJsonV1.ReadApprove,
                (body, metadata) => service.ApproveOrderAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("ApprovePurchaseOrderV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ApprovePurchaseOrderRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.RequestState, PurchasingProblemCodesV1.RequestLineOverSourced,
                PurchasingProblemCodesV1.OrderSameActor, PurchasingProblemCodesV1.OrderMakerUnknown,
                PurchasingProblemCodesV1.OrderExchangeRateRequired, PurchasingProblemCodesV1.OrderRejected,
                PurchasingProblemCodesV1.OrderLineApprovalRequired, PurchasingProblemCodesV1.OrderLineNoOtherApprover,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity(PurchasingProblemCodesV1.TheoreticalKilogramsMissing, "validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // KLN-D130 (Sinan #1189 7698644929): the approver returns a Draft to its preparer with a reason (no stock, posting or accounting
        // effect); the preparer resubmits it unchanged. Any other change of the order clears the mark as well.
        group.MapPost("/{id:guid}/rejection", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadRejectOrder,
                (body, metadata) => service.RejectOrderAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("RejectPurchaseOrderV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RejectPurchaseOrderRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderRejected, PurchasingProblemCodesV1.OrderSameActor, PurchasingProblemCodesV1.OrderMakerUnknown,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderRejectionReasonRequired,
                PurchasingProblemCodesV1.OrderRejectionReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        MapOrderLineApprovals(group);

        group.MapPost("/{id:guid}/resubmission", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadResubmitOrder,
                (body, metadata) => service.ResubmitOrderAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("ResubmitPurchaseOrderV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ResubmitPurchaseOrderRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderNotRejected, PurchasingProblemCodesV1.OrderNotPreparer, PurchasingProblemCodesV1.OrderMakerUnknown,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // ALC-SC33 (FNS-D79/D80/D83/D91): the rate recorded on a foreign-currency order, read as stored (never recomputed), and the
        // preparer's change of it while the order is a Draft; after approval it changes by a revision.
        group.MapGet("/{id:guid}/exchange-rate", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderExchangeRateAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderExchangeRateV1")
            .Produces<PurchaseOrderExchangeRateView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/exchange-rate", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadChangeOrderExchangeRate,
                (body, metadata) => service.ChangeOrderExchangeRateAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("ChangePurchaseOrderExchangeRateV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ChangePurchaseOrderExchangeRateRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderExchangeRateLocked,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderExchangeRateInvalid,
                PurchasingProblemCodesV1.OrderExchangeRateNotApplicable, PurchasingProblemCodesV1.OrderExchangeRateReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // A1-3 (plan API-10; No.161 §2): the cancellation's impact preview and the cancellation of the whole unaccepted remainder,
        // both under purchasing.orders.cancel. The preview changes nothing; the command is one save with its audit.
        group.MapGet("/{id:guid}/cancel-impact", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderCancelImpactAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderCancelImpactV1")
            .Produces<PurchaseOrderCancelImpactView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/cancellation", (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadCancelOrder,
                (body, metadata) => service.CancelOrderAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("CancelPurchaseOrderV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CancelPurchaseOrderRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderNothingToCancel, PurchasingRuleCodes.OrderReceiptPending, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy, PurchasingProblemCodesV1.LineHasAllocations)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderCancellationReasonRequired,
                PurchasingProblemCodesV1.OrderCancellationReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // F-017 §3.5 F17-4 (ALS-D83/ALS-D85): the order's active future allocations, the single link drop and the drop-and-cancel,
        // under purchasing.future-allocation.release (the drop-and-cancel under purchasing.orders.cancel too). The Inventory owner
        // writes the release; Purchasing holds the order's line locks, the idempotency attempt and its audit row.
        group.MapGet("/{id:guid}/future-allocations", async (Guid id, HttpContext httpContext, [FromServices] IPurchasingService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderFutureAllocationsAsync(id, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderFutureAllocationsV1")
            .Produces<PurchaseOrderFutureAllocationLinksView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.LineBusy, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/future-allocations/{allocationId:guid}/release", (Guid id, Guid allocationId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadReleaseFutureAllocation,
                (body, metadata) => service.ReleaseOrderFutureAllocationAsync(id, allocationId, body, metadata, cancellationToken),
                cancellationToken))
            .WithName("ReleasePurchaseOrderFutureAllocationV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ReleasePurchaseFutureAllocationRequest>("application/json")
            .Produces<PurchaseFutureAllocationReleaseResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.FutureAllocationVersionConflict, PurchasingProblemCodesV1.FutureAllocationState,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.FutureAllocationReleaseReasonRequired,
                PurchasingProblemCodesV1.FutureAllocationReleaseReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/cancellation-with-allocation-release", (Guid id, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadCancelOrderWithAllocationRelease,
                (body, metadata) => service.CancelOrderWithAllocationReleaseAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("CancelPurchaseOrderWithAllocationReleaseV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CancelPurchaseOrderWithAllocationReleaseRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.OrderNothingToCancel, PurchasingRuleCodes.OrderReceiptPending, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy,
                PurchasingProblemCodesV1.FutureAllocationSetChanged, PurchasingProblemCodesV1.FutureAllocationVersionConflict,
                PurchasingProblemCodesV1.FutureAllocationState)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.OrderCancellationReasonRequired,
                PurchasingProblemCodesV1.OrderCancellationReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // A3 API-30 (ALS-D33, ALS-D21): a general line's delivery schedule (termin dilimleri) under purchasing.orders.revise
        // (ALS-D94) — the slices replace the previous schedule whole as a new revision; their sum is exactly the line's ordered
        // quantity.
        group.MapPost("/{id:guid}/lines/{lineId:guid}/schedule", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadSetLineSchedule,
                (body, metadata) => service.SetOrderLineScheduleAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("SetPurchaseOrderLineScheduleV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<SetPurchaseOrderLineScheduleRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // API-11 (ALS-D10/ALS-D12): the short-delivery closure of an Approved order's general line under purchasing.orders.close —
        // the line's and its technical slices' unaccepted remainder becomes closed, with a reason; the reopening reverses it.
        group.MapPost("/{id:guid}/lines/{lineId:guid}/closure", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadCloseOrderLine,
                (body, metadata) => service.CloseOrderLineAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("ClosePurchaseOrderLineV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ClosePurchaseOrderLineRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.LineClosureState, PurchasingProblemCodesV1.LineNothingToClose, PurchaseJointClosure.Required, PurchasingRuleCodes.OrderReceiptPending,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy,
                PurchasingProblemCodesV1.LineHasAllocations)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.LineClosureOnTechnicalLine,
                PurchasingProblemCodesV1.LineClosureReasonRequired, PurchasingProblemCodesV1.LineClosureReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // F-017 §3.6: the closure together with the line's confirmed future allocations (purchase-line-closed), under
        // purchasing.orders.close and purchasing.future-allocation.release.
        group.MapPost("/{id:guid}/lines/{lineId:guid}/closure-with-allocation-release", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadCloseOrderLineWithAllocationRelease,
                (body, metadata) => service.CloseOrderLineWithAllocationReleaseAsync(id, lineId, body, metadata, cancellationToken),
                cancellationToken))
            .WithName("ClosePurchaseOrderLineWithAllocationReleaseV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ClosePurchaseOrderLineWithAllocationReleaseRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.LineClosureState, PurchasingProblemCodesV1.LineNothingToClose, PurchaseJointClosure.Required, PurchasingRuleCodes.OrderReceiptPending,
                PurchasingProblemCodesV1.SameKeyPayloadMismatch, PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy,
                PurchasingProblemCodesV1.FutureAllocationSetChanged, PurchasingProblemCodesV1.FutureAllocationVersionConflict,
                PurchasingProblemCodesV1.FutureAllocationState)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.LineClosureOnTechnicalLine,
                PurchasingProblemCodesV1.LineClosureReasonRequired, PurchasingProblemCodesV1.LineClosureReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/reopening", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, PurchasingJson.ReadReopenOrderLine,
                (body, metadata) => service.ReopenOrderLineAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("ReopenPurchaseOrderLineV1")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ReopenPurchaseOrderLineRequest>("application/json")
            .Produces<PurchaseOrderResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchasingProblemCodesV1.VersionConflict, PurchasingProblemCodesV1.OrderState,
                PurchasingProblemCodesV1.LineClosureState, PurchaseJointClosure.NotReopened, PurchasingProblemCodesV1.SameKeyPayloadMismatch,
                PurchasingProblemCodesV1.ConcurrentChange, PurchasingProblemCodesV1.LineBusy)
            .ProducesErpUnprocessableEntity("validation_failed", PurchasingProblemCodesV1.LineClosureOnTechnicalLine,
                PurchasingProblemCodesV1.LineReopenReasonRequired, PurchasingProblemCodesV1.LineReopenReasonTooLong)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // ALS-D94 / ALS-D81 (F-027): the line's delivery schedule history — every recorded revision, oldest first, with who recorded
        // it and when; read only under purchasing.orders.read. The last revision is the detail's current schedule.
        group.MapGet("/{id:guid}/lines/{lineId:guid}/schedule-history", async (Guid id, Guid lineId, HttpContext httpContext,
            [FromServices] IPurchasingService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetOrderLineScheduleHistoryAsync(id, lineId, cancellationToken), PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetPurchaseOrderLineScheduleHistoryV1")
            .Produces<PurchaseOrderLineScheduleHistoryView>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/goods-receipts", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] IPurchaseGoodsReceiptServiceV1 service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            CreateAsync(httpContext, correlation, PurchaseGoodsReceiptJsonV1.Read,
                (body, metadata) => service.RecordGoodsReceiptAsync(id, lineId, body, metadata, cancellationToken),
                response => $"{OrdersPath}/{response.Receipt.PurchaseOrderId:D}/goods-receipts", cancellationToken))
            .WithName("RecordPurchaseGoodsReceiptV1")
            .WithIdempotencyContract(PurchasingApiV1.CreatedStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordPurchaseGoodsReceiptV1>("application/json")
            .Produces<PurchaseGoodsReceiptResponseV1>(PurchasingApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid,
                InventoryGoodsReceiptCodesV1.InvalidRequest, InventoryGoodsReceiptCodesV1.InvalidVersion,
                InventoryGoodsReceiptCodesV1.InvalidQuantity, PurchaseGoodsReceiptCodesV1.PieceCountInvalid,
                PurchaseGoodsReceiptCodesV1.PieceCountRequired, PurchaseGoodsReceiptCodesV1.PieceCountNotExpected,
                PurchaseAcceptanceParticipantCodes.MeasuredKilogramsMismatch)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(PurchaseGoodsReceiptCodesV1.TheoreticalKilogramsMissing,
                PurchaseReceiptOverdeliveryCodesV1.ApprovalRequired, GoodsReceiptOverdeliveryRuleCodes.PolicyMissing,
                GoodsReceiptOverdeliveryRuleCodes.SliceUnknown, GoodsReceiptOverdeliveryRuleCodes.SliceStale,
                GoodsReceiptOverdeliveryRuleCodes.SliceConsumed,
                PurchaseAcceptanceParticipantCodes.OrderVersionConflict,
                PurchaseAcceptanceParticipantCodes.ProductVersionConflict,
                PurchaseAcceptanceParticipantCodes.OrderStateConflict,
                PurchaseAcceptanceParticipantCodes.QuantityExceedsRemaining,
                PurchaseAcceptanceParticipantCodes.IdempotencyConflict,
                PurchaseAcceptanceParticipantCodes.ConcurrentChange,
                PurchaseAcceptanceParticipantCodes.LineBusy,
                SalesOrderLineSerializationLockContractV1.BusyCode,
                InventoryGoodsReceiptCodesV1.LabelAlreadyRegistered,
                InventoryGoodsReceiptCodesV1.LotOrLabelConflict,
                InventoryGoodsReceiptCodesV1.IdempotencyConflict,
                InventoryGoodsReceiptCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity(PurchaseGoodsReceiptCodesV1.CostClassUnavailable)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}/lines/{lineId:guid}/goods-receipt-options", async (Guid id, Guid lineId,
            HttpContext httpContext, [FromServices] IPurchaseGoodsReceiptServiceV1 service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try { return Results.Json(await service.GetGoodsReceiptOptionsAsync(id, lineId, cancellationToken), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(httpContext, exception, correlation); }
        })
            .WithName("GetPurchaseGoodsReceiptOptionsV1")
            .Produces<PurchaseGoodsReceiptOptionsV1>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}/goods-receipts/{acceptanceId:guid}/quantity-comparison", async (Guid id,
            Guid acceptanceId, HttpContext httpContext,
            [FromServices] IPurchaseGoodsReceiptQuantityComparisonServiceV1 service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(
                    await service.GetGoodsReceiptQuantityComparisonAsync(id, acceptanceId, cancellationToken),
                    PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception) { return Problem(httpContext, exception, correlation); }
        })
            .WithName("GetPurchaseGoodsReceiptQuantityComparisonV1")
            .Produces<PurchaseGoodsReceiptQuantityComparisonV1>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}/goods-receipts/{acceptanceId:guid}", async (Guid id, Guid acceptanceId,
            HttpContext httpContext, [FromServices] IPurchaseGoodsReceiptServiceV1 service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count != 0)
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            try
            {
                return Results.Json(await service.GetGoodsReceiptAsync(id, acceptanceId, cancellationToken),
                    PurchasingJson.Options);
            }
            catch (PurchasingServiceException exception) { return Problem(httpContext, exception, correlation); }
        })
            .WithName("GetPurchaseGoodsReceiptV1")
            .Produces<PurchaseGoodsReceiptDetailV1>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}/goods-receipts", async (Guid id, [FromQuery] int? limit, HttpContext httpContext,
            [FromServices] IPurchaseGoodsReceiptServiceV1 service, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try { return Results.Json(await service.GetGoodsReceiptsAsync(id, limit ?? 100, cancellationToken), PurchasingJson.Options); }
            catch (PurchasingServiceException exception) { return Problem(httpContext, exception, correlation); }
        })
            .WithName("GetPurchaseGoodsReceiptsV1")
            .Produces<PurchaseGoodsReceiptPageV1>()
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        MapGoodsReceiptBatches(group);
        MapSupplierReturns(group);
        MapReceiptReversals(group);
        MapReceiptReversalBatches(group);
    }

    private static bool IsListQueryValid(HttpContext httpContext, HashSet<string> allowedNames, int? pageSize, string? cursor, string? status,
        Guid? supplierPartyId = null) =>
        httpContext.Request.Query.All(pair => allowedNames.Contains(pair.Key) && pair.Value.Count == 1)
        && pageSize is null or (>= 1 and <= 100) && !(cursor?.Length > MaximumCursorLength)
        && status is not { Length: 0 or > MaximumStatusLength } && supplierPartyId != Guid.Empty;

    private static async Task<IResult> CreateAsync<TBody, TResponse>(HttpContext httpContext, ICorrelationContext correlation, Func<string, TBody> read,
        Func<TBody, PurchasingCommandMetadata, Task<TResponse>> command, Func<TResponse, string> locationPath, CancellationToken cancellationToken)
        where TBody : class
        where TResponse : class
    {
        SetPrivateNoStore(httpContext.Response);
        if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
        {
            return Problem(StatusCodes.Status400BadRequest, PurchasingProblemCodesV1.CommandMetadataInvalid, correlation);
        }

        if (!httpContext.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        TBody body;
        try
        {
            body = read(await ReadBodyAsync(httpContext, cancellationToken));
        }
        catch (JsonException)
        {
            return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
        }

        try
        {
            var response = await command(body, Metadata(idempotencyKey, correlation));
            if (IsReplay(response))
            {
                ApplyReplayHeaders(httpContext, OriginalCorrelationOf(response));
            }

            httpContext.Response.Headers.Location =
                $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{httpContext.Request.PathBase}{locationPath(response)}";
            return Results.Json(response, PurchasingJson.Options, statusCode: PurchasingApiV1.CreatedStatus);
        }
        catch (PurchasingServiceException exception)
        {
            return Problem(httpContext, exception, correlation);
        }
    }

    private static async Task<IResult> MutateAsync<TBody, TResponse>(HttpContext httpContext, ICorrelationContext correlation, Func<string, TBody> read,
        Func<TBody, PurchasingCommandMetadata, Task<TResponse>> command, CancellationToken cancellationToken)
        where TBody : class
        where TResponse : class
    {
        SetPrivateNoStore(httpContext.Response);
        if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
        {
            return Problem(StatusCodes.Status400BadRequest, PurchasingProblemCodesV1.CommandMetadataInvalid, correlation);
        }

        if (!httpContext.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        TBody body;
        try
        {
            body = read(await ReadBodyAsync(httpContext, cancellationToken));
        }
        catch (JsonException)
        {
            return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
        }

        try
        {
            var response = await command(body, Metadata(idempotencyKey, correlation));
            if (IsReplay(response))
            {
                ApplyReplayHeaders(httpContext, OriginalCorrelationOf(response));
            }

            return Results.Json(response, PurchasingJson.Options, statusCode: PurchasingApiV1.MutationStatus);
        }
        catch (PurchasingServiceException exception)
        {
            return Problem(httpContext, exception, correlation);
        }
    }

    private static bool IsReplay(object response) => response switch
    {
        PurchaseRequestResponse request => request.IsReplay,
        PurchaseOrderResponse order => order.IsReplay,
        PurchaseUnorderedAcceptanceWriteV1 unordered => unordered.IsReplay,
        PurchaseIncomingInvoiceCommandResponseV1 invoice => invoice.IsReplay,
        PurchaseInvoiceWeightShareCommandResponseV1 weight => weight.IsReplay,
        PurchaseJointClosureResponseV1 closure => closure.IsReplay,
        PurchaseSupplierReturnInvoiceCommandResponseV1 returnInvoice => returnInvoice.IsReplay,
        PurchaseInvoiceImportReservationResultV1 reservation => reservation.IsReplay,
        PurchaseFutureAllocationReleaseResponse release => release.IsReplay,
        PurchaseGoodsReceiptResponseV1 receipt => receipt.IsReplay,
        PurchaseGoodsReceiptBatchResponseV1 batch => batch.IsReplay,
        PurchaseSupplierReturnResponseV1 supplierReturn => supplierReturn.IsReplay,
        PurchaseReceiptReversalResponseV1 reversal => reversal.Purchase.IsReplay,
        PurchaseReceiptReversalBatchResponseV1 batch => batch.IsReplay,
        _ => false,
    };

    private static string OriginalCorrelationOf(object response) => response switch
    {
        PurchaseRequestResponse request => request.OriginalCorrelationId,
        PurchaseOrderResponse order => order.OriginalCorrelationId,
        PurchaseUnorderedAcceptanceWriteV1 unordered => unordered.OriginalCorrelationId,
        PurchaseIncomingInvoiceCommandResponseV1 invoice => invoice.OriginalCorrelationId,
        PurchaseInvoiceWeightShareCommandResponseV1 weight => weight.OriginalCorrelationId,
        PurchaseJointClosureResponseV1 closure => closure.OriginalCorrelationId,
        PurchaseSupplierReturnInvoiceCommandResponseV1 returnInvoice => returnInvoice.OriginalCorrelationId,
        PurchaseInvoiceImportReservationResultV1 reservation => reservation.OriginalCorrelationId,
        PurchaseFutureAllocationReleaseResponse release => release.OriginalCorrelationId,
        PurchaseGoodsReceiptResponseV1 receipt => receipt.OriginalCorrelationId,
        PurchaseGoodsReceiptBatchResponseV1 batch => batch.OriginalCorrelationId,
        PurchaseSupplierReturnResponseV1 supplierReturn => supplierReturn.OriginalCorrelationId,
        PurchaseReceiptReversalResponseV1 reversal => reversal.Purchase.OriginalCorrelationId,
        PurchaseReceiptReversalBatchResponseV1 batch => batch.OriginalCorrelationId,
        _ => throw new InvalidOperationException("Replay without its original correlation."),
    };

    private static async Task<string> ReadBodyAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static PurchasingCommandMetadata Metadata(string idempotencyKey, ICorrelationContext correlation) =>
        new(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow);

    /// <summary>Exactly one Idempotency-Key: non-blank, canonical, at most 128 characters, no comma.</summary>
    private static bool TryReadIdempotencyKey(IHeaderDictionary headers, out string idempotencyKey)
    {
        idempotencyKey = string.Empty;
        if (!headers.TryGetValue(IdempotencyHeaderName, out var values) || values.Count != 1 || values[0] is not { } value
            || string.IsNullOrWhiteSpace(value) || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Length > MaximumIdempotencyKeyLength || value.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        idempotencyKey = value;
        return true;
    }

    private static void ApplyReplayHeaders(HttpContext httpContext, string originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>Platform 401/403/404 and every 503 stay code-less (the platform writer's public code); every other status carries its code and errors.</summary>
    private static IResult Problem(HttpContext httpContext, PurchasingServiceException exception, ICorrelationContext correlation)
    {
        if (exception.IsReplay)
        {
            ApplyReplayHeaders(httpContext, exception.OriginalCorrelationId
                ?? throw new InvalidOperationException("Replayed refusal without its original correlation."));
        }

        if (exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound
            or StatusCodes.Status503ServiceUnavailable)
        {
            return Results.Problem(statusCode: exception.Status);
        }

        var extensions = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null,
        };
        if (exception.Errors.Count > 0)
        {
            extensions["errors"] = exception.Errors;
        }

        // Only texts written for the reader leave the host: Inventory's own sentence, and the receipt a supplier change, a cancellation or a closure waits for.
        var detail = exception.Code is PurchaseOrder.SupplierRevisionReceiptPending or PurchasingRuleCodes.OrderReceiptPending ? exception.Detail
            : InventoryRuntime.InventoryPhysicalStockRefusalProblem.Apply(exception.Status, exception, extensions, exception.Detail);
        return Results.Problem(statusCode: exception.Status, detail: detail, extensions: extensions);
    }

    private static IResult Problem(int statusCode, string code, ICorrelationContext correlation) => Results.Problem(statusCode: statusCode,
        extensions: new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null });

    private static void SetPrivateNoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "private, no-store";
        response.Headers.Pragma = "no-cache";
    }
}

/// <summary>
/// The Cari owner's answer for the order's supplier (<see cref="IPurchasingPartyAccountPortV1"/>), over the
/// authorized Counterparty party read, exactly as the Sales and Logistics party ports: Denied when the server
/// context is not the request's, NotFound when the party or the account is not the owner's in this company;
/// the account's Supplier role flag is the owner's stored value. PROPOSAL for the central writer (CARİ), who
/// adopts or rewrites it and is its single writer from the central step on.
/// </summary>
public sealed class CounterpartyPurchasingPartyAccountPortV1(ICompanyContext companyContext, ICurrentUser currentUser,
    ICounterpartyReadService counterparties) : IPurchasingPartyAccountPortV1, IPurchasingPartyAccountPortV2
{
    public async Task<PurchasingPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default)
    {
        var result = await ReadV2Async(partyId, companyAccountId, cancellationToken);
        return new(result.Outcome, result.Account is { } account
            ? new(account.PartyId, account.CompanyAccountId, account.CompanyId, account.PartyIsActive,
                account.AccountIsActive, account.AccountHasSupplierRole, account.PartyVersion, account.AccountVersion) : null);
    }

    Task<PurchasingPartyAccountAnswerV2> IPurchasingPartyAccountPortV2.GetAuthorizedAsync(Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken) => ReadV2Async(partyId, companyAccountId, cancellationToken);

    private async Task<PurchasingPartyAccountAnswerV2> ReadV2Async(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent() || partyId == Guid.Empty || companyAccountId == Guid.Empty)
        {
            return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.Denied, null);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        CounterpartyDetailView? party;
        try
        {
            party = await counterparties.GetAuthorizedPartyAsync(partyId, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.Denied, null);
        }

        // The owner answered for the context captured before the await — the company AND the actor;
        // a changed context releases nothing. IsCurrent() alone is not enough: it re-checks the
        // CURRENT actor, so a swap to another actor with access to the same company would pass it.
        if (!IsCurrent() || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
        {
            return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.Denied, null);
        }

        if (party is null || party.Id != partyId)
        {
            return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.NotFound, null);
        }

        var accounts = party.CompanyAccounts.Where(account => account.Id == companyAccountId && account.CompanyId == companyId).ToArray();
        if (accounts.Length != 1)
        {
            return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.NotFound, null);
        }

        var account = accounts[0];
        return new PurchasingPartyAccountAnswerV2(PurchasingPartyAccountOutcomeV1.Found, new PurchasingPartyAccountV2(party.Id, account.Id, account.CompanyId,
            party.IsActive, account.IsActive, account.Roles.HasFlag(PartyRole.Supplier), account.Roles.HasFlag(PartyRole.Tolling), party.Version, account.Version));
    }

    private bool IsCurrent() =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId) && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && currentUser.CanAccessCompany(companyContext.CompanyId);
}
