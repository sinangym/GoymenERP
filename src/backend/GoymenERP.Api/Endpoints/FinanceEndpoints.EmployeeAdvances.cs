using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-15 3b-2 (S28.1–S28.4, S34; FNS-D142): the employee work advance ledger — drafts, approval, the approver's check, cash
/// payment and refund with their decision, the claim offset and the claim's cash payment. Every command takes an
/// Idempotency-Key; a refusal is 403/409/422/503 with the owner's code, never a partial write.
/// </summary>
public static partial class FinanceEndpoints
{
    private const string AdvancesPath = "/api/v1/finance/employee-advances";
    private const string AdvanceMovementsPath = "/api/v1/finance/employee-advance-movements";
    private const string ClaimPaymentsPath = "/api/v1/finance/expense-claim-payments";

    public static IEndpointRouteBuilder MapFinanceEmployeeAdvancesV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(AdvancesPath, async (Guid? employeeId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ListAsync(Context(company, user, correlation), employeeId, token));
        }).WithName("ListFinanceEmployeeAdvancesV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<IReadOnlyList<FinanceEmployeeAdvanceListItemV1>>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapGet(AdvancesPath + "/{advanceId:guid}", async (Guid advanceId, IFinanceEmployeeAdvanceServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.GetAsync(Context(company, user, correlation), advanceId, token));
        }).WithName("GetFinanceEmployeeAdvanceV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceEmployeeAdvanceViewV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapGet(AdvancesPath + "/{advanceId:guid}/approval-check", async (Guid advanceId, IFinanceEmployeeAdvanceServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ApprovalCheckAsync(Context(company, user, correlation), advanceId, token));
        }).WithName("GetFinanceEmployeeAdvanceApprovalCheckV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceEmployeeAdvanceApprovalCheckV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        endpoints.MapGet(AdvancesPath + "/movements", async (Guid? advanceId, IFinanceEmployeeAdvanceServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ListMovementsAsync(Context(company, user, correlation), advanceId, token));
        }).WithName("ListFinanceEmployeeAdvanceMovementsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<IReadOnlyList<FinanceEmployeeAdvanceMovementViewV1>>().ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();
        endpoints.MapGet(ClaimPaymentsPath, async (Guid? claimId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return ExpenseClaimRead(await service.ListClaimPaymentsAsync(Context(company, user, correlation), claimId, token));
        }).WithName("ListFinanceExpenseClaimPaymentsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<IReadOnlyList<FinanceExpenseClaimPaymentViewV1>>().ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();

        MapAdvanceCommand<SaveFinanceEmployeeAdvanceDraftV1, FinanceEmployeeAdvanceCommandResultV1>(endpoints, AdvancesPath + "/drafts",
            "SaveFinanceEmployeeAdvanceDraftV1", (_, _) => true,
            (service, context, metadata, body, token) => service.SaveDraftAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<ApproveFinanceEmployeeAdvanceV1, FinanceEmployeeAdvanceCommandResultV1>(endpoints,
            AdvancesPath + "/{advanceId:guid}/approve", "ApproveFinanceEmployeeAdvanceV1", (http, body) => Route(http, "advanceId") == body.AdvanceId,
            (service, context, metadata, body, token) => service.ApproveAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<WithdrawFinanceEmployeeAdvanceV1, FinanceEmployeeAdvanceCommandResultV1>(endpoints,
            AdvancesPath + "/{advanceId:guid}/withdraw", "WithdrawFinanceEmployeeAdvanceV1", (http, body) => Route(http, "advanceId") == body.AdvanceId,
            (service, context, metadata, body, token) => service.WithdrawAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        // FNS-D252: a second person cancels an approved, unpaid advance, and reverses an approved cash payment from the wrong account.
        MapAdvanceCommand<CancelFinanceEmployeeAdvanceV1, FinanceEmployeeAdvanceCommandResultV1>(endpoints,
            AdvancesPath + "/{advanceId:guid}/cancel", "CancelFinanceEmployeeAdvanceV1", (http, body) => Route(http, "advanceId") == body.AdvanceId,
            (service, context, metadata, body, token) => service.CancelAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<ReverseFinanceEmployeeAdvancePaymentV1, FinanceEmployeeAdvanceMovementResultV1>(endpoints,
            AdvanceMovementsPath + "/{movementId:guid}/reversal", "ReverseFinanceEmployeeAdvancePaymentV1",
            (http, body) => Route(http, "movementId") == body.MovementId,
            (service, context, metadata, body, token) => service.ReversePaymentAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<RecordFinanceEmployeeAdvanceMovementV1, FinanceEmployeeAdvanceMovementResultV1>(endpoints,
            AdvancesPath + "/{advanceId:guid}/movements", "RecordFinanceEmployeeAdvanceMovementV1",
            (http, body) => Route(http, "advanceId") == body.AdvanceId,
            (service, context, metadata, body, token) => service.RecordMovementAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<DecideFinanceEmployeeAdvanceMovementV1, FinanceEmployeeAdvanceMovementResultV1>(endpoints,
            AdvanceMovementsPath + "/{movementId:guid}/decision", "DecideFinanceEmployeeAdvanceMovementV1",
            (http, body) => Route(http, "movementId") == body.MovementId,
            (service, context, metadata, body, token) => service.DecideMovementAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<OffsetFinanceExpenseClaimV1, FinanceEmployeeAdvanceOffsetResultV1>(endpoints,
            ExpenseClaimsPath + "/{claimId:guid}/advance-offset", "OffsetFinanceExpenseClaimV1", (http, body) => Route(http, "claimId") == body.ClaimId,
            (service, context, metadata, body, token) => service.OffsetClaimAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        // FNS-D285: the claim's open rest against the receivable of its own rejected payment, by an independent person, once.
        MapAdvanceCommand<OffsetFinanceExpenseClaimWithReceivableV1, FinanceEmployeeAdvanceOffsetResultV1>(endpoints,
            ExpenseClaimsPath + "/{claimId:guid}/receivable-offset", "OffsetFinanceExpenseClaimWithReceivableV1",
            (http, body) => Route(http, "claimId") == body.ClaimId,
            (service, context, metadata, body, token) => service.OffsetClaimWithReceivableAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<RecordFinanceExpenseClaimPaymentV1, FinanceExpenseClaimPaymentResultV1>(endpoints,
            ExpenseClaimsPath + "/{claimId:guid}/cash-payments", "RecordFinanceExpenseClaimPaymentV1",
            (http, body) => Route(http, "claimId") == body.ClaimId,
            (service, context, metadata, body, token) => service.RecordClaimPaymentAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        MapAdvanceCommand<DecideFinanceEmployeeAdvanceMovementV1, FinanceExpenseClaimPaymentResultV1>(endpoints,
            ClaimPaymentsPath + "/{paymentId:guid}/decision", "DecideFinanceExpenseClaimPaymentV1",
            (http, body) => Route(http, "paymentId") == body.MovementId,
            (service, context, metadata, body, token) => service.DecideClaimPaymentAsync(context, metadata, body, token),
            result => (result.Outcome, result.Replayed, result.OriginalCorrelationId));
        return endpoints;
    }

    private static Guid? Route(HttpContext http, string name) =>
        Guid.TryParse(http.Request.RouteValues[name]?.ToString(), out var id) ? id : null;

    // The route id is bound as a typed parameter (not read from HttpContext) so the published contract declares the path
    // parameter; one lambda per route name, the same body for all (3db4222b review: the operations had no path parameter).
    private static void MapAdvanceCommand<TBody, TResult>(IEndpointRouteBuilder endpoints, string pattern, string name,
        Func<HttpContext, TBody, bool> matches,
        Func<IFinanceEmployeeAdvanceServiceV1, FinanceContext, CommandMetadata, TBody, CancellationToken, Task<TResult>> run,
        Func<TResult, (CommandOutcome Outcome, bool Replayed, string? OriginalCorrelationId)> shape)
        where TBody : class where TResult : class
    {
        Task<IResult> Handle(IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
            ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
            AdvanceCommandAsync(service, company, user, correlation, http, token, matches, run, shape);
        RouteHandlerBuilder route = pattern.Contains("{advanceId:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(pattern, (Guid advanceId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) => Handle(service, company, user, correlation, http, token))
            : pattern.Contains("{movementId:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(pattern, (Guid movementId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) => Handle(service, company, user, correlation, http, token))
            : pattern.Contains("{claimId:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(pattern, (Guid claimId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) => Handle(service, company, user, correlation, http, token))
            : pattern.Contains("{paymentId:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(pattern, (Guid paymentId, IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) => Handle(service, company, user, correlation, http, token))
            : endpoints.MapPost(pattern, (IFinanceEmployeeAdvanceServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) => Handle(service, company, user, correlation, http, token));
        route.WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<TBody>("application/json").Produces<TResult>().Produces<TResult>(409).Produces<TResult>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
    }

    private static async Task<IResult> AdvanceCommandAsync<TBody, TResult>(IFinanceEmployeeAdvanceServiceV1 service,
        ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token,
        Func<HttpContext, TBody, bool> matches,
        Func<IFinanceEmployeeAdvanceServiceV1, FinanceContext, CommandMetadata, TBody, CancellationToken, Task<TResult>> run,
        Func<TResult, (CommandOutcome Outcome, bool Replayed, string? OriginalCorrelationId)> shape)
        where TBody : class where TResult : class
    {
        SetPrivateNoStore(http);
        if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
        if (await ReadBodyAsync<TBody>(http, token) is not { } body)
            return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
        if (!matches(http, body)) return Results.Problem(statusCode: 400);
        var result = await run(service, Context(company, user, correlation), new(key), body, token);
        var (outcome, replayed, original) = shape(result);
        if (replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            if (!string.IsNullOrWhiteSpace(original)) http.Response.Headers["Idempotency-Original-Correlation-Id"] = original;
        }

        return outcome switch
        {
            CommandOutcome.Succeeded => Results.Ok(result),
            CommandOutcome.Denied => Results.Problem(statusCode: 403),
            CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => Results.Json(result, statusCode: 409),
            CommandOutcome.ValidationFailed => Results.Json(result, statusCode: 422),
            _ => Results.Problem(statusCode: 503),
        };
    }
}
