using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-043 (FNS-D144/D157): the supplier advance — link a supplier payment to its purchase order, list the offsets waiting
/// for accounting, approve (fully or partly) or reject one. No money moves; every refusal carries its own code so the screen
/// can say why (e.g. <c>supplier_advance_offset_foreign_currency_open</c>, <c>supplier_advance_offset_stale</c>).
/// </summary>
public static partial class FinanceEndpoints
{
    public const string SupplierAdvancesPath = "/api/v1/finance/supplier-advances";

    public static IEndpointRouteBuilder MapFinanceSupplierAdvancesV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(SupplierAdvancesPath, async (IFinanceSupplierAdvanceServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<LinkFinanceSupplierAdvanceV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            return SupplierAdvanceCommand(http, await service.LinkAsync(Context(company, user, correlation), new(key), body, token));
        }).WithName("LinkFinanceSupplierAdvanceV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<LinkFinanceSupplierAdvanceV1>("application/json").Produces<FinanceSupplierAdvanceCommandResultV1>()
            .Produces<FinanceSupplierAdvanceCommandResultV1>(409).Produces<FinanceSupplierAdvanceCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
        endpoints.MapGet(SupplierAdvancesPath + "/offsets/pending", async (IFinanceSupplierAdvanceServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var (outcome, page) = await service.PendingOffsetsAuthorizedAsync(Context(company, user, correlation), token);
            return outcome switch
            {
                ReadOutcome.Found when page is not null => Results.Ok(page),
                ReadOutcome.Denied => Results.Problem(statusCode: 403),
                _ => Results.Problem(statusCode: 503),
            };
        }).WithName("ListPendingFinanceSupplierAdvanceOffsetsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceSupplierAdvanceOffsetPageV1>().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        MapSupplierAdvanceDecision(endpoints, SupplierAdvancesPath + "/offsets/{proposalId:guid}/approval",
            "ApproveFinanceSupplierAdvanceOffsetV1", approve: true);
        MapSupplierAdvanceDecision(endpoints, SupplierAdvancesPath + "/offsets/{proposalId:guid}/rejection",
            "RejectFinanceSupplierAdvanceOffsetV1", approve: false);
        return endpoints;
    }

    private static void MapSupplierAdvanceDecision(IEndpointRouteBuilder endpoints, string route, string name, bool approve) =>
        endpoints.MapPost(route, async (Guid proposalId, IFinanceSupplierAdvanceServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<DecideFinanceSupplierAdvanceOffsetV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var context = Context(company, user, correlation);
            var result = approve
                ? await service.ApproveOffsetAsync(context, new(key), proposalId, body, token)
                : await service.RejectOffsetAsync(context, new(key), proposalId, body, token);
            return SupplierAdvanceCommand(http, result);
        }).WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<DecideFinanceSupplierAdvanceOffsetV1>("application/json").Produces<FinanceSupplierAdvanceCommandResultV1>()
            .Produces<FinanceSupplierAdvanceCommandResultV1>(409).Produces<FinanceSupplierAdvanceCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();

    private static IResult SupplierAdvanceCommand(HttpContext http, FinanceSupplierAdvanceCommandResultV1 result)
    {
        if (result.Replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            if (!string.IsNullOrWhiteSpace(result.CorrelationId))
                http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.CorrelationId;
        }
        return result.Outcome switch
        {
            CommandOutcome.Succeeded => Results.Ok(result),
            CommandOutcome.Denied => Results.Problem(statusCode: 403),
            CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => Results.Json(result, statusCode: 409),
            CommandOutcome.ValidationFailed => Results.Json(result, statusCode: 422),
            _ => Results.Problem(statusCode: 503),
        };
    }
}
