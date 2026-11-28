using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    internal const string BaseTransferPathV2 = "/api/v2/inventory/transfers";
    internal const string BaseReceiptDocumentPathV2 = "/api/v2/inventory/transfer-receipt-documents";

    /// <summary>Typed base-unit transport only. Existing native commands retain authority, quantity/profile proof,
    /// destination, dispatch confirmation, idempotency and transaction fences. V1 kilogram transport is unchanged.</summary>
    public static IEndpointRouteBuilder MapInventoryTransferBaseV2Endpoints(this IEndpointRouteBuilder endpoints)
    {
        var transfers = endpoints.MapGroup(BaseTransferPathV2).WithTags("Inventory")
            .RequireCompanyContext().WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata());
        transfers.MapGet("/{transferId:guid}", async (Guid transferId, HttpContext context,
            IInventoryTransferCommandV2 owner, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0)
                return OpeningProblem(400, InventoryTransferCodesV1.ValidationFailed, correlation);
            try { return Results.Json(await owner.GetBaseAsync(transferId, token), TransferJson); }
            catch (InventoryTransferException error)
            {
                return Results.Problem(statusCode: error.Status is 401 or 403 or 404 ? error.Status : 503);
            }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite).WithName("GetInventoryTransferV2")
            .Produces<InventoryTransferViewV2>().ProducesErpBadRequest(InventoryTransferCodesV1.ValidationFailed)
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        BaseTransferCommand(transfers.MapPost("", async (HttpContext context, IInventoryTransferCommandV2 owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<PlanInventoryTransferV2>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                return BaseTransferResult(context, await owner.PlanBaseAsync(read.Request!,
                    StockCountTransport(user, correlation, read.Key, InventoryPermissionManifestV1.StockTransferWrite), token));
            }
            catch (InventoryTransferException error) { return TransferProblem(context, error, correlation, InventoryTransferHttpCodes.Plan); }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite).WithName("PlanInventoryTransferV2")
            .Accepts<PlanInventoryTransferV2>("application/json"), InventoryTransferHttpCodes.Plan);

        BaseTransferCommand(transfers.MapPost("/{transferId:guid}/dispatch", async (Guid transferId, HttpContext context,
            IInventoryTransferCommandV2 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<DispatchInventoryTransferV1>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                return BaseTransferResult(context, await owner.DispatchBaseAsync(transferId, read.Request!,
                    StockCountTransport(user, correlation, read.Key, InventoryPermissionManifestV1.StockTransferWrite), token));
            }
            catch (InventoryTransferException error) { return TransferProblem(context, error, correlation, InventoryTransferHttpCodes.Dispatch); }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite).WithName("DispatchInventoryTransferV2")
            .Accepts<DispatchInventoryTransferV1>("application/json"), InventoryTransferHttpCodes.Dispatch, recordedRefusal: true);

        BaseTransferCommand(transfers.MapPost("/{transferId:guid}/cancel-dispatch", async (Guid transferId, HttpContext context,
            IInventoryTransferCommandV2 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<CancelInventoryTransferDispatchV1>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                return BaseTransferResult(context, await owner.CancelBaseDispatchAsync(transferId, read.Request!,
                    StockCountTransport(user, correlation, read.Key, InventoryPermissionManifestV1.StockTransferCancel), token));
            }
            catch (InventoryTransferException error) { return TransferProblem(context, error, correlation, InventoryTransferHttpCodes.CancelDispatch); }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferCancel).WithName("CancelInventoryTransferDispatchV2")
            .Accepts<CancelInventoryTransferDispatchV1>("application/json"), InventoryTransferHttpCodes.CancelDispatch, recordedRefusal: true);

        BaseTransferCommand(transfers.MapPost("/{transferId:guid}/receive-lines/{lineId:guid}", async (Guid transferId, Guid lineId,
            HttpContext context, IInventoryTransferCommandV2 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<AcceptInventoryTransferLineV2>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                return BaseTransferResult(context, await owner.AcceptBaseAsync(transferId, lineId, read.Request!,
                    StockCountTransport(user, correlation, read.Key, InventoryPermissionManifestV1.StockTransferWrite), token));
            }
            catch (InventoryTransferException error) { return TransferProblem(context, error, correlation, InventoryTransferHttpCodes.ReceiveLine); }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite).WithName("AcceptInventoryTransferLineV2")
            .Accepts<AcceptInventoryTransferLineV2>("application/json"), InventoryTransferHttpCodes.ReceiveLine);

        var reverseCodes = InventoryTransferReverseHttpCodes.Reverse;
        transfers.MapPost("/{transferId:guid}/reverse", async (Guid transferId, HttpContext context,
            IInventoryTransferCommandV2 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<ReverseInventoryTransferV2>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                var result = await owner.ReverseBaseAsync(transferId, read.Request!, StockCountTransport(user, correlation, read.Key,
                    InventoryPermissionManifestV1.StockTransferWrite), token);
                if (result.IsReplay) ApplyReplayHeaders(context, result.OriginalCorrelationId);
                return Results.Json(new InventoryTransferReverseResponseV2(result.Transfer, result.Reversal), TransferJson,
                    statusCode: result.IsReplay ? 200 : 201);
            }
            catch (InventoryTransferException error) { return TransferProblem(context, error, correlation, reverseCodes); }
        }).RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite).WithName("ReverseInventoryTransferV2")
            .WithIdempotencyContract(200).Accepts<ReverseInventoryTransferV2>("application/json")
            .Produces<InventoryTransferReverseResponseV2>(201).Produces<InventoryTransferReverseResponseV2>()
            .ProducesErpBadRequest([.. reverseCodes.Status400.Order(StringComparer.Ordinal)]).ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict([.. reverseCodes.Status409.Order(StringComparer.Ordinal)])
            .ProducesErpUnprocessableEntity([.. reverseCodes.Status422.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        var documents = endpoints.MapGroup(BaseReceiptDocumentPathV2).WithTags("Inventory")
            .RequireCompanyContext().RequireAuthorization(InventoryPermissionManifestV1.StockTransferWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata());
        documents.MapGet("/{documentId:guid}", async (Guid documentId, HttpContext context,
            IInventoryTransferReceiptDocumentsV2 owner, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Count != 0) return ReceiptDocumentProblem(new(400, InventoryTransferReceiptDocumentV1.Invalid));
            try
            {
                var result = await owner.ReadBaseAsync(documentId, token);
                return result is null ? Results.Problem(statusCode: 404) : Results.Ok(result);
            }
            catch (InventoryTransferException error) { return ReceiptDocumentProblem(error); }
        }).WithName("GetInventoryTransferReceiptDocumentV2").Produces<InventoryTransferReceiptDocumentViewV2>()
            .ProducesErpBadRequest(InventoryTransferReceiptDocumentV1.Invalid).ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryTransferReceiptDocumentV1.VersionConflict, InventoryTransferReceiptDocumentV1.BindingConflict,
                InventoryTransferCodesV1.TransferVersionConflict, InventoryTransferCodesV1.TransferStateConflict, InventoryTransferCodesV1.IdempotencyConflict)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        documents.MapGet("/by-transfer/{transferId:guid}", async (Guid transferId, HttpContext context,
            IInventoryTransferReceiptDocumentsV2 owner, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            if (context.Request.Query.Any(pair => pair.Key != "cursor" || pair.Value.Count != 1)
                || context.Request.Query.TryGetValue("cursor", out var supplied) && string.IsNullOrWhiteSpace(supplied[0]))
                return ReceiptDocumentProblem(new(400, InventoryTransferReceiptDocumentV1.Invalid));
            var cursor = context.Request.Query.TryGetValue("cursor", out var values) ? values[0] : null;
            try { return Results.Ok(await owner.ListBaseAsync(transferId, cursor, token)); }
            catch (InventoryTransferException error) { return ReceiptDocumentProblem(error); }
        }).WithName("ListInventoryTransferReceiptDocumentsV2").Produces<InventoryTransferReceiptDocumentsV2>()
            .ProducesErpBadRequest(InventoryTransferReceiptDocumentV1.Invalid).ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryTransferReceiptDocumentV1.VersionConflict, InventoryTransferReceiptDocumentV1.BindingConflict,
                InventoryTransferCodesV1.TransferVersionConflict, InventoryTransferCodesV1.TransferStateConflict, InventoryTransferCodesV1.IdempotencyConflict)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        BaseReceiptDocumentCommand(documents.MapPost("", async (HttpContext context, IInventoryTransferReceiptDocumentsV2 owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<CreateInventoryTransferReceiptDocumentV2>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                var result = await owner.CreateBaseAsync(read.Request!, StockCountTransport(user, correlation, read.Key,
                    InventoryPermissionManifestV1.StockTransferWrite), token);
                return BaseReceiptDocumentResult(context, result, created: true);
            }
            catch (InventoryTransferException error) { return ReceiptDocumentProblem(error); }
        }).WithName("CreateInventoryTransferReceiptDocumentV2").Accepts<CreateInventoryTransferReceiptDocumentV2>("application/json"), created: true);
        BaseReceiptDocumentCommand(documents.MapPost("/{documentId:guid}/finalize", async (Guid documentId, HttpContext context,
            IInventoryTransferReceiptDocumentsV2 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(context.Response);
            var read = await ReadTransferBodyAsync<FinalizeInventoryTransferReceiptDocumentV1>(context, correlation, token);
            if (read.Problem is not null) return read.Problem;
            try
            {
                var result = await owner.FinalizeBaseAsync(documentId, read.Request!, StockCountTransport(user, correlation, read.Key,
                    InventoryPermissionManifestV1.StockTransferWrite), token);
                return BaseReceiptDocumentResult(context, result, created: false);
            }
            catch (InventoryTransferException error) { return ReceiptDocumentProblem(error); }
        }).WithName("FinalizeInventoryTransferReceiptDocumentV2").Accepts<FinalizeInventoryTransferReceiptDocumentV1>("application/json"));
        return endpoints;
    }

    private static IResult BaseTransferResult(HttpContext context, InventoryTransferResultV2 result)
    {
        if (result.IsReplay) ApplyReplayHeaders(context, result.OriginalCorrelationId);
        return Results.Json(result.Transfer, TransferJson, statusCode: result.IsReplay ? 200 : 201);
    }

    private static IResult BaseReceiptDocumentResult(HttpContext context, InventoryTransferReceiptDocumentResultV2 result, bool created)
    {
        if (result.IsReplay) ApplyReplayHeaders(context, result.OriginalCorrelationId);
        return Results.Json(result, TransferJson, statusCode: created && !result.IsReplay ? 201 : 200);
    }

    private static RouteHandlerBuilder BaseTransferCommand(RouteHandlerBuilder route, InventoryTransferHttpCodes.Operation codes,
        bool recordedRefusal = false)
    {
        if (recordedRefusal) route.WithIdempotencyContract(200, 409);
        else route.WithIdempotencyContract(200);
        route.Produces<InventoryTransferViewV2>(201).Produces<InventoryTransferViewV2>()
            .ProducesErpBadRequest([.. codes.Status400.Order(StringComparer.Ordinal)]).ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict([.. codes.Status409.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        if (codes.Status422.Count > 0) route.ProducesErpUnprocessableEntity([.. codes.Status422.Order(StringComparer.Ordinal)]);
        return route;
    }

    private static RouteHandlerBuilder BaseReceiptDocumentCommand(RouteHandlerBuilder route, bool created = false)
    {
        if (created) route.Produces<InventoryTransferReceiptDocumentResultV2>(201);
        return route.WithIdempotencyContract(200).Produces<InventoryTransferReceiptDocumentResultV2>()
            .ProducesErpBadRequest(InventoryTransferReceiptDocumentV1.Invalid, InventoryTransferCodesV1.ValidationFailed)
            .AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound().ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(InventoryTransferReceiptDocumentV1.VersionConflict, InventoryTransferReceiptDocumentV1.BindingConflict,
                InventoryTransferCodesV1.TransferVersionConflict, InventoryTransferCodesV1.TransferStateConflict, InventoryTransferCodesV1.IdempotencyConflict)
            .ProducesErpUnprocessableEntity(InventoryTransferReceiptCodesV1.OverageReasonRequired, InventoryTransferReceiptCodesV1.OverageReasonNotAllowed)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}

/// <summary>New reverse plan and its exact original acceptance linkage; replay metadata remains in HTTP headers.</summary>
public sealed record InventoryTransferReverseResponseV2(InventoryTransferViewV2 Transfer, InventoryTransferReversalLinkViewV2 Reversal);
