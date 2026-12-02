using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.Errors;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>Derived pending owner controls in Work's information view. No approval catalogue, SLA, assigned task or mutation.</summary>
public sealed record AccountingCorrectionFollowUpsWorkV1(Guid CompanyId,
    IReadOnlyList<AccountingFiscalCorrectionExternalFollowUpV1> Items, int? NextOffset);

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
        endpoints.MapGet("/api/v1/work/accounting-correction-follow-ups", async (int? offset, HttpContext http,
            ICompanyContext company, AccountingFiscalCorrectionServiceV1 owner, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.Pragma = "no-cache";
            static IResult Error(int status, string code) => Results.Problem(statusCode: status,
                extensions: new Dictionary<string, object?> { ["code"] = code });
            if (http.Request.Query.Any(x => x.Key != "offset" || x.Value.Count != 1) || offset is < 0 or > 10000)
                return Error(400, AccountingApiCodes.RequestInvalid);
            var capturedCompany = company.CompanyId;
            try
            {
                var result = await owner.ExternalFollowUpsAsync(offset ?? 0, token);
                if (!company.IsResolved || company.CompanyId != capturedCompany || capturedCompany == Guid.Empty)
                    return Error(403, ErpProblemCodes.Forbidden);
                return result.Status switch
                {
                    AccountingApiStatus.Ok when result.Resource is { } page => Results.Ok(
                        new AccountingCorrectionFollowUpsWorkV1(capturedCompany, page.Items, page.NextOffset)),
                    AccountingApiStatus.Denied => Error(403, ErpProblemCodes.Forbidden),
                    AccountingApiStatus.Invalid => Error(400, AccountingApiCodes.RequestInvalid),
                    AccountingApiStatus.Conflict when result.Code == AccountingStoreCodes.ConcurrentChange =>
                        Error(409, AccountingStoreCodes.ConcurrentChange),
                    _ => Error(503, ErpProblemCodes.ServiceUnavailable),
                };
            }
            catch (Exception error) when (error is not OperationCanceledException)
            { return Error(503, ErpProblemCodes.ServiceUnavailable); }
        }).WithName("GetWorkAccountingCorrectionFollowUpsV1").WithTags("Work")
          .RequireAuthorization(AccountingFiscalCorrectionRulesV1.PreparePermission).RequireCompanyContext()
          .WithMetadata(new PrivateNoStoreOnAuthorizationFailureMetadata())
          .Produces<AccountingCorrectionFollowUpsWorkV1>().ProducesErpAuthenticatedProblems()
          .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsEmptyErpBadRequestBody()
          .ProducesErpConflict(AccountingStoreCodes.ConcurrentChange).ProducesErpServiceUnavailable();
        return endpoints;
    }
}
