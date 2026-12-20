using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>İP-15 (Sinan #1189 7874130749): the expense claim (masraf beyanı) draft, lines, submit and withdraw.</summary>
public static partial class FinanceEndpoints
{
    private const string ExpenseClaimsPath = "/api/v1/finance/expense-claims";

    public static IEndpointRouteBuilder MapFinanceExpenseClaimsV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(ExpenseClaimsPath, async (IFinanceExpenseClaimServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ListAsync(Context(company, user, correlation), token));
        }).WithName("ListFinanceExpenseClaimsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceExpenseClaimListViewV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapGet(ExpenseClaimsPath + "/choices", async (IFinanceExpenseClaimServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ChoicesAsync(Context(company, user, correlation), token));
        }).WithName("GetFinanceExpenseClaimChoicesV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceExpenseClaimChoicesV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapGet(ExpenseClaimsPath + "/{claimId:guid}", async (Guid claimId, IFinanceExpenseClaimServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.GetAsync(Context(company, user, correlation), claimId, token));
        }).WithName("GetFinanceExpenseClaimV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceExpenseClaimViewV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        // Sinan, 20 December 15.15: the approver's read-only view of a claim waiting for their decision (no write).
        endpoints.MapGet(ExpenseClaimsPath + "/{claimId:guid}/decision-view", async (Guid claimId,
            IFinanceExpenseClaimServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.GetForDecisionAsync(Context(company, user, correlation), claimId, token));
        }).WithName("GetFinanceExpenseClaimDecisionViewV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceExpenseClaimDecisionViewV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapPost(ExpenseClaimsPath + "/drafts", async (IFinanceExpenseClaimServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<SaveFinanceExpenseClaimDraftV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            return ExpenseClaimCommand(http, await service.SaveDraftAsync(Context(company, user, correlation), new(key), body, token));
        }).WithName("SaveFinanceExpenseClaimDraftV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<SaveFinanceExpenseClaimDraftV1>("application/json").Produces<FinanceExpenseClaimCommandResultV1>()
            .Produces<FinanceExpenseClaimCommandResultV1>(409).Produces<FinanceExpenseClaimCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
        MapExpenseClaimStateChange(endpoints, "submit", "SubmitFinanceExpenseClaimV1",
            (service, context, metadata, body, token) => service.SubmitAsync(context, metadata, body, token));
        MapExpenseClaimStateChange(endpoints, "withdraw", "WithdrawFinanceExpenseClaimV1",
            (service, context, metadata, body, token) => service.WithdrawAsync(context, metadata, body, token));
        MapExpenseClaimStateChange(endpoints, "return-to-draft", "ReturnFinanceExpenseClaimToDraftV1",
            (service, context, metadata, body, token) => service.ReturnToDraftAsync(context, metadata, body, token));
        return endpoints;
    }

    private static void MapExpenseClaimStateChange(IEndpointRouteBuilder endpoints, string action, string name,
        Func<IFinanceExpenseClaimServiceV1, FinanceContext, CommandMetadata, ChangeFinanceExpenseClaimStateV1, CancellationToken,
            Task<FinanceExpenseClaimCommandResultV1>> run) =>
        endpoints.MapPost(ExpenseClaimsPath + "/{claimId:guid}/" + action, async (Guid claimId,
            IFinanceExpenseClaimServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<ChangeFinanceExpenseClaimStateV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            if (body.ClaimId != claimId) return Results.Problem(statusCode: 400);
            return ExpenseClaimCommand(http, await run(service, Context(company, user, correlation), new(key), body, token));
        }).WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<ChangeFinanceExpenseClaimStateV1>("application/json").Produces<FinanceExpenseClaimCommandResultV1>()
            .Produces<FinanceExpenseClaimCommandResultV1>(409).Produces<FinanceExpenseClaimCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();

    private static IResult ExpenseClaimRead<T>(FinanceExpenseClaimReadResultV1<T> result) => result.Outcome switch
    {
        ReadOutcome.Found when result.Value is not null => Results.Ok(result.Value),
        ReadOutcome.NotFound => Results.Problem(statusCode: 404),
        ReadOutcome.Denied => Results.Problem(statusCode: 403),
        _ => Results.Problem(statusCode: 503),
    };

    private static IResult ExpenseClaimCommand(HttpContext http, FinanceExpenseClaimCommandResultV1 result)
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
}
