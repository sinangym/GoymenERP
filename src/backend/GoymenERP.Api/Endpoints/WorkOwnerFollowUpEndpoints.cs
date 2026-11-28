using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>Derived pending owner controls in Work's information view. No approval catalogue, SLA, assigned task or mutation.</summary>
public static class WorkOwnerFollowUpEndpoints
{
    public static IEndpointRouteBuilder MapWorkOwnerFollowUpEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/work/owner-service-follow-ups", async (string? cursor, HttpContext http,
            IPurchaseUnorderedServiceFollowUpReadV1 owner, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.Pragma = "no-cache";
            if (http.Request.Query.Any(x => x.Key != "cursor" || x.Value.Count != 1)) return Results.Problem(statusCode: 400);
            try { return Results.Ok(await owner.ListMineAsync(cursor, token)); }
            catch (PurchasingServiceException error) when (error.Status is 400 or 401 or 403 or 409)
            { return Results.Problem(statusCode: error.Status); }
            catch (Exception error) when (error is not OperationCanceledException)
            { return Results.Problem(statusCode: 503); }
        }).WithName("GetMyWorkServiceOwnerFollowUpsV1").WithTags("Work").RequireAuthorization().RequireCompanyContext()
          .Produces<PurchaseUnorderedServiceFollowUpPageV1>().ProducesErpAuthenticatedProblems()
          .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessConflict().ProducesErpServiceUnavailable();
        endpoints.MapGet("/api/v1/work/owner-follow-ups", async (string? cursor, HttpContext http,
            IPurchaseUnorderedCommercialFollowUpReadV1 owner, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.Pragma = "no-cache";
            if (http.Request.Query.Any(x => x.Key != "cursor" || x.Value.Count != 1)) return Results.Problem(statusCode: 400);
            try { return Results.Ok(await owner.ListMineAsync(cursor, token)); }
            catch (PurchasingServiceException error) when (error.Status is 400 or 401 or 403 or 409)
            { return Results.Problem(statusCode: error.Status); }
            catch (Exception error) when (error is not OperationCanceledException)
            { return Results.Problem(statusCode: 503); }
        }).WithName("GetMyWorkOwnerFollowUpsV1").WithTags("Work").RequireAuthorization().RequireCompanyContext()
          .Produces<PurchaseUnorderedCommercialFollowUpPageV1>().ProducesErpAuthenticatedProblems()
          .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessConflict().ProducesErpServiceUnavailable();
        return endpoints;
    }
}
