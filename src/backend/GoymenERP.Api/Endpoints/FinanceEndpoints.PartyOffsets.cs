using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>FX-F (FNS-D157/D144): the approved party offset (cari mahsup) — propose, approve, reject, read.</summary>
public static partial class FinanceEndpoints
{
    public static IEndpointRouteBuilder MapFinancePartyOffsetsV1(this IEndpointRouteBuilder endpoints)
    {
        const string path = "/api/v1/finance/party-offsets";
        endpoints.MapGet(path + "/pending", async (IFinancePartyOffsetServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return PartyOffsetRead(await service.PendingAuthorizedAsync(Context(company, user, correlation), token));
        }).WithName("ListPendingFinancePartyOffsetsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinancePartyOffsetReadResultV1>().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        endpoints.MapGet(path + "/{offsetId:guid}", async (Guid offsetId, IFinancePartyOffsetServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return PartyOffsetRead(await service.GetAuthorizedAsync(Context(company, user, correlation), offsetId, token));
        }).WithName("GetFinancePartyOffsetV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinancePartyOffsetReadResultV1>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
        endpoints.MapPost(path, async (IFinancePartyOffsetServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<ProposeFinancePartyOffsetV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            return PartyOffsetCommand(http, await service.ProposeAsync(Context(company, user, correlation), new(key), body, token));
        }).WithName("ProposeFinancePartyOffsetV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<ProposeFinancePartyOffsetV1>("application/json").Produces<FinancePartyOffsetCommandResultV1>()
            .Produces<FinancePartyOffsetCommandResultV1>(409).Produces<FinancePartyOffsetCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
        MapPartyOffsetDecision(endpoints, path + "/{offsetId:guid}/approval", "ApproveFinancePartyOffsetV1", approve: true);
        MapPartyOffsetDecision(endpoints, path + "/{offsetId:guid}/rejection", "RejectFinancePartyOffsetV1", approve: false);
        // FX-F3: the reversal (ters kayıt) of an approved offset — propose, approve, reject, pending list.
        endpoints.MapGet(path + "/reversals/pending", async (IFinancePartyOffsetServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return PartyOffsetRead(await service.PendingReversalsAuthorizedAsync(Context(company, user, correlation), token));
        }).WithName("ListPendingFinancePartyOffsetReversalsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinancePartyOffsetReadResultV1>().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        endpoints.MapPost(path + "/{offsetId:guid}/reversals", async (Guid offsetId, IFinancePartyOffsetServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<ProposeFinancePartyOffsetReversalV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            return PartyOffsetCommand(http, await service.ProposeReversalAsync(Context(company, user, correlation), new(key),
                offsetId, body, token));
        }).WithName("ProposeFinancePartyOffsetReversalV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<ProposeFinancePartyOffsetReversalV1>("application/json").Produces<FinancePartyOffsetCommandResultV1>()
            .Produces<FinancePartyOffsetCommandResultV1>(409).Produces<FinancePartyOffsetCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
        MapPartyOffsetReversalDecision(endpoints, path + "/{offsetId:guid}/reversals/{reversalId:guid}/approval",
            "ApproveFinancePartyOffsetReversalV1", approve: true);
        MapPartyOffsetReversalDecision(endpoints, path + "/{offsetId:guid}/reversals/{reversalId:guid}/rejection",
            "RejectFinancePartyOffsetReversalV1", approve: false);
        return endpoints;
    }

    private static void MapPartyOffsetReversalDecision(IEndpointRouteBuilder endpoints, string route, string name, bool approve) =>
        endpoints.MapPost(route, async (Guid offsetId, Guid reversalId, IFinancePartyOffsetServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<DecideFinancePartyOffsetV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var context = Context(company, user, correlation);
            var result = approve
                ? await service.ApproveReversalAsync(context, new(key), offsetId, reversalId, body, token)
                : await service.RejectReversalAsync(context, new(key), offsetId, reversalId, body, token);
            return PartyOffsetCommand(http, result);
        }).WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<DecideFinancePartyOffsetV1>("application/json").Produces<FinancePartyOffsetCommandResultV1>()
            .Produces<FinancePartyOffsetCommandResultV1>(409).Produces<FinancePartyOffsetCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();

    private static void MapPartyOffsetDecision(IEndpointRouteBuilder endpoints, string route, string name, bool approve) =>
        endpoints.MapPost(route, async (Guid offsetId, IFinancePartyOffsetServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<DecideFinancePartyOffsetV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var context = Context(company, user, correlation);
            var result = approve
                ? await service.ApproveAsync(context, new(key), offsetId, body, token)
                : await service.RejectAsync(context, new(key), offsetId, body, token);
            return PartyOffsetCommand(http, result);
        }).WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<DecideFinancePartyOffsetV1>("application/json").Produces<FinancePartyOffsetCommandResultV1>()
            .Produces<FinancePartyOffsetCommandResultV1>(409).Produces<FinancePartyOffsetCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();

    private static IResult PartyOffsetCommand(HttpContext http, FinancePartyOffsetCommandResultV1 result)
    {
        if (result.Replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            if (!string.IsNullOrWhiteSpace(result.OriginalCorrelationId))
                http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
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

    private static IResult PartyOffsetRead(FinancePartyOffsetReadResultV1 result) => result.Outcome switch
    {
        ReadOutcome.Found => Results.Ok(result), ReadOutcome.NotFound => Results.Problem(statusCode: 404),
        ReadOutcome.Denied => Results.Problem(statusCode: 403), _ => Results.Problem(statusCode: 503),
    };
}
