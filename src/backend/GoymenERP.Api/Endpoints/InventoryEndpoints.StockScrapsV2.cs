using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
namespace GoymenERP.Api.Endpoints;
public static partial class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryStockScrapV2Endpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(InventoryStockScrapApiV2.Path, async (HttpContext http, IInventoryStockScrapCommandV1 owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            var body = await ReadStockScrapBodyAsync<RecordInventoryStockScrapV2>(http, correlation, token);
            if (body.Problem is not null) return body.Problem;
            try { return BaseScrapResult(http, await owner.RecordBaseAsync(body.Request!, StockCountTransport(user, correlation, body.Key, ErpPermissions.InventoryStockScrapRecord), token)); }
            catch (InventoryStockScrapException error) { return StockScrapProblem(error, correlation, InventoryStockScrapHttpCodesV1.RecordStatus404Codes, InventoryStockScrapHttpCodesV1.RecordStatus409Codes); }
        }).WithName("RecordInventoryStockScrapV2").WithTags("Inventory").WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryStockScrapRecord).WithIdempotencyContract(200)
            .Accepts<RecordInventoryStockScrapV2>("application/json").Produces<InventoryStockScrapViewV2>(201).Produces<InventoryStockScrapViewV2>(200)
            .ProducesErpBadRequest([.. InventoryStockScrapHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnsupportedMediaType().ProducesErpNotFound([.. InventoryStockScrapHttpCodesV1.RecordStatus404Codes.Order(StringComparer.Ordinal)])
            .ProducesErpConflict([.. InventoryStockScrapHttpCodesV1.RecordStatus409Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable([.. InventoryStockScrapHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)]).ProducesErpAuthenticatedProblems();
        endpoints.MapPost(InventoryStockScrapApiV2.Path + "/{scrapId:guid}/decision", async (Guid scrapId, HttpContext http,
            IInventoryStockScrapCommandV1 owner, ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            var body = await ReadStockScrapBodyAsync<DecideInventoryStockScrapV1>(http, correlation, token);
            if (body.Problem is not null) return body.Problem;
            try { return BaseScrapResult(http, await owner.DecideBaseAsync(scrapId, body.Request!, StockCountTransport(user, correlation, body.Key, ErpPermissions.InventoryStockScrapApprove), token)); }
            catch (InventoryStockScrapException error) { return StockScrapProblem(error, correlation, InventoryStockScrapHttpCodesV1.DecideStatus404Codes, InventoryStockScrapHttpCodesV1.DecideStatus409Codes); }
        }).WithName("DecideInventoryStockScrapV2").WithTags("Inventory").WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryStockScrapApprove).WithIdempotencyContract(200)
            .Accepts<DecideInventoryStockScrapV1>("application/json").Produces<InventoryStockScrapViewV2>(201).Produces<InventoryStockScrapViewV2>(200)
            .ProducesErpBadRequest([.. InventoryStockScrapHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)])
            .ProducesErpUnsupportedMediaType().ProducesErpNotFound([.. InventoryStockScrapHttpCodesV1.DecideStatus404Codes.Order(StringComparer.Ordinal)])
            .ProducesErpConflict([.. InventoryStockScrapHttpCodesV1.DecideStatus409Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable([.. InventoryStockScrapHttpCodesV1.Status503Codes.Order(StringComparer.Ordinal)]).ProducesErpAuthenticatedProblems();
        endpoints.MapGet(InventoryStockScrapApiV2.LabelPath, async (Guid labelId, HttpContext http, IInventoryStockScrapQueryV1 owner, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Results.Problem(statusCode: 400);
            try { return Results.Json(await owner.GetBaseAsync(labelId, token), StockCountJson); }
            catch (InventoryStockScrapException error) { return error.Status is 401 or 403 or 404 ? Results.Problem(statusCode: error.Status)
                : LabelDetailProblem(503, InventoryStockScrapCodesV1.Unavailable); }
        }).WithName("GetInventoryLabelStockScrapsV2").WithTags("Inventory").WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead)
            .Produces<InventoryLabelStockScrapsV2>().ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable(InventoryStockScrapCodesV1.Unavailable).ProducesErpAuthenticatedProblems();
        return endpoints;
    }
    private static IResult BaseScrapResult(HttpContext http, InventoryStockScrapResultV2 result)
    { if (result.IsReplay) ApplyReplayHeaders(http, result.OriginalCorrelationId); return Results.Json(result.Scrap, StockCountJson, statusCode: result.IsReplay ? 200 : 201); }
}
