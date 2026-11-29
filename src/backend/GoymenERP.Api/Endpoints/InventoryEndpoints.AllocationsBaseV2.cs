using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class InventoryEndpoints
{
    public const string PhysicalAllocationsBasePathV2 = "/api/v2/inventory/physical-allocations";
    public static IEndpointRouteBuilder MapInventoryPhysicalAllocationV2Endpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(PhysicalAllocationsBasePathV2, (HttpContext http, InventoryPhysicalAllocationHostService owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
            ExecuteBaseAllocationEndpoint<CreateInventoryPhysicalAllocationRequestV2>(http, user, correlation, BaseAllocationOperation.Create,
                async (request, metadata) => { var result = await owner.CreateBaseAsync(request, metadata, token); return new(result.Allocation, result.IsReplay, result.OriginalCorrelationId); }, token))
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("CreateInventoryPhysicalAllocationV2").WithTags("Inventory").WithIdempotencyContract(200)
            .Accepts<CreateInventoryPhysicalAllocationRequestV2>("application/json").Produces<InventoryPhysicalAllocationViewV2>(201).Produces<InventoryPhysicalAllocationViewV2>(200)
            .ProducesErpBadRequest([.. InventoryPhysicalAllocationHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)]).ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryPhysicalAllocationHttpCodesV1.CreateStatus409Codes.Order(StringComparer.Ordinal)]).ProducesErpUnprocessableEntity([.. InventoryPhysicalAllocationHttpCodesV1.CreateStatus422Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        endpoints.MapPost(PhysicalAllocationsBasePathV2 + "/{allocationId:guid}/release", (Guid allocationId, HttpContext http, InventoryPhysicalAllocationHostService owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
            ExecuteBaseAllocationEndpoint<ReleasePhysicalAllocationV1>(http, user, correlation, BaseAllocationOperation.Release,
                async (request, metadata) => { var result = await owner.ReleaseBaseAsync(allocationId, request, metadata, token); return new(result.Allocation, result.IsReplay, result.OriginalCorrelationId); }, token))
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("ReleaseInventoryPhysicalAllocationV2").WithTags("Inventory").WithIdempotencyContract(200)
            .Accepts<ReleasePhysicalAllocationV1>("application/json").Produces<InventoryPhysicalAllocationViewV2>(200)
            .ProducesErpBadRequest([.. InventoryPhysicalAllocationHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)]).ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryPhysicalAllocationHttpCodesV1.ReleaseStatus409Codes.Order(StringComparer.Ordinal)]).ProducesErpUnprocessableEntity([.. InventoryPhysicalAllocationHttpCodesV1.ReleaseStatus422Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        endpoints.MapPost(PhysicalAllocationsBasePathV2 + "/{allocationId:guid}/change", (Guid allocationId, HttpContext http, InventoryPhysicalAllocationHostService owner,
            ICurrentUser user, ICorrelationContext correlation, CancellationToken token) =>
            ExecuteBaseAllocationEndpoint<ChangeInventoryPhysicalAllocationRequestV2>(http, user, correlation, BaseAllocationOperation.Change,
                async (request, metadata) => { var result = await owner.ChangeBaseAsync(allocationId, request, metadata, token); return new(result.Change, result.IsReplay, result.OriginalCorrelationId); }, token))
            .RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("ChangeInventoryPhysicalAllocationV2").WithTags("Inventory").WithIdempotencyContract(200)
            .Accepts<ChangeInventoryPhysicalAllocationRequestV2>("application/json").Produces<InventoryPhysicalAllocationChangeViewV2>(200)
            .ProducesErpBadRequest([.. InventoryPhysicalAllocationHttpCodesV1.Status400Codes.Order(StringComparer.Ordinal)]).ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict([.. InventoryPhysicalAllocationHttpCodesV1.ChangeStatus409Codes.Order(StringComparer.Ordinal)]).ProducesErpUnprocessableEntity([.. InventoryPhysicalAllocationHttpCodesV1.ChangeStatus422Codes.Order(StringComparer.Ordinal)])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        endpoints.MapGet(PhysicalAllocationsBasePathV2 + "/suggestions", async (Guid salesOrderId, Guid salesOrderLineId, HttpContext http, InventoryPhysicalAllocationHostService owner, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Keys.Any(key => key is not "salesOrderId" and not "salesOrderLineId")
                || !TryReadAllocationSuggestionQuery(http.Request.Query, out var orderId, out var lineId, out _))
                return PhysicalAllocationReadProblem(400, InventoryAllocationCodesV1.ValidationFailed);
            try { return Results.Ok(await owner.SuggestBaseAsync(orderId, lineId, token)); }
            catch (InventoryPhysicalAllocationHostException error) { return PhysicalAllocationReadProblem(error.Status, error.Code); }
            catch (InventoryAllocationException error)
            {
                return error.Status == 409 && error.Code == InventoryAllocationCodesV1.ConcurrentChange
                    ? PhysicalAllocationReadProblem(409, error.Code) : PhysicalAllocationReadProblem(error.Status is 401 or 403 or 404 ? error.Status : 503);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception) { return PhysicalAllocationReadProblem(503); }
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("GetInventoryPhysicalAllocationSuggestionsV2").WithTags("Inventory")
            .Produces<InventoryBaseAllocationSuggestionsV2>().ProducesErpBadRequest(InventoryAllocationCodesV1.ValidationFailed).AllowsEmptyErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryAllocationCodesV1.ConcurrentChange).ProducesErpUnprocessableEntity(InventoryAllocationCodesV1.InvalidReference)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        endpoints.MapGet(PhysicalAllocationsBasePathV2, (Guid salesOrderId, Guid salesOrderLineId, int? limit,
            HttpContext http, IInventoryPhysicalAllocationReadsV1 reads, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            return !TryReadPhysicalAllocationQuery(http.Request.Query, out var query)
                ? Task.FromResult(PhysicalAllocationReadProblem(400, InventoryPhysicalAllocationReadCodesV1.InvalidQuery))
                : ExecuteBaseAllocationRead(() => reads.SearchBaseAsync(query, token), token);
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("GetInventoryPhysicalAllocationsV2").WithTags("Inventory")
            .Produces<InventoryPhysicalAllocationReadsV2>().ProducesErpBadRequest(InventoryPhysicalAllocationReadCodesV1.InvalidQuery).AllowsEmptyErpBadRequestBody()
            .ProducesErpConflict(InventoryPhysicalAllocationReadCodesV1.ReadConflict).ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        endpoints.MapGet("/api/v2/inventory/labels/{labelId:guid}/physical-allocations", (Guid labelId, HttpContext http, IInventoryPhysicalAllocationReadsV1 reads, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            return http.Request.Query.Count != 0
                ? Task.FromResult(PhysicalAllocationReadProblem(400, InventoryPhysicalAllocationReadCodesV1.InvalidQuery))
                : ExecuteBaseAllocationRead(() => reads.ReadBaseLabelAsync(labelId, token), token);
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.InventoryPhysicalAllocationWrite)
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata()).WithName("GetInventoryLabelPhysicalAllocationsV2").WithTags("Inventory")
            .Produces<InventoryLabelPhysicalAllocationsV2>().ProducesErpBadRequest(InventoryPhysicalAllocationReadCodesV1.InvalidQuery).ProducesErpCodeLessNotFound()
            .ProducesErpConflict(InventoryPhysicalAllocationReadCodesV1.ReadConflict).ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        return endpoints;
    }
    private static async Task<IResult> ExecuteBaseAllocationRead<T>(Func<Task<T>> read, CancellationToken token)
    {
        try { return Results.Ok(await read()); }
        catch (InventoryPhysicalAllocationReadException error)
        {
            return error.StatusCode switch
            {
                401 or 403 or 404 => PhysicalAllocationReadProblem(error.StatusCode),
                400 when error.Code == InventoryPhysicalAllocationReadCodesV1.InvalidQuery => PhysicalAllocationReadProblem(400, error.Code),
                409 when error.Code == InventoryPhysicalAllocationReadCodesV1.ReadConflict => PhysicalAllocationReadProblem(409, error.Code),
                _ => PhysicalAllocationReadProblem(503),
            };
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return PhysicalAllocationReadProblem(503); }
    }
    private static async Task<IResult> ExecuteBaseAllocationEndpoint<TRequest>(HttpContext http, ICurrentUser user,
        ICorrelationContext correlation, BaseAllocationOperation operation, Func<TRequest, InventoryCommandMetadata, Task<BaseAllocationReply>> command,
        CancellationToken token) where TRequest : class
    {
        SetPrivateNoStore(http.Response);
        if (http.Request.Query.Count != 0) return AllocationProblem(400, InventoryAllocationCodesV1.ValidationFailed, correlation);
        var body = await ReadStockScrapBodyAsync<TRequest>(http, correlation, token);
        if (body.Problem is not null) return body.Problem;
        try
        {
            var result = await command(body.Request!, TransportMetadata(user, correlation, body.Key));
            if (string.IsNullOrWhiteSpace(result.OriginalCorrelationId)) return Results.Problem(statusCode: 503);
            if (result.IsReplay) ApplyReplayHeaders(http, result.OriginalCorrelationId);
            return Results.Json(result.Value, AllocationJson, statusCode: operation == BaseAllocationOperation.Create && !result.IsReplay ? 201 : 200);
        }
        catch (InventoryPhysicalAllocationHostException error) { return AllocationProblem(error.Status, error.Code, correlation); }
        catch (InventoryAllocationException error)
        {
            if (error.Status is 401 or 403) return Results.Problem(statusCode: error.Status);
            return operation == BaseAllocationOperation.Change ? ChangeAllocationProblem(error, correlation) : AllocationProblem(error, correlation, operation == BaseAllocationOperation.Create);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception) { return Results.Problem(statusCode: 503); }
    }
    private enum BaseAllocationOperation { Create, Release, Change }
    private sealed record BaseAllocationReply(object Value, bool IsReplay, string OriginalCorrelationId);
}
