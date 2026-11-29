using GoymenERP.Api.OpenApi;
using GoymenERP.Api.OrganizationRuntime;

namespace GoymenERP.Api.Endpoints;

public static partial class OrganizationEndpoints
{
    private static void MapCompanySetupStatus(RouteGroupBuilder group)
    {
        group.MapGet("/company-setup/status", async (HttpContext context, CompanySetupStatusReaderV1 reader,
            CancellationToken cancellationToken) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var values = context.Request.Query;
            if (values.Keys.Any(key => key != "pageIndex") || values["pageIndex"].Count > 1
                || !int.TryParse(values["pageIndex"].FirstOrDefault() ?? "0",
                    System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var pageIndex)
                || pageIndex < 0 || pageIndex > int.MaxValue / 25) return Results.Problem(statusCode: 400);
            try { return Results.Ok(await reader.ReadAsync(pageIndex, cancellationToken)); }
            catch (UnauthorizedAccessException) { return Results.Problem(statusCode: 403); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception) { return Results.Problem(statusCode: 503); }
        }).WithName("GetCompanySetupStatusV1").Produces<CompanySetupStatusV1>()
            .ProducesErpBadRequest().AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}
