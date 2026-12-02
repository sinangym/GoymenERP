using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Api.WorkRuntime;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static class WorkExceptionHomeEndpoints
{
    public static IEndpointRouteBuilder MapWorkExceptionHomeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/work/exception-home", async (HttpContext http,
            [FromServices] WorkExceptionHomeReadV1 reader, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.Pragma = "no-cache";
            try { return Results.Json(await reader.ReadAsync(token)); }
            catch (WorkExceptionHomeExceptionV1 exception) { return Results.Problem(statusCode: exception.Status); }
        }).WithName("GetWorkExceptionHomeV1").WithTags("Work").RequireAuthorization().RequireCompanyContext()
            .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
            .Produces<WorkExceptionHomePageV1>().ProducesErpBadRequest().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        return endpoints;
    }
}
